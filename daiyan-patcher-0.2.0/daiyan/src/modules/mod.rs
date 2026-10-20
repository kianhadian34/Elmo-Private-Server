use std::collections::HashMap;

use anyhow::Result;

use crate::interceptor::Interceptor;
use crate::rvas::ValidatedProfile;

use windows::{
    core::PCSTR,
    Win32::{
        Foundation::HMODULE,
        System::LibraryLoader::{GetModuleHandleA, GetProcAddress},
    },
};

mod network;
mod tls;

pub use network::Network;
pub use tls::Tls;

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
    Tls,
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

    pub fn get_export(&self, module: &str, name: &str) -> anyhow::Result<usize> {
        let module_cstr = std::ffi::CString::new(module)?;
        let name_cstr = std::ffi::CString::new(name)?;

        unsafe {
            let handle = GetModuleHandleA(PCSTR(module_cstr.as_ptr() as _))
                .ok()
                .ok_or_else(|| anyhow::anyhow!("Module `{module}` not found"))?;

            let addr = GetProcAddress::<HMODULE, PCSTR>(handle, PCSTR(name_cstr.as_ptr() as _))
                .ok_or_else(|| anyhow::anyhow!("Symbol `{name}` not found"))?;

            Ok(addr as usize)
        }
    }
}
