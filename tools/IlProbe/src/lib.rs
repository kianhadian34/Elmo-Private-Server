//! Runtime name dump for the IL2CPP client.
//!
//! The client is IL2CPP (`GameAssembly.dll` is loaded; there is no `mono-*.dll` anywhere), which means:
//!   * `Assembly-CSharp.dll.bytes` holds reflection *stubs* — their bodies are placeholders, which is why every
//!     decompiler and our own byte scanner saw noise where code should be;
//!   * `global-metadata.dat` is encrypted at rest (plain magic, zero readable identifiers in 18 searches).
//!
//! At runtime the game has decrypted metadata in memory and exposes it through the `il2cpp_*` exports of
//! `GameAssembly.dll`. This shim walks that tree and writes `names.txt`:
//!
//! ```text
//! Assembly-CSharp<TAB>Namespace.Class<TAB>Method
//! ```
//!
//! so the client's own names for a system can be read without disassembling anything. Every step is logged and a
//! missing export is reported instead of crashing the game.

#![allow(non_snake_case)]

use std::ffi::{c_char, c_void, CStr, CString};
use std::fs::{File, OpenOptions};
use std::io::{BufWriter, Write};
use std::ptr;

#[link(name = "kernel32")]
extern "system" {
    fn GetModuleHandleW(name: *const u16) -> *mut c_void;
    fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *mut c_void;
    fn CreateThread(
        attributes: *mut c_void,
        stack_size: usize,
        start: Option<unsafe extern "system" fn(*mut c_void) -> u32>,
        parameter: *mut c_void,
        flags: u32,
        thread_id: *mut u32,
    ) -> *mut c_void;
    fn GetModuleFileNameW(module: *mut c_void, buffer: *mut u16, size: u32) -> u32;
    fn GetCurrentProcess() -> *mut c_void;
    fn VirtualQuery(address: *mut c_void, buffer: *mut MemoryBasicInformation, length: usize) -> usize;
}

const MEM_COMMIT: u32 = 0x1000;
const MEM_PRIVATE: u32 = 0x20000;
const PAGE_GUARD: u32 = 0x100;
const PAGE_NOACCESS: u32 = 0x01;

/// `MEMORY_BASIC_INFORMATION` for x64 (48 bytes).
#[repr(C)]
struct MemoryBasicInformation {
    base_address: *mut c_void,
    allocation_base: *mut c_void,
    allocation_protect: u32,
    alignment1: u32,
    region_size: usize,
    state: u32,
    protect: u32,
    mem_type: u32,
    alignment2: u32,
}

/// First four bytes of a `global-metadata.dat` header (0xFAB11BAF, little-endian on disk).
const METADATA_MAGIC: [u8; 4] = [0xAF, 0x1B, 0xB1, 0xFA];

const DLL_PROCESS_ATTACH: u32 = 1;

type DomainGet = unsafe extern "system" fn() -> *mut c_void;
type ThreadAttach = unsafe extern "system" fn(*mut c_void);
type DomainGetAssemblies = unsafe extern "system" fn(*mut c_void, *mut usize) -> *mut *mut c_void;
type AssemblyGetImage = unsafe extern "system" fn(*mut c_void) -> *mut c_void;
type ImageGetName = unsafe extern "system" fn(*mut c_void) -> *const c_char;
type ImageGetClassCount = unsafe extern "system" fn(*mut c_void) -> usize;
type ImageGetClass = unsafe extern "system" fn(*mut c_void, usize) -> *mut c_void;
type ClassGetName = unsafe extern "system" fn(*mut c_void) -> *const c_char;
type ClassGetNamespace = unsafe extern "system" fn(*mut c_void) -> *const c_char;
type ClassGetMethods = unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> *mut c_void;
type MethodGetName = unsafe extern "system" fn(*mut c_void) -> *const c_char;

#[no_mangle]
pub extern "system" fn DllMain(module: *mut c_void, reason: u32, _reserved: *mut c_void) -> i32 {
    if reason == DLL_PROCESS_ATTACH {
        // Never work under the loader lock.
        unsafe {
            CreateThread(ptr::null_mut(), 0, Some(worker), module, 0, ptr::null_mut());
        }
    }

    1
}

unsafe extern "system" fn worker(module: *mut c_void) -> u32 {
    let base = dll_directory(module);
    match run(&base) {
        Ok(()) => 0,
        Err(error) => {
            log(&base, &format!("failed: {error}"));
            1
        }
    }
}

unsafe fn dll_directory(module: *mut c_void) -> String {
    let mut buffer = [0u16; 1024];
    let length = GetModuleFileNameW(module, buffer.as_mut_ptr(), buffer.len() as u32) as usize;
    let path = String::from_utf16_lossy(&buffer[..length]);

    match path.rfind('\\') {
        Some(index) => path[..index].to_string(),
        None => ".".to_string(),
    }
}

fn log(base: &str, message: &str) {
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(format!("{base}\\ilprobe.log")) {
        let _ = writeln!(file, "{message}");
        let _ = file.flush();
    }
}

unsafe fn export(module: *mut c_void, name: &str) -> Option<*mut c_void> {
    let c_name = CString::new(name).ok()?;
    let address = GetProcAddress(module, c_name.as_ptr());

    if address.is_null() {
        None
    } else {
        Some(address)
    }
}

unsafe fn text(value: *const c_char) -> String {
    if value.is_null() {
        return String::new();
    }

    CStr::from_ptr(value).to_str().unwrap_or_default().to_string()
}

unsafe fn run(base: &str) -> Result<(), String> {
    let _ = File::create(format!("{base}\\ilprobe.log"));

    log(base, "ilprobe attached");

    // Do this first: it does not depend on any il2cpp export, and the plaintext metadata is what everything
    // else needs (names, then code addresses).
    scan_metadata(base);

    log(base, "metadata scan finished");

    let wide: Vec<u16> = "GameAssembly.dll".encode_utf16().chain(Some(0)).collect();
    let game = GetModuleHandleW(wide.as_ptr());

    if game.is_null() {
        return Err("GameAssembly.dll is not loaded".into());
    }

    log(base, "GameAssembly.dll found");

    macro_rules! resolve {
        ($name:literal, $ty:ty) => {
            match export(game, $name) {
                Some(address) => std::mem::transmute::<*mut c_void, $ty>(address),
                None => {
                    log(base, concat!("missing export: ", $name));
                    return Err(concat!("missing export ", $name).into());
                }
            }
        };
    }

    let domain_get: DomainGet = resolve!("il2cpp_domain_get", DomainGet);
    let thread_attach: ThreadAttach = resolve!("il2cpp_thread_attach", ThreadAttach);
    let domain_assemblies: DomainGetAssemblies = resolve!("il2cpp_domain_get_assemblies", DomainGetAssemblies);
    let assembly_image: AssemblyGetImage = resolve!("il2cpp_assembly_get_image", AssemblyGetImage);
    let image_name: ImageGetName = resolve!("il2cpp_image_get_name", ImageGetName);
    let class_name: ClassGetName = resolve!("il2cpp_class_get_name", ClassGetName);
    let class_namespace: ClassGetNamespace = resolve!("il2cpp_class_get_namespace", ClassGetNamespace);
    let class_methods: ClassGetMethods = resolve!("il2cpp_class_get_methods", ClassGetMethods);
    let method_name: MethodGetName = resolve!("il2cpp_method_get_name", MethodGetName);

    let class_count: Option<ImageGetClassCount> =
        export(game, "il2cpp_image_get_class_count").map(|address| std::mem::transmute(address));
    let class_at: Option<ImageGetClass> =
        export(game, "il2cpp_image_get_class").map(|address| std::mem::transmute(address));

    log(base, "core exports resolved");
    log(
        base,
        &format!(
            "class enumeration: count={} get={}",
            class_count.is_some(),
            class_at.is_some()
        ),
    );

    let domain = domain_get();
    if domain.is_null() {
        return Err("il2cpp_domain_get returned null".into());
    }

    thread_attach(domain);
    log(base, "thread attached");

    let mut count: usize = 0;
    let assemblies = domain_assemblies(domain, &mut count);

    log(base, &format!("assemblies: {count}"));

    if assemblies.is_null() || count == 0 {
        return Err("no assemblies returned".into());
    }

    let output = format!("{base}\\names.txt");
    let file = File::create(&output).map_err(|_| "cannot create names.txt")?;
    let mut writer = BufWriter::new(file);

    let mut images = 0usize;
    let mut classes = 0usize;
    let mut methods = 0usize;

    for index in 0..count {
        let assembly = *assemblies.add(index);
        if assembly.is_null() {
            continue;
        }

        let image = assembly_image(assembly);
        if image.is_null() {
            continue;
        }

        images += 1;
        let image_text = text(image_name(image));

        let mut image_classes = 0usize;

        if let (Some(total_fn), Some(at_fn)) = (class_count, class_at) {
            let total = total_fn(image);

            for class_index in 0..total {
                let class = at_fn(image, class_index);
                if class.is_null() {
                    continue;
                }

                image_classes += 1;
                classes += 1;
                methods += write_class(
                    &mut writer,
                    &image_text,
                    class,
                    class_name,
                    class_namespace,
                    class_methods,
                    method_name,
                );
            }
        }

        log(base, &format!("  image {image_text}: {image_classes} class(es)"));
    }

    let _ = writer.flush();
    log(
        base,
        &format!("done: images={images} classes={classes} methods={methods} -> {output}"),
    );

    Ok(())
}

unsafe fn write_class(
    writer: &mut BufWriter<File>,
    image: &str,
    class: *mut c_void,
    class_name: ClassGetName,
    class_namespace: ClassGetNamespace,
    class_methods: ClassGetMethods,
    method_name: MethodGetName,
) -> usize {
    let name = text(class_name(class));
    let namespace = text(class_namespace(class));

    let mut count = 0usize;
    let mut iter: *mut c_void = ptr::null_mut();

    loop {
        let method = class_methods(class, &mut iter);
        if method.is_null() {
            break;
        }

        let _ = writeln!(writer, "{image}\t{namespace}.{name}\t{}", text(method_name(method)));
        count += 1;
    }

    if count == 0 {
        let _ = writeln!(writer, "{image}\t{namespace}.{name}\t");
    }

    count
}

/// Finds and dumps the **decrypted** IL2CPP metadata that the runtime holds in memory.
///
/// The file on disk is protected (plain magic, no readable identifiers), but Unity cannot run without the
/// decrypted structures, so a copy exists in this process. We look for the header magic in private, committed,
/// readable regions, sanity-check the version field that follows it, and write the surrounding allocation out.
unsafe fn scan_metadata(base: &str) {
    let process = GetCurrentProcess();
    let mut address: usize = 0x10000;
    let limit: usize = 0x7FFF_FFFF_FFFF;

    let mut hits = 0usize;
    let mut scanned: u64 = 0;
    let mut infos = MemoryBasicInformation {
        base_address: ptr::null_mut(),
        allocation_base: ptr::null_mut(),
        allocation_protect: 0,
        alignment1: 0,
        region_size: 0,
        state: 0,
        protect: 0,
        mem_type: 0,
        alignment2: 0,
    };

    while address < limit {
        let written = VirtualQuery(address as *mut c_void, &mut infos, std::mem::size_of::<MemoryBasicInformation>());

        if written == 0 {
            break;
        }

        let region_base = infos.base_address as usize;
        let region_size = infos.region_size;

        if region_size == 0 {
            break;
        }

        let readable = (infos.state & MEM_COMMIT) != 0
            && (infos.protect & PAGE_NOACCESS) == 0
            && (infos.protect & PAGE_GUARD) == 0;

        // Metadata lives in a large private heap allocation; restricting to those keeps the scan short.
        // Private heap AND mapped views: a decrypted file view is MEM_MAPPED, which the first pass excluded.
        if readable && region_size >= 1 << 16 {
            let slice = std::slice::from_raw_parts(region_base as *const u8, region_size);
            scanned += region_size as u64;

            // Independent probe: does the plaintext identifier data exist in this region at all? The metadata
            // header may be rebuilt by the runtime, but assembly/class names must be readable somewhere.
            let name_hits = count_ascii(&slice, b"Assembly-CSharp");
            if name_hits > 0 {
                hits += 1;
                log(
                    base,
                    &format!("'Assembly-CSharp' x{name_hits} in private region 0x{region_base:x} ({region_size} B)"),
                );

                if let Some(offset) = find_ascii(&slice, b"Assembly-CSharp") {
                    let start = offset.saturating_sub(2 * 1024 * 1024);
                    let end = (offset + 6 * 1024 * 1024).min(region_size);
                    let window = format!("{base}\\names-window-{:x}.bin", region_base);
                    if let Ok(mut file) = File::create(&window) {
                        let _ = file.write_all(&slice[start..end]);
                        log(base, &format!("  window 0x{start:x}..0x{end:x} -> {window}"));
                    }
                }
            }

            let mut index = 0usize;
            while index + 8 < region_size {
                if slice[index..index + 4] == METADATA_MAGIC {
                    let version = i32::from_le_bytes([
                        slice[index + 4],
                        slice[index + 5],
                        slice[index + 6],
                        slice[index + 7],
                    ]);

                    if (16..=128).contains(&version) {
                        hits += 1;
                        let dump = format!("{base}\\metadata-{:x}.bin", region_base);
                        let length = region_size.min(96 * 1024 * 1024);

                        if let Ok(mut file) = File::create(&dump) {
                            let ok = {
                                let mut writer = BufWriter::new(&mut file);
                                writer.write_all(&slice[..length]).is_ok()
                            };

                            let names = count_ascii(&slice[..length], b"Assembly-CSharp")
                                + count_ascii(&slice[..length], b"mscorlib")
                                + count_ascii(&slice[..length], b"UnityEngine");

                            log(
                                base,
                                &format!(
                                    "metadata hit at 0x{region_base:x} type=0x{:x} (version {version}, {region_size} B region) -> {} (written={ok}, identifier hits={names})",
                                    infos.mem_type,
                                    dump
                                ),
                            );
                        }
                    }
                }

                index += 4;
            }
        }

        let next = region_base.saturating_add(region_size);
        if next <= address {
            break;
        }

        address = next;
    }

    log(base, &format!("scanned {scanned} bytes of private memory, {hits} candidate(s)"));
}

fn count_ascii(haystack: &[u8], needle: &[u8]) -> usize {
    if needle.is_empty() || haystack.len() < needle.len() {
        return 0;
    }

    let mut count = 0usize;
    let mut index = 0usize;

    while index + needle.len() <= haystack.len() {
        if &haystack[index..index + needle.len()] == needle {
            count += 1;
            index += needle.len();
        } else {
            index += 1;
        }
    }

    count
}

fn find_ascii(haystack: &[u8], needle: &[u8]) -> Option<usize> {
    if needle.is_empty() || haystack.len() < needle.len() {
        return None;
    }

    let mut index = 0usize;

    while index + needle.len() <= haystack.len() {
        if &haystack[index..index + needle.len()] == needle {
            return Some(index);
        }

        index += 1;
    }

    None
}
