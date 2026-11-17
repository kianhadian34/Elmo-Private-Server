use std::{sync::RwLock, time::Duration};

use lazy_static::lazy_static;
use windows::core::PCSTR;
use windows::Win32::System::LibraryLoader::GetModuleHandleA;
use windows::Win32::System::SystemServices::DLL_PROCESS_ATTACH;
use windows::Win32::{Foundation::HINSTANCE, System::Console};

mod interceptor;
mod modules;
mod rvas;
mod util;

use crate::modules::{Gf2Context, ModuleManager, Network};

unsafe fn thread_func() {
    while GetModuleHandleA(PCSTR(b"GameAssembly.dll\0".as_ptr())).is_err() {
        std::thread::sleep(Duration::from_millis(200));
    }

    let base = *util::GAME_ASSEMBLY_BASE;

    let _ = Console::AllocConsole();

    println!("goon-patcher by immortal34");
    println!("GameAssembly base: 0x{base:X}");
    println!("SDK target: https://127.0.0.1 (ElmoSimulator Kestrel :443)");

    // Identify the build and verify every hook site before modifying anything.
    // On failure this returns having installed nothing.
    let profile = match rvas::detect(base) {
        Ok(profile) => profile,
        Err(failure) => {
            println!("[build] validation failed: {failure}");
            println!("[build] 0 hooks installed; client left unmodified");
            return;
        }
    };

    println!("[build] {} identified; 2/2 hook sites verified", profile.id);
    for site in profile.sites() {
        println!("[build]   {:<26} {:#010x}", site.name, site.rva);
    }

    let mut module_manager = MODULE_MANAGER.write().unwrap();
    // Only URL routing is installed. Certificate validation is deliberately untouched:
    // the client delegates trust to the Windows root store (Phases 70-73), so the local
    // server must present a certificate carrying SAN IP:127.0.0.1 that the machine
    // already trusts. If it does not, the client refuses the connection, which is the
    // intended fail-closed outcome. Any install failure aborts without rollback (Phase 48).
    if module_manager
        .enable(Gf2Context::<Network>::new(base, profile))
        .is_err()
    {
        println!("[install] aborted during network hooks");
        return;
    }

    println!("Hooks installed.");
}

lazy_static! {
    static ref MODULE_MANAGER: RwLock<ModuleManager> = RwLock::new(ModuleManager::default());
}

#[no_mangle]
#[allow(non_snake_case)]
unsafe extern "system" fn DllMain(_: HINSTANCE, call_reason: u32, _: *mut ()) -> bool {
    if call_reason == DLL_PROCESS_ATTACH {
        std::thread::spawn(|| thread_func());
    }

    true
}
