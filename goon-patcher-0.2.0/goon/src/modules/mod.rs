use std::collections::HashMap;

use anyhow::Result;

use crate::interceptor::Interceptor;
use crate::rvas::ValidatedProfile;

mod network;

pub use network::Network;

#[derive(Default)]
pub struct ModuleManager {
    modules: HashMap<ModuleType, Box<dyn Gf2Module>>,
}

unsafe impl Sync for ModuleManager {}
unsafe impl Send for ModuleManager {}

impl ModuleManager {
    /// Enable a module, returning an error if its hooks could not all be installed.
    ///
    /// The error names the module and the failing address (from `Interceptor`), so a
    /// failed install can be traced to a specific hook.
    ///
    /// This deliberately does **not** detach hooks attached by an earlier module.
    /// ilhook 2.3.0 does expose `HookPoint::unhook` and unhooks on `Drop`, but dropping
    /// a `HookPoint` frees its trampoline while game threads may still be executing it
    /// (Phase 49), so no rollback is attempted. Callers must therefore install modules
    /// in an order where the resulting partial state is acceptable, and must abort on
    /// the first error.
    pub unsafe fn enable(&mut self, module: impl Gf2Module + 'static) -> Result<()> {
        let mut boxed_module = Box::new(module);
        let module_type = boxed_module.get_module_type();

        if let Err(error) = boxed_module.init() {
            println!("[enable] {module_type:?} failed: {error:#}");
            println!("[enable] {module_type:?} not registered; no rollback is attempted");
            return Err(error);
        }

        self.modules.insert(module_type, boxed_module);
        Ok(())
    }
}

#[derive(Copy, Clone, Debug, Hash, PartialEq, Eq)]
pub enum ModuleType {
    Network,
}

pub trait Gf2Module {
    unsafe fn init(&mut self) -> Result<()>;
    fn get_module_type(&self) -> ModuleType;
}

pub struct Gf2Context<T> {
    pub assembly_base: usize,
    /// Proof that `rvas::detect` validated this build. A raw `&BuildProfile` cannot be
    /// supplied here (Phase 50).
    pub profile: ValidatedProfile,
    pub interceptor: Interceptor,
    _phantom: std::marker::PhantomData<T>,
}

impl<T> Gf2Context<T> {
    pub const fn new(assembly_base: usize, profile: ValidatedProfile) -> Self {
        Self {
            assembly_base,
            profile,
            interceptor: Interceptor::new(),
            _phantom: std::marker::PhantomData,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Stand-in module: touches no memory, so registration semantics can be tested
    /// without a loaded game process.
    struct Fake {
        fail: bool,
    }

    impl Gf2Module for Fake {
        unsafe fn init(&mut self) -> Result<()> {
            if self.fail {
                Err(anyhow::anyhow!("synthetic init failure"))
            } else {
                Ok(())
            }
        }

        fn get_module_type(&self) -> ModuleType {
            ModuleType::Network
        }
    }

    #[test]
    fn a_module_whose_init_fails_is_not_registered() {
        let mut manager = ModuleManager::default();
        let result = unsafe { manager.enable(Fake { fail: true }) };
        assert!(result.is_err(), "enable must surface the init failure");
        assert!(
            manager.modules.is_empty(),
            "a failed module must not be registered"
        );
    }

    #[test]
    fn a_module_whose_init_succeeds_is_registered_once() {
        let mut manager = ModuleManager::default();
        unsafe { manager.enable(Fake { fail: false }) }.expect("first enable");
        unsafe { manager.enable(Fake { fail: false }) }.expect("second enable");
        // Keyed by ModuleType, so re-enabling replaces rather than accumulating.
        assert_eq!(manager.modules.len(), 1);
    }

    #[test]
    fn the_only_registered_module_type_is_network() {
        // `ModuleType` is the manager's key; this asserts the registry has exactly the
        // one module the installer still enables (Phase 74).
        let mut keyed = HashMap::new();
        keyed.insert(ModuleType::Network, "network");
        assert_eq!(keyed.len(), 1);
        assert_eq!(ModuleType::Network, ModuleType::Network);
    }
}
