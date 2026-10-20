use anyhow::Result;
use ilhook::x64::Registers;

use super::{Gf2Context, Gf2Module, ModuleType};

pub struct Tls;

impl Gf2Module for Gf2Context<Tls> {
    unsafe fn init(&mut self) -> Result<()> {
        // Resolve the OS export first (Phase 48): `get_export` uses GetModuleHandleA,
        // which only sees already-loaded modules, so this is the step most likely to
        // fail. Failing here leaves zero TLS hooks installed.
        let cert_verify = self.get_export("crypt32.dll", "CertVerifyCertificateChainPolicy")?;

        // Target was signature-verified by `rvas::detect` before this ran. Hook
        // semantics are unchanged: whole-function replacement returning 1.
        let validate_cert = self.assembly_base + self.profile.validate_cert.rva;

        self.interceptor.replace(validate_cert, on_validate_certificate_native)?;
        self.interceptor.replace(cert_verify, on_cert_verify_chain_policy)?;

        println!("[tls] certificate validation bypass attached");
        Ok(())
    }

    fn get_module_type(&self) -> ModuleType {
        ModuleType::Tls
    }
}

/// Unity custom certificate handler path — always accept.
unsafe extern "win64" fn on_validate_certificate_native(
    _reg: *mut Registers,
    _ori_func_ptr: usize,
    _user_data: usize,
) -> usize {
    1
}

/// Windows Schannel / system store path — always accept.
unsafe extern "win64" fn on_cert_verify_chain_policy(
    _reg: *mut Registers,
    _ori_func_ptr: usize,
    _user_data: usize,
) -> usize {
    1
}
