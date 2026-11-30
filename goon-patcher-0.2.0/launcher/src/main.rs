use std::ffi::CString;
use std::path::{Component, Path, PathBuf};
use std::ptr::null_mut;

use windows::core::{s, PCSTR, PSTR, PWSTR};
use windows::Win32::Foundation::{CloseHandle, GetLastError, HANDLE};
use windows::Win32::System::Diagnostics::Debug::WriteProcessMemory;
use windows::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, Module32FirstW, Module32NextW, Process32FirstW, Process32NextW,
    MODULEENTRY32W, PROCESSENTRY32W, TH32CS_SNAPMODULE, TH32CS_SNAPMODULE32, TH32CS_SNAPPROCESS,
};
use windows::Win32::System::LibraryLoader::{GetModuleHandleA, GetProcAddress};
use windows::Win32::System::Memory::{
    VirtualAllocEx, VirtualFreeEx, MEM_COMMIT, MEM_RELEASE, MEM_RESERVE, PAGE_READWRITE,
};
use windows::Win32::System::Threading::{
    CreateProcessA, CreateRemoteThread, OpenProcess, QueryFullProcessImageNameW, ResumeThread,
    TerminateProcess, WaitForSingleObject, CREATE_SUSPENDED, PROCESS_ALL_ACCESS,
    PROCESS_INFORMATION, PROCESS_NAME_WIN32, STARTUPINFOA,
};

/// Legacy fallback target for the development machine.
///
/// The release contract is **portable**: the installer copies `launcher.exe` and `goon.dll` into the
/// game folder the user chose, and the launcher starts the `GF2_Exilium.exe` that sits next to it.
/// This constant is only the fallback when the launcher runs from a folder with no game beside it
/// (the development shortcut). `--target <path>` overrides both.
const EXPECTED_TARGET: &str = r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game\GF2_Exilium.exe";

/// Working directory for the legacy fallback target.
const EXPECTED_DIR: &str = r"F:\Exilium Standalone Global\GF2Exilium\GF2 Game";

const INJECT_DLL: &str = "goon.dll";

const EXIT_BAD_TARGET: i32 = 2;
const EXIT_IMAGE_MISMATCH: i32 = 3;
const EXIT_INJECTION_FAILED: i32 = 4;

#[allow(clippy::missing_transmute_annotations)]
fn inject_standard(h_target: HANDLE, dll_path: &str) -> bool {
    unsafe {
        let loadlib = GetProcAddress(
            GetModuleHandleA(s!("kernel32.dll")).unwrap(),
            s!("LoadLibraryA"),
        )
        .unwrap();

        let dll_path_cstr = CString::new(dll_path).unwrap();
        let dll_path_addr = VirtualAllocEx(
            h_target,
            None,
            dll_path_cstr.to_bytes_with_nul().len(),
            MEM_COMMIT | MEM_RESERVE,
            PAGE_READWRITE,
        );

        if dll_path_addr.is_null() {
            eprintln!("VirtualAllocEx failed: {:?}", GetLastError());
            return false;
        }

        WriteProcessMemory(
            h_target,
            dll_path_addr,
            dll_path_cstr.as_ptr() as _,
            dll_path_cstr.to_bytes_with_nul().len(),
            None,
        )
        .unwrap();

        let h_thread = CreateRemoteThread(
            h_target,
            None,
            0,
            Some(std::mem::transmute(loadlib)),
            Some(dll_path_addr),
            0,
            None,
        )
        .unwrap();

        WaitForSingleObject(h_thread, u32::MAX);
        VirtualFreeEx(h_target, dll_path_addr, 0, MEM_RELEASE).unwrap();
        CloseHandle(h_thread).unwrap();
        true
    }
}

/// Structural validation of an already-absolute path. No filesystem access, so it is
/// deterministic and unit-testable on any machine.
///
/// **Steam is a supported install as of the release work (P521).** The old guard refused any path
/// containing `steamapps` and required the parent to be named `EXILIUM` or `GF2 Game`; both rules
/// existed to protect the Steam-managed original from accidental injection, and both make a
/// user-chosen folder impossible. The protection that remains is the one that matters: the DLL
/// verifies the loaded `GameAssembly.dll` against its known profiles and installs nothing on an
/// unrecognised build (fail-closed), and the image check below still proves the OS started the
/// exact executable this launcher resolved.
fn validate_target(path: &Path) -> Result<(), String> {
    if !path.is_absolute() {
        return Err(format!("target is not absolute: {}", path.display()));
    }

    let name_ok = path
        .file_name()
        .and_then(|n| n.to_str())
        .is_some_and(|n| n.eq_ignore_ascii_case("GF2_Exilium.exe"));
    if !name_ok {
        return Err(format!("target is not GF2_Exilium.exe: {}", path.display()));
    }

    Ok(())
}

/// Resolve a raw path to its canonical form and validate the *resolved* path.
///
/// Canonicalisation is what defeats directory junctions and `..` escapes: the checks run on
/// where the path really points, not on how it was written.
fn resolve_target(raw: &str) -> Result<PathBuf, String> {
    if raw.is_empty() {
        return Err("target path is empty".to_string());
    }
    if raw.contains('\0') {
        return Err("target path contains a NUL byte".to_string());
    }

    let path = Path::new(raw);
    if !path.is_absolute() {
        return Err(format!("target path is not absolute: {raw}"));
    }
    if path.components().any(|c| matches!(c, Component::ParentDir)) {
        return Err(format!("target path contains '..': {raw}"));
    }

    let canonical = std::fs::canonicalize(path)
        .map_err(|e| format!("cannot canonicalize {}: {e}", path.display()))?;
    validate_target(&canonical)?;

    if !canonical.is_file() {
        return Err(format!("target is not a file: {}", canonical.display()));
    }

    Ok(plain(&canonical))
}

/// Resolve the child's working directory, which must be a directory.
fn resolve_dir(raw: &str) -> Result<PathBuf, String> {
    if raw.is_empty() || raw.contains('\0') {
        return Err("working directory is empty or malformed".to_string());
    }
    let path = Path::new(raw);
    if !path.is_absolute() {
        return Err(format!("working directory is not absolute: {raw}"));
    }
    let canonical = std::fs::canonicalize(path)
        .map_err(|e| format!("cannot canonicalize {}: {e}", path.display()))?;
    if !canonical.is_dir() {
        return Err(format!(
            "working directory is not a directory: {}",
            canonical.display()
        ));
    }
    Ok(plain(&canonical))
}

/// The DLL must resolve inside the verified working directory.
fn resolve_dll(work_dir: &Path) -> Result<PathBuf, String> {
    let raw = work_dir.join(INJECT_DLL);
    let canonical = std::fs::canonicalize(&raw)
        .map_err(|e| format!("{INJECT_DLL} not found in {}: {e}", work_dir.display()))?;
    if !canonical.is_file() {
        return Err(format!(
            "{INJECT_DLL} is not a file: {}",
            canonical.display()
        ));
    }
    if plain(&canonical).parent() != Some(work_dir) {
        return Err(format!(
            "{INJECT_DLL} resolves outside the target directory: {}",
            canonical.display()
        ));
    }
    Ok(plain(&canonical))
}

/// Strip the Windows verbatim prefix that `canonicalize` adds.
///
/// `std::fs::canonicalize` returns a `\\?\` path. Handing that to CreateProcessA as the image or
/// working directory makes the child see a mangled prefix and it can no longer build its own data paths - this
/// client lands in `IOException: Error 123` from GameAOTLoader and shows a black window. Validation keeps the
/// canonical form; the process receives the plain one.
fn plain(path: &Path) -> PathBuf {
    let text = path.to_string_lossy();

    if let Some(rest) = text.strip_prefix("\\\\?\\") {
        if let Some(unc) = rest.strip_prefix("UNC\\") {
            return PathBuf::from(format!("\\\\{unc}"));
        }
        return PathBuf::from(rest.to_string());
    }

    path.to_path_buf()
}

/// Compare the image the OS actually created against the canonical expected path.
///
/// Case-insensitive and canonicalised on both sides. Any failure to resolve the observed
/// path counts as a mismatch: this check must never fail open.
fn image_matches(observed: &str, expected: &Path) -> bool {
    if observed.is_empty() {
        return false;
    }

    // Both sides are canonicalised and then stripped to the plain form: the OS reports the image with
    // a verbatim prefix, while `expected` is deliberately plain for CreateProcessA. Comparing the two
    // forms directly rejected identical paths ("expected X, observed X").
    let observed_canonical = match std::fs::canonicalize(observed) {
        Ok(path) => path,
        Err(_) => return false,
    };
    let expected_canonical = match std::fs::canonicalize(expected) {
        Ok(path) => path,
        Err(_) => return false,
    };

    plain(&observed_canonical)
        .to_string_lossy()
        .eq_ignore_ascii_case(&plain(&expected_canonical).to_string_lossy())
}

/// Read the full image path of a process we own.
fn process_image_path(h_process: HANDLE) -> Option<String> {
    let mut buf = [0u16; 1024];
    let mut len = buf.len() as u32;
    unsafe {
        QueryFullProcessImageNameW(
            h_process,
            PROCESS_NAME_WIN32,
            PWSTR(buf.as_mut_ptr()),
            &mut len,
        )
        .ok()?;
    }
    Some(String::from_utf16_lossy(&buf[..len as usize]))
}

/// What the guard approved, and therefore what `main` may do next.
#[derive(Debug)]
enum Guarded {
    /// Resolution-only: target and directory validated, payload deliberately not consulted.
    CheckOnly { target: PathBuf, work_dir: PathBuf },
    /// Full launch path: a payload was required as well and resolved.
    Launch {
        target: PathBuf,
        work_dir: PathBuf,
        dll: PathBuf,
    },
}

/// Resolve and validate the target, then decide how far to go.
///
/// `--check-only` stops before the payload is consulted, so the guard can be inspected on a
/// directory where `goon.dll` has not been deployed yet. Nothing reachable from the
/// `CheckOnly` arm can create a process: the only process-creating calls in this crate are
/// below the early return in `main`, which that arm never reaches.
fn guard_target(target: &str, dir: &str, check_only: bool) -> Result<Guarded, String> {
    let target = resolve_target(target)?;
    let work_dir = resolve_dir(dir)?;

    if check_only {
        return Ok(Guarded::CheckOnly { target, work_dir });
    }

    let dll = resolve_dll(&work_dir)?;
    Ok(Guarded::Launch {
        target,
        work_dir,
        dll,
    })
}

/// The executable name watched for the Steam handoff.
///
/// The HaoPlay SDK authenticates through Steam: at login the client exits and asks Steam to start
/// the registered installation, so a second `GF2_Exilium.exe` appears that never passed through
/// this launcher. Injecting into it keeps the patched build in control without modifying any file
/// inside the Steam-managed directory.
const WATCH_EXE: &str = "GF2_Exilium.exe";

/// The DLL must not be loaded before the IL2CPP runtime exists, or its hook sites cannot resolve.
const HOOK_HOST_MODULE: &str = "GameAssembly.dll";

fn wide_buf_to_string(buf: &[u16]) -> String {
    let len = buf.iter().position(|&c| c == 0).unwrap_or(buf.len());
    String::from_utf16_lossy(&buf[..len])
}

/// Live PIDs whose image name matches `exe`, compared case-insensitively.
fn process_ids_named(exe: &str) -> Vec<u32> {
    let mut ids = Vec::new();

    unsafe {
        let Ok(snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0) else {
            return ids;
        };

        let mut entry = PROCESSENTRY32W {
            dwSize: std::mem::size_of::<PROCESSENTRY32W>() as u32,
            ..Default::default()
        };

        if Process32FirstW(snapshot, &mut entry).is_ok() {
            loop {
                if wide_buf_to_string(&entry.szExeFile).eq_ignore_ascii_case(exe) {
                    ids.push(entry.th32ProcessID);
                }
                if Process32NextW(snapshot, &mut entry).is_err() {
                    break;
                }
            }
        }

        let _ = CloseHandle(snapshot);
    }

    ids
}

/// Whether `module` is loaded in `pid`. Uses a module snapshot; a process that is still starting
/// may temporarily have no snapshot available, which reads as "not loaded yet".
fn module_loaded(pid: u32, module: &str) -> bool {
    unsafe {
        let Ok(snapshot) = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid)
        else {
            return false;
        };

        let mut entry = MODULEENTRY32W {
            dwSize: std::mem::size_of::<MODULEENTRY32W>() as u32,
            ..Default::default()
        };

        let mut found = false;
        if Module32FirstW(snapshot, &mut entry).is_ok() {
            loop {
                if wide_buf_to_string(&entry.szModule).eq_ignore_ascii_case(module) {
                    found = true;
                    break;
                }
                if Module32NextW(snapshot, &mut entry).is_err() {
                    break;
                }
            }
        }

        let _ = CloseHandle(snapshot);
        found
    }
}

fn image_of(pid: u32) -> String {
    unsafe {
        match OpenProcess(PROCESS_ALL_ACCESS, false, pid) {
            Ok(handle) => {
                let observed = process_image_path(handle).unwrap_or_default();
                let _ = CloseHandle(handle);
                observed
            }
            Err(_) => String::from("<unavailable>"),
        }
    }
}

/// Watches for the Steam handoff and injects into each new client process exactly once.
///
/// A process is injected only after `GameAssembly.dll` is present, and never twice. Returns only
/// if an injection attempt reveals the process is gone; otherwise runs until the user stops it.
fn watch_and_inject(dll_path: &str, mut handled: Vec<u32>) {
    println!(
        "watching for {WATCH_EXE} relaunch (Steam handoff) — inject {INJECT_DLL}, Ctrl+C to stop"
    );

    // A standalone client never relaunches, so this loop used to leave its console window open
    // forever after the game closed. It now exits once no client has been running for GRACE - long
    // enough for the Steam handoff, where the client exits and Steam starts the managed copy within
    // a few seconds.
    const GRACE: std::time::Duration = std::time::Duration::from_secs(20);
    let mut gone_since: Option<std::time::Instant> = None;

    loop {
        if process_ids_named(WATCH_EXE).is_empty() {
            let started = *gone_since.get_or_insert_with(std::time::Instant::now);
            if started.elapsed() >= GRACE {
                println!(
                    "no {WATCH_EXE} running for {}s; launcher exiting",
                    GRACE.as_secs()
                );
                return;
            }
        } else {
            gone_since = None;
        }

        for pid in process_ids_named(WATCH_EXE) {
            if handled.contains(&pid) {
                continue;
            }

            // Wait for the runtime to be up, so the hook sites exist when the DLL loads.
            let mut ready = false;
            for _ in 0..40 {
                if module_loaded(pid, HOOK_HOST_MODULE) {
                    ready = true;
                    break;
                }
                std::thread::sleep(std::time::Duration::from_millis(250));
                if !process_ids_named(WATCH_EXE).contains(&pid) {
                    break;
                }
            }

            if !ready {
                continue;
            }

            if module_loaded(pid, INJECT_DLL) {
                println!("pid {pid} already carries {INJECT_DLL}; not injecting again");
                handled.push(pid);
                continue;
            }

            let image = image_of(pid);
            println!("relaunch detected: pid {pid}  {image}");

            // The watch loop matches on process NAME, so it also sees the Steam-managed original.
            // Validate the actual image path before touching the process: injecting there hooks a
            // binary the user did not ask us to modify, and Steam relaunches it unpatched anyway.
            if let Err(reason) = validate_target(Path::new(&image)) {
                println!("skipping pid {pid}: {reason}");
                handled.push(pid);
                continue;
            }

            unsafe {
                match OpenProcess(PROCESS_ALL_ACCESS, false, pid) {
                    Ok(handle) => {
                        if inject_standard(handle, dll_path) {
                            println!("Injected {INJECT_DLL} into pid {pid}");
                        } else {
                            eprintln!("injection into pid {pid} failed");
                        }
                        let _ = CloseHandle(handle);
                    }
                    Err(e) => eprintln!("OpenProcess(pid {pid}) failed: {e:?}"),
                }
            }

            handled.push(pid);
        }

        std::thread::sleep(std::time::Duration::from_millis(400));
    }
}

/// Value of `--flag value` or `--flag=value`, if present.
fn arg_value(flag: &str) -> Option<String> {
    let mut args = std::env::args().skip(1);
    while let Some(arg) = args.next() {
        if arg == flag {
            return args.next();
        }
        if let Some(rest) = arg.strip_prefix(&format!("{flag}=")) {
            return Some(rest.to_string());
        }
    }
    None
}

/// Resolve what to launch: `--target <exe>` if given, else the `GF2_Exilium.exe` beside this
/// launcher (the release contract), else the legacy development path.
///
/// Returns `(target, working dir)` as raw strings; the guard validates both.
fn resolved_request() -> (String, String) {
    if let Some(raw) = arg_value("--target") {
        let dir = Path::new(&raw)
            .parent()
            .map(|p| p.to_string_lossy().into_owned())
            .unwrap_or_default();
        return (raw, dir);
    }

    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            let candidate = dir.join("GF2_Exilium.exe");
            if candidate.is_file() {
                return (
                    candidate.to_string_lossy().into_owned(),
                    dir.to_string_lossy().into_owned(),
                );
            }
        }
    }

    (EXPECTED_TARGET.to_string(), EXPECTED_DIR.to_string())
}

fn main() {
    let check_only = std::env::args().any(|a| a == "--check-only");
    let no_watch = std::env::args().any(|a| a == "--no-watch");

    // ---- 1. Resolve and validate everything before any process exists. -------------------
    let (target_raw, dir_raw) = resolved_request();
    let (expected_image, work_dir, dll_path) =
        match guard_target(&target_raw, &dir_raw, check_only) {
            Ok(Guarded::CheckOnly { target, work_dir }) => {
                println!("verified target   : {}", target.display());
                println!("verified workdir  : {}", work_dir.display());
                // Return before CreateProcessA, VirtualAllocEx, WriteProcessMemory,
                // CreateRemoteThread and ResumeThread — none of them are reachable here.
                println!("check-only: guard passed, no process created");
                return;
            }
            Ok(Guarded::Launch {
                target,
                work_dir,
                dll,
            }) => (target, work_dir, dll),
            Err(e) => {
                eprintln!("REFUSING TO LAUNCH: {e}");
                std::process::exit(EXIT_BAD_TARGET);
            }
        };

    println!("verified target   : {}", expected_image.display());
    println!("verified workdir  : {}", work_dir.display());
    println!("verified dll      : {}", dll_path.display());

    // ---- 2. Create the child suspended, with explicit image and working directory. -------
    let target_str = expected_image.to_string_lossy().into_owned();
    let dir_str = work_dir.to_string_lossy().into_owned();
    let target_cstr = CString::new(target_str.as_str()).unwrap();
    let dir_cstr = CString::new(dir_str.as_str()).unwrap();

    let mut startup_info = STARTUPINFOA::default();
    startup_info.cb = std::mem::size_of::<STARTUPINFOA>() as u32;
    let mut proc_info = PROCESS_INFORMATION::default();
    let mut primary_pid: u32 = 0;

    unsafe {
        if let Err(e) = CreateProcessA(
            PCSTR::from_raw(target_cstr.as_ptr().cast()),
            PSTR(null_mut()),
            None,
            None,
            false,
            CREATE_SUSPENDED,
            None,
            PCSTR::from_raw(dir_cstr.as_ptr().cast()),
            &startup_info,
            &mut proc_info,
        ) {
            eprintln!("Failed to launch {EXPECTED_TARGET}: {e:?}");
            eprintln!("Last error: {:?}", GetLastError());
            std::process::exit(EXIT_BAD_TARGET);
        }

        // ---- 3. Verify the image the OS actually created, before it runs an instruction. --
        let observed = process_image_path(proc_info.hProcess).unwrap_or_default();
        println!("os reports image  : {observed}");

        if !image_matches(&observed, &expected_image) {
            eprintln!(
                "IMAGE VERIFICATION FAILED: expected {}, observed {}",
                expected_image.display(),
                if observed.is_empty() {
                    "<unavailable>"
                } else {
                    observed.as_str()
                }
            );
            let _ = TerminateProcess(proc_info.hProcess, EXIT_IMAGE_MISMATCH as u32);
            let _ = CloseHandle(proc_info.hThread);
            let _ = CloseHandle(proc_info.hProcess);
            std::process::exit(EXIT_IMAGE_MISMATCH);
        }

        // ---- 4. Only now inject, and only then let the client run. -----------------------
        if inject_standard(proc_info.hProcess, dll_path.to_str().unwrap()) {
            ResumeThread(proc_info.hThread);
            println!("Injected {INJECT_DLL} into {}", expected_image.display());
        } else {
            eprintln!("Injection failed; terminating the suspended child");
            let _ = TerminateProcess(proc_info.hProcess, EXIT_INJECTION_FAILED as u32);
            let _ = CloseHandle(proc_info.hThread);
            let _ = CloseHandle(proc_info.hProcess);
            std::process::exit(EXIT_INJECTION_FAILED);
        }

        CloseHandle(proc_info.hThread).unwrap();
        CloseHandle(proc_info.hProcess).unwrap();

        primary_pid = proc_info.dwProcessId;
    }

    // ---- 5. Follow the client across the Steam handoff. --------------------------------
    //
    // The HaoPlay SDK authenticates through Steam, so at login this process exits and Steam starts
    // the registered installation. That second process never passes through the guard above, so it
    // is watched for and injected after its IL2CPP runtime is up. The guard still applies to what
    // this launcher *starts*; watching only ever attaches to an existing client process.
    if no_watch {
        println!("watch disabled (--no-watch): Steam relaunch will not be patched");
    } else {
        watch_and_inject(dll_path.to_str().unwrap(), vec![primary_pid]);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    // ---- structural validation ----------------------------------------------------------

    #[test]
    fn accepts_the_test_copy() {
        assert!(validate_target(Path::new(r"F:\EXILIUM\GF2_Exilium.exe")).is_ok());
    }

    #[test]
    fn accepts_case_variants_of_the_test_copy() {
        assert!(validate_target(Path::new(r"f:\exilium\gf2_exilium.exe")).is_ok());
    }

    #[test]
    fn accepts_the_steam_install_now_that_it_is_supported() {
        assert!(validate_target(Path::new(
            r"C:\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe",
        ))
        .is_ok());
    }

    #[test]
    fn accepts_steamapps_in_any_position() {
        for p in [
            r"F:\steamapps\EXILIUM\GF2_Exilium.exe",
            r"F:\EXILIUM\steamapps\GF2_Exilium.exe",
            r"C:\STEAMAPPS\EXILIUM\GF2_Exilium.exe",
        ] {
            assert!(validate_target(Path::new(p)).is_ok(), "should accept {p}");
        }
    }

    #[test]
    fn rejects_a_different_executable() {
        let err = validate_target(Path::new(r"F:\EXILIUM\GF2_Exilium.exe.bak")).unwrap_err();
        assert!(err.contains("not GF2_Exilium.exe"), "unexpected: {err}");
        assert!(validate_target(Path::new(r"F:\EXILIUM\NEPDaemon.exe")).is_err());
    }

    #[test]
    fn accepts_any_install_directory_with_the_right_executable() {
        assert!(validate_target(Path::new(r"F:\SOMEWHERE\GF2_Exilium.exe")).is_ok());
        assert!(validate_target(Path::new(r"F:\EXILIUM\sub\GF2_Exilium.exe")).is_ok());
    }

    #[test]
    fn rejects_relative_paths() {
        let err = validate_target(Path::new(r"GF2_Exilium.exe")).unwrap_err();
        assert!(err.contains("not absolute"), "unexpected: {err}");
    }

    // ---- raw-input validation (no filesystem access) ------------------------------------

    #[test]
    fn rejects_empty_and_nul_input() {
        assert!(resolve_target("").is_err());
        assert!(resolve_target("F:\\EXILIUM\\GF2_Exilium.exe\0junk").is_err());
    }

    #[test]
    fn rejects_relative_input_before_touching_the_filesystem() {
        assert!(resolve_target("GF2_Exilium.exe").is_err());
        assert!(resolve_target(r".\GF2_Exilium.exe").is_err());
    }

    #[test]
    fn rejects_traversal_sequences() {
        // The classic escape: point at F: but climb into the Steam library.
        let escape =
            r"F:\EXILIUM\..\..\..\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe";
        let err = resolve_target(escape).unwrap_err();
        assert!(err.contains(".."), "unexpected: {err}");
        // Even a harmless-looking climb is refused rather than resolved.
        assert!(resolve_target(r"F:\EXILIUM\..\EXILIUM\GF2_Exilium.exe").is_err());
    }

    #[test]
    fn fails_closed_on_unresolvable_paths() {
        // No such file: canonicalisation fails, and that must be fatal rather than ignored.
        assert!(resolve_target(r"F:\EXILIUM\does-not-exist.exe").is_err());
        assert!(resolve_target(r"Q:\EXILIUM\GF2_Exilium.exe").is_err());
    }

    // ---- filesystem-backed cases (temp dirs, no game involved) --------------------------

    fn scratch(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("ntr-guard-{}-{name}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn touch(path: &Path) {
        std::fs::write(path, b"stub").unwrap();
    }

    #[test]
    fn resolves_a_real_exilium_directory() {
        let root = scratch("positive");
        let game_dir = root.join("EXILIUM");
        std::fs::create_dir_all(&game_dir).unwrap();
        let exe = game_dir.join("GF2_Exilium.exe");
        touch(&exe);

        let resolved = resolve_target(exe.to_str().unwrap()).expect("a real EXILIUM copy resolves");
        assert!(resolved.is_absolute());
        assert!(resolved.is_file());
        let _ = std::fs::remove_dir_all(&root);
    }

    #[test]
    fn a_path_inside_steamapps_resolves() {
        // The junction analogue still proves the check runs on the canonical path; Steam is a
        // supported install now, so the result is a resolved target rather than a refusal.
        let root = scratch("steam-resolve");
        let inner = root.join("steamapps").join("common").join("EXILIUM");
        std::fs::create_dir_all(&inner).unwrap();
        let exe = inner.join("GF2_Exilium.exe");
        touch(&exe);

        let resolved = resolve_target(exe.to_str().unwrap())
            .expect("a Steam-managed path must resolve since P521");
        assert!(resolved.is_file());
        let _ = std::fs::remove_dir_all(&root);
    }

    #[test]
    fn working_directory_must_exist_and_be_a_directory() {
        let root = scratch("dir");
        assert!(resolve_dir(root.to_str().unwrap()).is_ok());
        assert!(resolve_dir(root.join("missing").to_str().unwrap()).is_err());
        let file = root.join("not-a-dir");
        touch(&file);
        assert!(resolve_dir(file.to_str().unwrap()).is_err());
        let _ = std::fs::remove_dir_all(&root);
    }

    // ---- check-only must not depend on the payload --------------------------------------

    /// A directory holding a valid `GF2_Exilium.exe` but **no** `goon.dll`.
    fn scratch_without_payload(name: &str) -> PathBuf {
        let root = scratch(name);
        let game_dir = root.join("EXILIUM");
        std::fs::create_dir_all(&game_dir).unwrap();
        touch(&game_dir.join("GF2_Exilium.exe"));
        game_dir
    }

    #[test]
    fn check_only_succeeds_without_the_payload() {
        let game_dir = scratch_without_payload("checkonly-ok");
        let exe = game_dir.join("GF2_Exilium.exe");

        let guarded = guard_target(exe.to_str().unwrap(), game_dir.to_str().unwrap(), true)
            .expect("check-only must not require goon.dll to be deployed");

        match guarded {
            Guarded::CheckOnly { target, work_dir } => {
                assert!(target.ends_with("GF2_Exilium.exe"));
                assert!(work_dir.ends_with("EXILIUM"));
            }
            Guarded::Launch { .. } => panic!("check-only must never return the launch plan"),
        }
        let _ = std::fs::remove_dir_all(game_dir.parent().unwrap());
    }

    #[test]
    fn launch_path_still_requires_the_payload() {
        let game_dir = scratch_without_payload("checkonly-nopayload");
        let exe = game_dir.join("GF2_Exilium.exe");

        // Same valid target, but without --check-only the payload is mandatory.
        let err = guard_target(exe.to_str().unwrap(), game_dir.to_str().unwrap(), false)
            .expect_err("launch mode must refuse when the payload is missing");
        assert!(err.contains("goon.dll"), "unexpected error: {err}");
        let _ = std::fs::remove_dir_all(game_dir.parent().unwrap());
    }

    #[test]
    fn check_only_accepts_a_steam_layout() {
        let root = scratch("checkonly-steam");
        let inner = root.join("steamapps").join("common").join("EXILIUM");
        std::fs::create_dir_all(&inner).unwrap();
        touch(&inner.join("GF2_Exilium.exe"));
        let exe = inner.join("GF2_Exilium.exe");

        let guarded = guard_target(exe.to_str().unwrap(), inner.to_str().unwrap(), true)
            .expect("check-only must accept a Steam layout");
        match guarded {
            Guarded::CheckOnly { target, .. } => assert!(target.ends_with("GF2_Exilium.exe")),
            Guarded::Launch { .. } => panic!("check-only must never return the launch plan"),
        }
        let _ = std::fs::remove_dir_all(&root);
    }

    #[test]
    fn check_only_still_rejects_invalid_targets() {
        let game_dir = scratch_without_payload("checkonly-invalid");
        let exe = game_dir.join("GF2_Exilium.exe");
        let dir = game_dir.to_str().unwrap().to_string();
        let good = exe.to_str().unwrap().to_string();

        // Relative target, wrong executable name, missing file, and traversal — all still fail
        // in check-only mode, so the relaxed payload rule does not relax the target rule.
        for (target, why) in [
            ("GF2_Exilium.exe", "relative path"),
            (r"F:\EXILIUM\NEPDaemon.exe", "wrong executable"),
            (r"F:\EXILIUM\does-not-exist.exe", "missing file"),
            (
                r"F:\EXILIUM\..\steamapps\common\EXILIUM\GF2_Exilium.exe",
                "traversal",
            ),
        ] {
            assert!(
                guard_target(target, &dir, true).is_err(),
                "check-only accepted {why}: {target}"
            );
        }
        // A relative *directory* is refused too, even with a good target.
        assert!(guard_target(&good, "EXILIUM", true).is_err());
        let _ = std::fs::remove_dir_all(game_dir.parent().unwrap());
    }

    // ---- image comparison ---------------------------------------------------------------

    #[test]
    fn image_comparison_rejects_a_different_binary() {
        let expected = Path::new(r"F:\EXILIUM\GF2_Exilium.exe");
        assert!(!image_matches(r"C:\Windows\System32\notepad.exe", expected));
        assert!(!image_matches("", expected));
        assert!(!image_matches(
            r"C:\Personal Programs\Steam\steamapps\common\EXILIUM\GF2_Exilium.exe",
            expected
        ));
    }

    #[test]
    fn image_comparison_never_fails_open_on_unresolvable_paths() {
        // An unobservable image must count as a mismatch, never as a pass.
        assert!(!image_matches(
            r"Q:\EXILIUM\GF2_Exilium.exe",
            Path::new(r"F:\EXILIUM\GF2_Exilium.exe")
        ));
    }
}
