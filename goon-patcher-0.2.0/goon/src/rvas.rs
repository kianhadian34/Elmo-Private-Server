//! Build profiles for `GameAssembly.dll`.
//!
//! A profile pairs the loaded image's `SizeOfImage` with the two hook sites the
//! patcher uses, each carrying the exact bytes expected at that offset. Every site is
//! verified before any hook is installed (Phase 46); an unknown build or a single
//! mismatched signature means zero hooks.

use crate::util;

/// One hook location, with the signature that must be present before it is used.
pub struct HookSite {
    /// Human-readable name, used in diagnostics.
    pub name: &'static str,
    /// Offset from the `GameAssembly.dll` image base.
    pub rva: usize,
    /// Bytes expected at `rva`.
    pub sig: &'static [u8],
}

/// Everything the patcher knows about one client build.
pub struct BuildProfile {
    pub id: &'static str,
    pub client_version: &'static str,
    /// PE `SizeOfImage` of the loaded module. This is the build discriminator.
    pub image_size: u64,
    /// Routing policy for this build. The validated profile is the single source of truth
    /// for both hook RVAs and URL rewriting (Phase 52).
    pub policy: util::HostPolicy,
    pub make_initial_url: HookSite,
    pub set_request_header: HookSite,
}

impl BuildProfile {
    /// The two sites, in validation order.
    pub fn sites(&self) -> [&HookSite; 2] {
        [&self.make_initial_url, &self.set_request_header]
    }
}

/// A build profile that has passed validation.
///
/// The inner field is private to this module and populated **only** by [`detect`], so a
/// value of this type is proof that the image's `SizeOfImage` matched a known profile and
/// that every hook site's signature was verified against the loaded image (Phase 50).
///
/// [`Gf2Context::new`](crate::modules::Gf2Context) takes this type rather than a raw
/// `&BuildProfile`, which makes installing hooks without successful validation
/// unrepresentable inside the crate.
#[derive(Clone, Copy)]
pub struct ValidatedProfile(&'static BuildProfile);

impl ValidatedProfile {
    /// The validated profile.
    pub fn get(self) -> &'static BuildProfile {
        self.0
    }
}

impl std::ops::Deref for ValidatedProfile {
    type Target = BuildProfile;

    fn deref(&self) -> &Self::Target {
        self.0
    }
}

// Signatures recorded in Phases 39-41. Both prologues are byte-identical in the two
// builds, so they act as an integrity check on the RVA; `SizeOfImage` is what actually
// discriminates the builds.
const SIG_MAKE_INITIAL_URL: &[u8] = &[
    0x48, 0x89, 0x4C, 0x24, 0x08, 0x55, 0x56, 0x57, 0x41, 0x56, 0x41, 0x57, 0x48, 0x83, 0xEC, 0x70,
    0x48, 0x8D, 0x6C, 0x24,
];
const SIG_SET_REQUEST_HEADER: &[u8] = &[
    0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x74, 0x24, 0x10, 0x57, 0x48, 0x83, 0xEC, 0x40, 0x49,
    0x8B, 0xF8, 0x48, 0x8B,
];

/// CN client `4.0.5136` (Phases 37, 39, 41).
static CN: BuildProfile = BuildProfile {
    id: "cn-4.0.5136",
    client_version: "4.0.5136",
    image_size: util::IMAGE_SIZE_CN,
    policy: util::HostPolicy::LegacyCn,
    make_initial_url: HookSite {
        name: "MakeInitialUrl",
        rva: 0x012B_9150,
        sig: SIG_MAKE_INITIAL_URL,
    },
    set_request_header: HookSite {
        name: "SetRequestHeader",
        rva: 0x012B_1100,
        sig: SIG_SET_REQUEST_HEADER,
    },
};

/// Global client `2.0.3936.0.14631` (Phases 39, 41).
static GLOBAL: BuildProfile = BuildProfile {
    id: "global-2.0.3936.14631",
    client_version: "2.0.3936",
    image_size: util::IMAGE_SIZE_GLOBAL,
    policy: util::HostPolicy::GlobalHaoplay,
    make_initial_url: HookSite {
        name: "MakeInitialUrl",
        rva: 0x034E_02E0,
        sig: SIG_MAKE_INITIAL_URL,
    },
    set_request_header: HookSite {
        name: "SetRequestHeader",
        rva: 0x034D_82F0,
        sig: SIG_SET_REQUEST_HEADER,
    },
};

/// Standalone Global client `2.7.4330` (Mica channel, US region).
///
/// This build is neither the CN client nor the HaoPlay Steam build: it reports
/// `ChannelType:Mica`, `RegionServerType:OverSeas` and talks to `sunborngame.com` US hosts.
///
/// The RVAs below were not carried over from another profile — they were derived from this
/// binary. The two prologues are present but not unique (23 and 253 hits), so candidates were
/// ranked by their inter-site distance against the known layouts. This pair sits in the `il2cpp`
/// section, in the same relative order, at exactly the CN layout's delta of 0x8050:
///
/// ```text
///   reference cn-4.0.5136:  delta make-set = 0x8050
///     err = 0.000  make=0x039D7730  set=0x039CF6E0  delta=0x8050
/// ```
///
/// The signature check therefore only proves the prologue, not the identification. The real
/// confirmation is behavioural: the patcher must log the zone-info URL being rewritten when the
/// client starts. Until that is observed, treat these RVAs as unconfirmed.
static STANDALONE_GLOBAL: BuildProfile = BuildProfile {
    id: "global-2.7.4330-mica-us",
    client_version: "2.7.4330",
    image_size: util::IMAGE_SIZE_STANDALONE_GLOBAL,
    policy: util::HostPolicy::GlobalMicaUs,
    make_initial_url: HookSite {
        name: "MakeInitialUrl",
        rva: 0x039D_7730,
        sig: SIG_MAKE_INITIAL_URL,
    },
    set_request_header: HookSite {
        name: "SetRequestHeader",
        rva: 0x039C_F6E0,
        sig: SIG_SET_REQUEST_HEADER,
    },
};

/// Standalone Global (Mica channel) client `3.0.5400` — the 2026-10 update.
///
/// Derived, not carried over. Two independent facts pin each RVA:
///
/// * a 32-byte window taken from the `2.7.4330` body of `MakeInitialUrl` occurs **exactly once**
///   in this image — at `file 0x3E79F40` = `RVA 0x3E7AB40`;
/// * the `make - set` distance is `0x8050` in `2.7.4330`, and the byte at
///   `0x3E7AB40 - 0x8050` is a `SetRequestHeader` prologue preceded by `CC` padding, i.e. a
///   function boundary rather than a coincidence inside a body.
///
/// Both sites still start with `SIG_MAKE_INITIAL_URL` / `SIG_SET_REQUEST_HEADER`, which is what
/// `check_site` verifies at install time. Behavioural confirmation is the patcher logging a
/// rewritten zone-info URL and the emulator receiving the SDK request on 443.
static STANDALONE_GLOBAL_3_0: BuildProfile = BuildProfile {
    id: "global-3.0.5400-mica-us",
    client_version: "3.0.5400",
    image_size: util::IMAGE_SIZE_STANDALONE_GLOBAL_3_0,
    policy: util::HostPolicy::GlobalMicaUs,
    make_initial_url: HookSite {
        name: "MakeInitialUrl",
        rva: 0x3E7A_B40,
        sig: SIG_MAKE_INITIAL_URL,
    },
    set_request_header: HookSite {
        name: "SetRequestHeader",
        rva: 0x3E72_AF0,
        sig: SIG_SET_REQUEST_HEADER,
    },
};

/// HaoPlay **Steam** client `3.0.5388` — the retail build.
///
/// Derived 2026-11-29 (see `util::IMAGE_SIZE_HAOPLAY_3_0` for the derivation). Its SDK host is
/// `gf2-zoneinfo-intl.haoplay.com`, which the `GlobalHaoplay` policy already allows, so only the
/// image size and the two RVAs differ from the standalone profile.
static HAOPLAY_3_0: BuildProfile = BuildProfile {
    id: "haoplay-3.0.5388",
    client_version: "3.0.5388",
    image_size: util::IMAGE_SIZE_HAOPLAY_3_0,
    policy: util::HostPolicy::GlobalHaoplay,
    make_initial_url: HookSite {
        name: "MakeInitialUrl",
        rva: 0x0384_93F0,
        sig: SIG_MAKE_INITIAL_URL,
    },
    set_request_header: HookSite {
        name: "SetRequestHeader",
        rva: 0x0384_13A0,
        sig: SIG_SET_REQUEST_HEADER,
    },
};

/// All supported builds. Private: a raw profile must not leave this module.
static PROFILES: [&BuildProfile; 5] =
    [&CN, &GLOBAL, &STANDALONE_GLOBAL, &STANDALONE_GLOBAL_3_0, &HAOPLAY_3_0];

/// Select the profile whose `SizeOfImage` matches.
///
/// Pure: no memory access, so it is directly testable. Unknown sizes are an error
/// naming the builds we do support — there is no default profile.
///
/// Private on purpose: this returns an unvalidated profile, so only [`detect`] may hand
/// one out (wrapped in [`ValidatedProfile`]). Tests reach it because they are a child
/// module of this one.
fn select_profile(image_size: u64) -> Result<&'static BuildProfile, String> {
    PROFILES
        .iter()
        .copied()
        .find(|profile| profile.image_size == image_size)
        .ok_or_else(|| {
            let known: Vec<String> = PROFILES
                .iter()
                .map(|profile| format!("{} ({:#x})", profile.id, profile.image_size))
                .collect();
            format!(
                "unrecognised GameAssembly.dll: SizeOfImage {image_size:#x}; known builds: {}",
                known.join(", ")
            )
        })
}

/// Check that a site lies wholly inside an image of `image_size` bytes.
///
/// Pure. An RVA whose `rva + len` overflows the address space, or which does not
/// fit inside `image_size`, is rejected rather than wrapped or saturated.
pub fn site_bounds(image_size: u64, site: &HookSite) -> Result<(), String> {
    // `checked_add`, not `saturating_add`: saturation maps an overflowing rva onto
    // `usize::MAX`, which then passes the `> image_size` comparison whenever
    // `image_size` is itself near the top of the range. An overflow means the site
    // cannot fit inside any image, so it is rejected outright (Phase 66).
    let Some(end) = site.rva.checked_add(site.sig.len()) else {
        return Err(format!(
            "{}: rva {:#x} (len {}) overflows the address space",
            site.name,
            site.rva,
            site.sig.len()
        ));
    };

    if site.rva == 0 || site.sig.is_empty() || end as u64 > image_size {
        return Err(format!(
            "{}: rva {:#x} (len {}) is outside the image",
            site.name,
            site.rva,
            site.sig.len()
        ));
    }

    Ok(())
}

/// Compare the bytes found at a site against its expected signature.
///
/// Pure. A short read is an error, never a panic; trailing bytes beyond the
/// signature length are ignored.
pub fn site_matches(actual: &[u8], site: &HookSite) -> Result<(), String> {
    if actual.len() < site.sig.len() {
        return Err(format!(
            "{}: short read at rva {:#x} ({} of {} bytes)",
            site.name,
            site.rva,
            actual.len(),
            site.sig.len()
        ));
    }

    let actual = &actual[..site.sig.len()];
    if actual != site.sig {
        return Err(format!(
            "{}: signature mismatch at rva {:#x} (expected {:02x?}, found {:02x?})",
            site.name, site.rva, site.sig, actual
        ));
    }

    Ok(())
}

/// Identify the loaded image and verify every hook site against its profile.
///
/// All three sites are checked before returning, so a caller that installs only on
/// `Ok` can never install a hook against a partially validated build. The error
/// describes every failure, not just the first.
///
/// This is the **only** place a [`ValidatedProfile`] is constructed (Phase 50).
pub unsafe fn detect(base: usize) -> Result<ValidatedProfile, String> {
    let image_size = util::image_size(base)
        .ok_or_else(|| "GameAssembly.dll: PE headers unreadable or implausible".to_string())?;

    let profile = select_profile(image_size)?;

    let mut failures = Vec::new();
    for site in profile.sites() {
        if let Err(failure) = check_site(base, image_size, site) {
            failures.push(failure);
        }
    }

    if failures.is_empty() {
        Ok(ValidatedProfile(profile))
    } else {
        Err(failures.join("; "))
    }
}

/// Bounds-check one site, read exactly its signature length, then compare.
///
/// The only unsafe step is the read, and it happens strictly after `site_bounds`.
unsafe fn check_site(base: usize, image_size: u64, site: &HookSite) -> Result<(), String> {
    site_bounds(image_size, site)?;

    let actual = std::slice::from_raw_parts((base + site.rva) as *const u8, site.sig.len());
    site_matches(actual, site)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::util::{IMAGE_SIZE_CN, IMAGE_SIZE_GLOBAL, IMAGE_SIZE_HAOPLAY_3_0};

    const S4: &[u8] = &[0xDE, 0xAD, 0xBE, 0xEF];

    fn site(rva: usize, sig: &'static [u8]) -> HookSite {
        HookSite {
            name: "TestSite",
            rva,
            sig,
        }
    }

    #[test]
    fn select_profile_maps_both_known_sizes() {
        let cn = select_profile(IMAGE_SIZE_CN).expect("CN size must select a profile");
        assert_eq!(cn.id, "cn-4.0.5136");
        assert_eq!(cn.make_initial_url.rva, 0x012B_9150);

        let global = select_profile(IMAGE_SIZE_GLOBAL).expect("Global size must select a profile");
        assert_eq!(global.id, "global-2.0.3936.14631");
        assert_eq!(global.set_request_header.rva, 0x034D_82F0);

        let steam = select_profile(IMAGE_SIZE_HAOPLAY_3_0)
            .expect("HaoPlay 3.0.5388 size must select a profile");
        assert_eq!(steam.id, "haoplay-3.0.5388");
        assert_eq!(steam.make_initial_url.rva, 0x0384_93F0);
        assert_eq!(steam.set_request_header.rva, 0x0384_13A0);
        assert_eq!(
            steam.make_initial_url.rva - steam.set_request_header.rva,
            0x8050,
            "the Steam pair must keep the layout's 0x8050 delta"
        );
    }

    #[test]
    fn select_profile_rejects_unknown_sizes() {
        for size in [
            0u64,
            1,
            78_887_616, // Global *file* size, not SizeOfImage
            IMAGE_SIZE_CN - 1,
            IMAGE_SIZE_CN + 1,
            IMAGE_SIZE_GLOBAL - 1,
            IMAGE_SIZE_GLOBAL + 1,
            u64::MAX,
        ] {
            assert!(
                select_profile(size).is_err(),
                "SizeOfImage {size:#x} must not select a profile"
            );
        }
    }

    #[test]
    fn unknown_size_error_names_the_supported_builds() {
        let message = select_profile(0x1234).err().unwrap();
        assert!(message.contains("cn-4.0.5136"), "got: {message}");
        assert!(message.contains("global-2.0.3936.14631"), "got: {message}");
    }

    #[test]
    fn profiles_are_distinct_so_selection_is_unambiguous() {
        // A duplicated SizeOfImage would make `find` return whichever came first.
        assert_ne!(CN.image_size, GLOBAL.image_size);
        assert_ne!(CN.id, GLOBAL.id);
        assert_ne!(CN.make_initial_url.rva, GLOBAL.make_initial_url.rva);
        assert_ne!(CN.set_request_header.rva, GLOBAL.set_request_header.rva);
    }

    #[test]
    fn every_profile_carries_its_own_routing_policy() {
        // Moved here from util.rs in Phase 52: the size -> policy mapping now lives on the
        // profile, so this is the only place the invariant can be asserted.
        assert_eq!(CN.policy, util::HostPolicy::LegacyCn);
        assert_eq!(GLOBAL.policy, util::HostPolicy::GlobalHaoplay);
        // A Global build must never inherit CN routing rules.
        assert_ne!(GLOBAL.policy, util::HostPolicy::LegacyCn);
    }

    #[test]
    fn every_shipped_site_fits_inside_its_own_image() {
        for profile in [&CN, &GLOBAL, &STANDALONE_GLOBAL, &STANDALONE_GLOBAL_3_0] {
            for site in profile.sites() {
                assert!(
                    site_bounds(profile.image_size, site).is_ok(),
                    "{} / {} does not fit",
                    profile.id,
                    site.name
                );
                assert!(!site.sig.is_empty());
            }
        }
    }

    #[test]
    fn every_profile_exposes_only_the_network_sites() {
        // Phase 74 removed the certificate-validation site. A profile must describe
        // exactly the hooks the installer still attaches, and no TLS site.
        for profile in [&CN, &GLOBAL, &STANDALONE_GLOBAL, &STANDALONE_GLOBAL_3_0] {
            let sites = profile.sites();
            assert_eq!(sites.len(), 2);
            assert_eq!(sites[0].name, "MakeInitialUrl");
            assert_eq!(sites[1].name, "SetRequestHeader");
            assert!(
                !sites.iter().any(|site| site.name.contains("Cert")),
                "{} still advertises a certificate hook",
                profile.id
            );
        }
    }

    #[test]
    fn site_bounds_rejects_zero_rva_and_empty_signature() {
        assert!(site_bounds(0x1000, &site(0, S4)).is_err());
        assert!(site_bounds(0x1000, &site(0x10, &[])).is_err());
    }

    #[test]
    fn site_bounds_accepts_exact_fit_and_rejects_one_byte_over() {
        // rva + len == image_size is the last legal position.
        assert!(site_bounds(0x14, &site(0x10, S4)).is_ok());
        assert!(site_bounds(0x13, &site(0x10, S4)).is_err());
    }

    #[test]
    fn site_bounds_rejects_huge_rva_without_overflowing() {
        let huge = site(usize::MAX, S4);
        assert!(site_bounds(u64::MAX, &huge).is_err());
        assert!(site_bounds(IMAGE_SIZE_CN, &huge).is_err());
    }

    #[test]
    fn site_matches_accepts_expected_bytes() {
        assert!(site_matches(S4, &site(0x10, S4)).is_ok());
    }

    #[test]
    fn site_matches_ignores_trailing_bytes() {
        let longer = [0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x11];
        assert!(site_matches(&longer, &site(0x10, S4)).is_ok());
    }

    #[test]
    fn site_matches_rejects_a_single_flipped_byte() {
        let wrong = [0xDE, 0xAD, 0xBE, 0xEE];
        assert!(site_matches(&wrong, &site(0x10, S4)).is_err());
    }

    #[test]
    fn site_matches_rejects_short_input_without_panicking() {
        assert!(site_matches(&[], &site(0x10, S4)).is_err());
        assert!(site_matches(&[0xDE], &site(0x10, S4)).is_err());
    }

    #[test]
    fn validated_profile_preserves_the_selected_profile() {
        // Construction is private to this module, which is why this test can build one.
        let selected = select_profile(IMAGE_SIZE_CN).expect("CN size must select a profile");
        let validated = ValidatedProfile(selected);

        assert_eq!(validated.id, selected.id);
        assert_eq!(validated.get().id, selected.id);
        assert_eq!(
            validated.make_initial_url.rva,
            selected.make_initial_url.rva
        );

        // `Gf2Context::new` receives it twice in `lib.rs`, so it must be Copy.
        let copied = validated;
        assert_eq!(copied.id, validated.id);
    }
}
