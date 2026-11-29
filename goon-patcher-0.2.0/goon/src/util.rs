use std::{
    ffi::c_void,
    sync::{LazyLock, OnceLock},
};

use windows::{
    core::s,
    Win32::System::{LibraryLoader::GetModuleHandleA, Memory},
};

pub static GAME_ASSEMBLY_BASE: LazyLock<usize> =
    LazyLock::new(|| unsafe { GetModuleHandleA(s!("GameAssembly.dll")).unwrap().0 as usize });

const MAX_IL2CPP_STRING_LEN: u32 = 65536;

/// This GameAssembly obfuscates IL2CPP exports (`il2cpp_string_new` is gone), so
/// new managed strings cannot be allocated by name. Official SDK hosts are always
/// longer than `127.0.0.1`, so the existing UTF-16 buffer can be rewritten in place.
pub unsafe fn overwrite_csharp_string(s: usize, new_text: &str) -> bool {
    if s == 0 {
        return false;
    }

    let utf16: Vec<u16> = new_text.encode_utf16().collect();
    if utf16.len() > MAX_IL2CPP_STRING_LEN as usize {
        return false;
    }

    let len_ptr = s.wrapping_add(16) as *mut u32;
    let old_len = *len_ptr as usize;
    if old_len == 0 || old_len > MAX_IL2CPP_STRING_LEN as usize || utf16.len() > old_len {
        return false;
    }

    let chars = s.wrapping_add(20) as *mut u16;
    let bytes = (utf16.len() * 2) + 6;
    let mut old_prot = Memory::PAGE_READWRITE;
    let _ = Memory::VirtualProtect(
        len_ptr as *mut c_void,
        bytes,
        Memory::PAGE_READWRITE,
        &mut old_prot,
    );

    *len_ptr = utf16.len() as u32;
    std::ptr::copy_nonoverlapping(utf16.as_ptr(), chars, utf16.len());
    if utf16.len() < old_len {
        *chars.add(utf16.len()) = 0;
    }

    true
}

#[inline]
pub unsafe fn read_csharp_string(s: usize) -> String {
    if s == 0 {
        return String::new();
    }

    let str_length = *(s.wrapping_add(16) as *const u32);
    if str_length == 0 || str_length > MAX_IL2CPP_STRING_LEN {
        return String::new();
    }

    let str_ptr = s.wrapping_add(20) as *const u16;
    String::from_utf16_lossy(std::slice::from_raw_parts(str_ptr, str_length as usize))
}

/// Local SDK origin that redirected URLs are rewritten to (ElmoSimulator Kestrel, port 443).
const LOCAL_SDK_ORIGIN: &str = "https://127.0.0.1";

/// Hosts the Global (HaoPlay) client uses for SDK zone-info traffic.
///
/// Confirmed in Phase 38 from the client's `resources.assets`. Matching is by exact
/// hostname equality, never by substring, so a lookalike domain cannot match.
pub const GLOBAL_SDK_HOSTS: [&str; 4] = [
    "gf2-zoneinfo-asia.haoplay.com",
    "gf2-zoneinfo-intl.haoplay.com",
    "gf2-zoneinfo-jp.haoplay.com",
    "gf2-zoneinfo-kr.haoplay.com",
];

/// Endpoints the Global policy must never redirect.
///
/// `sentry-oversea.sunborngame.com` is crash reporting, not SDK, and is the only
/// `sunborngame.com` host present in the Global client (Phase 38). This list applies
/// to `GlobalHaoplay` only; `LegacyCn` keeps its original substring behaviour, which
/// does redirect this host (Phase 44).
const DENIED_HOSTS: [&str; 1] = ["sentry-oversea.sunborngame.com"];

/// `SizeOfImage` of the supported `GameAssembly.dll` builds.
///
/// These are PE image sizes, not file sizes: the CN binary is `94,415,936` B on disk
/// but `97,984,512` B once loaded, and Global is `78,887,616` B on disk and
/// `82,317,312` B loaded. Reading the loaded value avoids any file I/O.
pub const IMAGE_SIZE_CN: u64 = 0x05D7_2000;
pub const IMAGE_SIZE_GLOBAL: u64 = 0x04E8_1000;
/// Standalone Global (Mica channel) client `2.7.4330`: `87,980,096` B on disk.
pub const IMAGE_SIZE_STANDALONE_GLOBAL: u64 = 0x0574_0000;
/// Standalone Global (Mica channel) client `3.0.5400`: `95,104,576` B on disk.
///
/// The 3.0 update replaced the `GameAssembly.dll` that the 2.7 profile was derived from —
/// `SizeOfImage` went `0x0574_0000` -> `0x05E1_C000`. Until this profile existed the patcher
/// selected nothing and installed no hooks, so the client followed the real SDK hosts and the
/// emulator saw no traffic at all (see docs/neural-helix.md for how that was diagnosed).
pub const IMAGE_SIZE_STANDALONE_GLOBAL_3_0: u64 = 0x05E1_C000;

/// HaoPlay **Steam** client `3.0.5388` — the retail build, 12 builds behind the standalone
/// `3.0.5400` and a different image (`85,782,000` B on disk).
///
/// Derived 2026-11-29 from the installed Steam image by the same method as the `3.0.5400`
/// profile: a 32-byte window taken from the known `MakeInitialUrl` body occurs **exactly once**
/// in it (16 B: 26 hits, 24 B: 11, 32 B: 1, 48 B: 0), the `SetRequestHeader` site sits at the
/// layout's `0x8050` delta below it, and the bytes before that site are `CC` padding — a function
/// boundary rather than a coincidence inside a body.
pub const IMAGE_SIZE_HAOPLAY_3_0: u64 = 0x0552_5000;

/// Hosts the standalone Global (Mica, US region) client uses for SDK traffic.
///
/// Taken from that client's own log during a clean start: it requests
/// `gf2-zoneinfo-us.sunborngame.com/zone/gatelist` and `/zone/client_res_v1`, and resolves its
/// account and payment through the other `-us` hosts below. Exact-hostname matching, never
/// substring, so a lookalike domain cannot match.
///
/// `gf2-us-cdn.sunborngame.com` is deliberately **absent**. It serves bulk asset/table bundles, and
/// this server cannot yet reproduce them faithfully — intercepting it is how an empty manifest once
/// pruned ~13,400 local bundles. The client keeps fetching packs from the official CDN until this
/// server can serve them byte-for-byte.
pub const MICA_US_SDK_HOSTS: [&str; 4] = [
    "gf2-zoneinfo-us.sunborngame.com",
    "gf2-plateuser-us.sunborngame.com",
    "gf2-customer-sdk-us-api.sunborngame.com",
    "gf2-zonepay-us.sunborngame.com",
];

/// Endpoints the standalone policy must never redirect: crash reporting and install telemetry.
const MICA_US_DENIED_HOSTS: [&str; 2] = [
    "sentry-oversea.sunborngame.com",
    "gf2-reportdata-us.sunborngame.com",
];

/// Which client build a routing decision belongs to.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum HostPolicy {
    /// CN client. Uses the pre-port predicate verbatim; see [`legacy_cn_match`].
    LegacyCn,
    /// Global (HaoPlay) client. Exact-hostname allowlist.
    GlobalHaoplay,
    /// Standalone Global (Mica, US) client. Exact-hostname allowlist over the `-us` hosts.
    GlobalMicaUs,
}

impl HostPolicy {
    /// Returns true when `url` should be rewritten to the local SDK server.
    ///
    /// Accepts either an absolute URL or a bare host/authority (the shape passed to
    /// the `Host:` header hook).
    pub fn should_redirect(self, url: &str) -> bool {
        match self {
            // Verbatim pre-port predicate: substring matching, and NO deny list.
            // The Sentry exclusion is a Global-only rule (Phase 44).
            HostPolicy::LegacyCn => legacy_cn_match(url),
            HostPolicy::GlobalHaoplay => {
                !is_denied(url)
                    && host_of(url)
                        .or_else(|| host_of_bare(url))
                        .map(is_global_sdk_host)
                        .unwrap_or(false)
            }
            // Same shape as GlobalHaoplay, over the standalone client's `-us` hosts, plus a
            // telemetry exclusion for its own reporting endpoint.
            HostPolicy::GlobalMicaUs => {
                !is_mica_denied(url)
                    && host_of(url)
                        .or_else(|| host_of_bare(url))
                        .map(is_mica_us_sdk_host)
                        .unwrap_or(false)
            }
        }
    }

    /// Rewrite an allowed absolute URL to the local SDK server.
    ///
    /// `GlobalHaoplay` preserves the path, query string and fragment exactly.
    /// `LegacyCn` reproduces the pre-port rewrite byte-for-byte, including its
    /// habit of dropping the query when the URL has no path component.
    ///
    /// Returns `None` when the URL is not allowed or is not an absolute URL.
    pub fn redirect(self, url: &str) -> Option<String> {
        if !self.should_redirect(url) {
            return None;
        }

        match self {
            HostPolicy::LegacyCn => Some(legacy_cn_rewrite(url)),
            // Both Global policies preserve path, query and fragment; only the host allowlist differs.
            HostPolicy::GlobalHaoplay | HostPolicy::GlobalMicaUs => {
                let tail = path_and_query(url)?;
                let mut new_url = String::with_capacity(LOCAL_SDK_ORIGIN.len() + tail.len());
                new_url.push_str(LOCAL_SDK_ORIGIN);
                new_url.push_str(tail);
                Some(new_url)
            }
        }
    }
}

/// Routing policy for this process, recorded once while the hooks are installed.
///
/// `None` means the build was not recognised. Callers must treat that as "do not
/// rewrite" rather than substituting a default policy (Phase 45).
static ROUTING_POLICY: OnceLock<Option<HostPolicy>> = OnceLock::new();

/// Record the detected policy. Only the first call has an effect.
pub fn set_routing_policy(policy: Option<HostPolicy>) {
    let _ = ROUTING_POLICY.set(policy);
}

/// The detected routing policy, or `None` when the build is unrecognised.
pub fn routing_policy() -> Option<HostPolicy> {
    ROUTING_POLICY.get().copied().flatten()
}

/// Largest `e_lfanew` we will trust. Real images place the PE header in the first
/// page; a larger value is treated as a corrupt DOS header rather than followed.
const MAX_E_LFANEW: usize = 0x1000;

/// Read `SizeOfImage` from the already-loaded module's PE headers.
///
/// Pure pointer reads: no file I/O and no additional imports. Returns `None` when the
/// headers do not look like a PE image, or when the base is null.
///
/// Every read below is bounded by the DOS-header checks first (Phase 48): a corrupt
/// `e_lfanew` must produce `None`, never an out-of-bounds dereference.
pub unsafe fn image_size(base: usize) -> Option<u64> {
    if base == 0 {
        return None;
    }

    // "MZ" — without this the `e_lfanew` read could be aimed at arbitrary memory.
    if *(base as *const u16) != 0x5A4D {
        return None;
    }

    let e_lfanew = *((base + 0x3C) as *const u32) as usize;
    // 0 leaves no room for the DOS header; anything past the first page is not a
    // header we are willing to follow.
    if e_lfanew == 0 || e_lfanew >= MAX_E_LFANEW {
        return None;
    }

    // "PE\0\0" little-endian.
    if *((base + e_lfanew) as *const u32) != 0x0000_4550 {
        return None;
    }

    // PE32+ optional header: SizeOfImage lives at +56.
    let size = *((base + e_lfanew + 24 + 56) as *const u32) as u64;
    if size == 0 {
        None
    } else {
        Some(size)
    }
}

/// CN-only convenience wrapper, kept for the regression tests.
///
/// The hooks do **not** use this: they read [`routing_policy`], so a Global build
/// cannot silently inherit CN rules (Phase 45).
pub fn should_redirect_url(url: &str) -> bool {
    HostPolicy::LegacyCn.should_redirect(url)
}

/// CN-only convenience wrapper. See [`should_redirect_url`].
pub fn redirect_url(url: &str) -> Option<String> {
    HostPolicy::LegacyCn.redirect(url)
}

/// The pre-port CN predicate, preserved verbatim (including its substring matching).
///
/// Changing CN matching is a separate decision with its own evidence; see Phase 42.
fn legacy_cn_match(url: &str) -> bool {
    let lower = url.to_ascii_lowercase();
    lower.contains("sunborngame.com") || lower.contains("exiliumgf.com")
}

/// The pre-port CN rewrite, preserved verbatim.
///
/// Each path segment after the authority is re-appended with a leading `/`. A URL
/// with no path component therefore loses its query string, exactly as it did before
/// the port. Restored in Phase 44; Phase 43 had changed this behaviour.
fn legacy_cn_rewrite(url: &str) -> String {
    let mut new_url = String::from(LOCAL_SDK_ORIGIN);
    for segment in url.split('/').skip(3) {
        new_url.push('/');
        new_url.push_str(segment);
    }
    new_url
}

fn is_global_sdk_host(host: &str) -> bool {
    GLOBAL_SDK_HOSTS
        .iter()
        .any(|allowed| host.eq_ignore_ascii_case(allowed))
}

fn is_mica_us_sdk_host(host: &str) -> bool {
    MICA_US_SDK_HOSTS
        .iter()
        .any(|allowed| host.eq_ignore_ascii_case(allowed))
}

/// Deny list for the standalone policy. Falls back to a substring check when the URL does not
/// parse, so a malformed telemetry URL cannot slip through.
fn is_mica_denied(url: &str) -> bool {
    match host_of(url).or_else(|| host_of_bare(url)) {
        Some(host) => MICA_US_DENIED_HOSTS
            .iter()
            .any(|denied| host.eq_ignore_ascii_case(denied)),
        None => {
            let lower = url.to_ascii_lowercase();
            MICA_US_DENIED_HOSTS
                .iter()
                .any(|denied| lower.contains(denied))
        }
    }
}

fn is_denied(url: &str) -> bool {
    match host_of(url).or_else(|| host_of_bare(url)) {
        Some(host) => DENIED_HOSTS
            .iter()
            .any(|denied| host.eq_ignore_ascii_case(denied)),
        None => {
            // Unparseable input: fall back to a conservative substring check so a
            // malformed Sentry URL cannot slip through.
            let lower = url.to_ascii_lowercase();
            DENIED_HOSTS.iter().any(|denied| lower.contains(denied))
        }
    }
}

/// Byte offset where the authority component ends (start of path, query or fragment).
fn authority_end(rest: &str) -> usize {
    rest.find(|c| c == '/' || c == '?' || c == '#')
        .unwrap_or(rest.len())
}

/// Extract the host from an absolute URL such as `https://host:443/path?q=1`.
///
/// Strips userinfo and port, keeps IPv6 literals bracketed. Returns `None` when the
/// input has no scheme or no usable authority.
pub fn host_of(url: &str) -> Option<&str> {
    let scheme_end = url.find("://")?;
    let rest = &url[scheme_end + 3..];
    split_host(&rest[..authority_end(rest)])
}

/// Extract the host from a bare authority (a `Host:` header value), which has no scheme.
pub fn host_of_bare(input: &str) -> Option<&str> {
    if input.is_empty() || input.contains("://") {
        return None;
    }
    split_host(&input[..authority_end(input)])
}

fn split_host(authority: &str) -> Option<&str> {
    if authority.is_empty() {
        return None;
    }
    if authority
        .chars()
        .any(|c| c.is_whitespace() || c.is_control())
    {
        return None;
    }

    let host_port = match authority.rfind('@') {
        Some(index) => &authority[index + 1..],
        None => authority,
    };

    let host = if host_port.starts_with('[') {
        let close = host_port.find(']')?;
        &host_port[..=close]
    } else {
        match host_port.rfind(':') {
            Some(index) => &host_port[..index],
            None => host_port,
        }
    };

    if host.is_empty() {
        None
    } else {
        Some(host)
    }
}

/// Everything from the authority terminator onwards: path, query and fragment.
fn path_and_query(url: &str) -> Option<&str> {
    let scheme_end = url.find("://")?;
    let rest = &url[scheme_end + 3..];
    Some(&rest[authority_end(rest)..])
}

#[cfg(test)]
mod tests {
    use super::*;

    const GLOBAL: HostPolicy = HostPolicy::GlobalHaoplay;
    const CN: HostPolicy = HostPolicy::LegacyCn;

    fn global_redirect(url: &str) -> Option<String> {
        GLOBAL.redirect(url)
    }

    // ---- T7: Global rewrite, all four confirmed hosts, path + query preserved ----

    #[test]
    fn global_redirects_all_four_confirmed_hosts() {
        for host in GLOBAL_SDK_HOSTS {
            let url = format!("https://{host}/zone/gatelist?version=4.0.0&type_id=3");
            assert_eq!(
                global_redirect(&url).as_deref(),
                Some("https://127.0.0.1/zone/gatelist?version=4.0.0&type_id=3"),
                "host {host} must be redirected with path and query intact"
            );
        }
    }

    #[test]
    fn global_preserves_path_query_and_fragment() {
        assert_eq!(
            global_redirect("https://gf2-zoneinfo-intl.haoplay.com/config/collect_res?t=1#frag")
                .as_deref(),
            Some("https://127.0.0.1/config/collect_res?t=1#frag")
        );
    }

    #[test]
    fn global_preserves_query_without_path() {
        assert_eq!(
            global_redirect("https://gf2-zoneinfo-asia.haoplay.com?a=b").as_deref(),
            Some("https://127.0.0.1?a=b")
        );
    }

    #[test]
    fn global_bare_host_rewrites_to_origin_only() {
        assert_eq!(
            global_redirect("https://gf2-zoneinfo-intl.haoplay.com").as_deref(),
            Some("https://127.0.0.1")
        );
    }

    #[test]
    fn global_host_match_is_case_insensitive() {
        assert_eq!(
            global_redirect("https://GF2-ZoneInfo-ASIA.haoplay.com/x").as_deref(),
            Some("https://127.0.0.1/x")
        );
    }

    #[test]
    fn global_drops_port_like_the_original_rewrite() {
        assert_eq!(
            global_redirect(
                "https://gf2-zoneinfo-jp.haoplay.com:8443/zone/client_res_v1?type_id=3"
            )
            .as_deref(),
            Some("https://127.0.0.1/zone/client_res_v1?type_id=3")
        );
    }

    #[test]
    fn global_rewrites_the_endpoints_the_sdk_actually_uses() {
        for url in [
            "https://gf2-zoneinfo-intl.haoplay.com/config",
            "https://gf2-zoneinfo-intl.haoplay.com/config/collect_res",
            "https://gf2-zoneinfo-intl.haoplay.com/zone/gatelist?version=2.0.3936.0.0&type_id=3&game_channel_id=5",
            "https://gf2-zoneinfo-asia.haoplay.com/zone/client_res_v1?type_id=3",
            "https://gf2-zoneinfo-kr.haoplay.com/gf2/game_notice_list",
            "https://gf2-zoneinfo-jp.haoplay.com/gf2/poster",
        ] {
            let rewritten =
                global_redirect(url).unwrap_or_else(|| panic!("expected a rewrite for {url}"));
            assert!(
                rewritten.starts_with("https://127.0.0.1/"),
                "unexpected rewrite for {url}: {rewritten}"
            );
        }
    }

    // ---- T8: Sentry exclusion applies to the Global policy only (Phase 44) ----

    #[test]
    fn global_never_redirects_sentry() {
        let url = "https://sentry-oversea.sunborngame.com/api/123/store/";
        assert!(!GLOBAL.should_redirect(url));
        assert_eq!(global_redirect(url), None);
    }

    #[test]
    fn cn_still_redirects_sentry_like_the_original() {
        // Regression for Phase 43 -> 44. The CN predicate is substring-based and has
        // no deny list, so it rewrites this host exactly as it always did.
        let url = "https://sentry-oversea.sunborngame.com/api/123/store/";
        assert!(CN.should_redirect(url));
        assert_eq!(
            redirect_url(url).as_deref(),
            Some("https://127.0.0.1/api/123/store/")
        );
    }

    #[test]
    fn sentry_header_value_is_denied_for_global_only() {
        assert!(!GLOBAL.should_redirect("sentry-oversea.sunborngame.com"));
        assert!(CN.should_redirect("sentry-oversea.sunborngame.com"));
    }

    // ---- unrelated and lookalike hosts ----

    #[test]
    fn unrelated_host_is_not_redirected() {
        assert_eq!(global_redirect("https://example.com/zone/gatelist"), None);
    }

    #[test]
    fn lookalike_suffix_host_is_not_redirected() {
        assert_eq!(
            global_redirect("https://gf2-zoneinfo-asia.haoplay.com.evil.example/x"),
            None
        );
    }

    #[test]
    fn allowlisted_host_in_path_or_query_is_not_a_match() {
        assert_eq!(
            global_redirect("https://evil.example/gf2-zoneinfo-asia.haoplay.com/x"),
            None
        );
        assert_eq!(
            global_redirect("https://evil.example/?next=gf2-zoneinfo-asia.haoplay.com"),
            None
        );
    }

    #[test]
    fn parent_and_prefix_domains_are_not_redirected() {
        assert_eq!(global_redirect("https://haoplay.com/zone/gatelist"), None);
        assert_eq!(global_redirect("https://zoneinfo-asia.haoplay.com/x"), None);
    }

    // ---- malformed input ----

    #[test]
    fn malformed_urls_do_not_redirect() {
        for url in [
            "",
            "not a url",
            "https://",
            "https:///path",
            "//gf2-zoneinfo-asia.haoplay.com/x",
            "https://:443/",
        ] {
            assert_eq!(global_redirect(url), None, "should not rewrite {url:?}");
            assert!(!GLOBAL.should_redirect(url), "should not allow {url:?}");
        }
    }

    #[test]
    fn host_of_parses_authority_shapes() {
        assert_eq!(
            host_of("https://gf2-zoneinfo-asia.haoplay.com/zone/gatelist?x=1"),
            Some("gf2-zoneinfo-asia.haoplay.com")
        );
        assert_eq!(
            host_of("https://user:pw@gf2-zoneinfo-intl.haoplay.com:8443/x"),
            Some("gf2-zoneinfo-intl.haoplay.com")
        );
        assert_eq!(host_of("https://[::1]:443/x"), Some("[::1]"));
        assert_eq!(host_of("https://host"), Some("host"));
        assert_eq!(host_of("https://host?q=1"), Some("host"));
        assert_eq!(host_of("https://host#frag"), Some("host"));
        assert_eq!(host_of("https://"), None);
        assert_eq!(host_of("https:///x"), None);
        assert_eq!(host_of("//host/x"), None);
        assert_eq!(host_of("not a url"), None);
        assert_eq!(host_of(""), None);
    }

    // ---- T10 / T11: the decision the Host-header hook delegates to ----

    #[test]
    fn host_of_bare_parses_host_header_shapes() {
        assert_eq!(
            host_of_bare("gf2-zoneinfo-asia.haoplay.com"),
            Some("gf2-zoneinfo-asia.haoplay.com")
        );
        assert_eq!(
            host_of_bare("gf2-zoneinfo-intl.haoplay.com:443"),
            Some("gf2-zoneinfo-intl.haoplay.com")
        );
        assert_eq!(
            host_of_bare("sentry-oversea.sunborngame.com"),
            Some("sentry-oversea.sunborngame.com")
        );
        assert_eq!(host_of_bare("https://x"), None);
        assert_eq!(host_of_bare(""), None);
        assert_eq!(host_of_bare("has space.com"), None);
    }

    #[test]
    fn host_header_decisions_match_policy() {
        assert!(GLOBAL.should_redirect("gf2-zoneinfo-kr.haoplay.com"));
        assert!(!CN.should_redirect("gf2-zoneinfo-kr.haoplay.com"));
        assert!(!GLOBAL.should_redirect("sentry-oversea.sunborngame.com"));
        assert!(!GLOBAL.should_redirect("127.0.0.1"));
        assert!(CN.should_redirect("gf2-bbs.exiliumgf.com"));
    }

    // ---- T9: CN regression ----

    #[test]
    fn cn_legacy_hosts_still_redirect() {
        assert_eq!(
            redirect_url("https://gf2-zoneinfo.sunborngame.com/zone/gatelist?version=1").as_deref(),
            Some("https://127.0.0.1/zone/gatelist?version=1")
        );
        assert_eq!(
            redirect_url("https://gf2-bbs.exiliumgf.com/release").as_deref(),
            Some("https://127.0.0.1/release")
        );
    }

    #[test]
    fn cn_legacy_substring_overmatch_is_preserved() {
        // Documented Phase 42 decision: the CN predicate is kept verbatim, over-match included.
        assert!(should_redirect_url(
            "https://mirror.example/sunborngame.com/x"
        ));
        assert_eq!(
            redirect_url("https://mirror.example/sunborngame.com/x").as_deref(),
            Some("https://127.0.0.1/sunborngame.com/x")
        );
    }

    #[test]
    fn cn_query_only_url_drops_the_query_like_the_original() {
        // Regression for Phase 43 -> 44. The legacy rewrite re-appends path segments
        // only, so a URL with no path component loses its query string.
        assert_eq!(
            redirect_url("https://gf2-zoneinfo.sunborngame.com?version=1").as_deref(),
            Some("https://127.0.0.1")
        );
    }

    #[test]
    fn cn_trailing_slash_is_preserved_like_the_original() {
        assert_eq!(
            redirect_url("https://gf2-zoneinfo.sunborngame.com/a/").as_deref(),
            Some("https://127.0.0.1/a/")
        );
    }

    #[test]
    fn policies_do_not_cross_match() {
        assert!(!CN.should_redirect("https://gf2-zoneinfo-asia.haoplay.com/x"));
        assert_eq!(
            global_redirect("https://gf2-zoneinfo.sunborngame.com/zone/gatelist"),
            None
        );
        assert_eq!(
            global_redirect("https://gf2-bbs.exiliumgf.com/release"),
            None
        );
    }
}
