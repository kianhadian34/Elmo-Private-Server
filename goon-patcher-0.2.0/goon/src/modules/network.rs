use anyhow::Result;
use ilhook::x64::Registers;

use super::{Gf2Context, Gf2Module, ModuleType};
use crate::util::{
    overwrite_csharp_string, read_csharp_string, routing_policy, set_routing_policy,
};

pub struct Network;

impl Gf2Module for Gf2Context<Network> {
    unsafe fn init(&mut self) -> Result<()> {
        // The validated profile is the single source of truth for both the hook RVAs and
        // the routing policy (Phase 52); there is no second image-size read here.
        let policy = self.profile.policy;
        set_routing_policy(Some(policy));
        println!("[routing] {policy:?} for {}", self.profile.id);

        // Both targets were signature-verified by `rvas::detect` before this ran.
        let set_url = self.assembly_base + self.profile.make_initial_url.rva;
        let set_request_header = self.assembly_base + self.profile.set_request_header.rva;

        self.interceptor.attach(set_url, on_set_url)?;

        self.interceptor
            .attach(set_request_header, on_set_request_header)?;

        println!("[network] hooks attached");
        Ok(())
    }

    fn get_module_type(&self) -> ModuleType {
        ModuleType::Network
    }
}

/// WebRequestUtils.MakeInitialUrl(string) — static, URL in RCX
unsafe extern "win64" fn on_set_url(reg: *mut Registers, _: usize) {
    // Unrecognised build: leave the URL untouched rather than falling back to CN rules.
    let Some(policy) = routing_policy() else {
        return;
    };

    let url_ptr = (*reg).rcx as usize;
    if url_ptr == 0 {
        return;
    }

    let url = read_csharp_string(url_ptr);
    if url.is_empty() {
        return;
    }

    println!("[url] {url}");

    let Some(new_url) = policy.redirect(&url) else {
        return;
    };

    println!("[url] -> {new_url}");

    if !overwrite_csharp_string(url_ptr, &new_url) {
        println!("[url] rewrite failed (string too short or unreadable)");
    }
}

/// UnityWebRequest.SetRequestHeader(string name, string value) — RCX = this, RDX = name, R8 = value
unsafe extern "win64" fn on_set_request_header(reg: *mut Registers, _: usize) {
    // Same policy as the URL hook, so a Global build never inherits CN rules here.
    let Some(policy) = routing_policy() else {
        return;
    };

    if (*reg).rdx == 0 || (*reg).r8 == 0 {
        return;
    }

    let key = read_csharp_string((*reg).rdx as usize);
    let value = read_csharp_string((*reg).r8 as usize);

    if key.is_empty() || value.is_empty() {
        return;
    }

    if key.eq_ignore_ascii_case("host") && policy.should_redirect(&value) {
        println!("[SetRequestHeader] Host: {value} -> 127.0.0.1");
        overwrite_csharp_string((*reg).r8 as usize, "127.0.0.1");
    }
}
