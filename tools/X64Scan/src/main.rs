//! Scans a PE image's executable sections for code that mentions a constant.
//!
//! Purpose: the client is IL2CPP with renamed exports and encrypted metadata, so nothing names its code. But the
//! UI text ids are immediates in `GameAssembly.dll`, and a constant like the "Must unlock all previous nodes"
//! hint id pinpoints the exact instruction that selects that string — which is enough to find the deciding
//! function without any metadata.
//!
//! Usage:
//! ```text
//! x64scan <GameAssembly.dll> <constant> [context]
//! ```
//! Prints each hit as `RVA  instruction`, with a few instructions of context on both sides so the comparison that
//! leads to the hint is readable.

use iced_x86::{Decoder, DecoderOptions, Formatter, Instruction, IntelFormatter};

fn main() {
    let arguments: Vec<String> = std::env::args().collect();

    if arguments.len() < 3 {
        eprintln!("usage: x64scan <pe-file> <constant> [context=6]");
        std::process::exit(2);
    }

    let path = &arguments[1];
    let target: i64 = match arguments[2].parse() {
        Ok(value) => value,
        Err(_) => {
            eprintln!("constant must be an integer");
            std::process::exit(2);
        }
    };
    let context: usize = arguments.get(3).and_then(|value| value.parse().ok()).unwrap_or(6);

    let image = std::fs::read(path).unwrap_or_else(|error| {
        eprintln!("cannot read {path}: {error}");
        std::process::exit(2);
    });

    let sections = match parse_sections(&image) {
        Some(sections) => sections,
        None => {
            eprintln!("not a PE image: {path}");
            std::process::exit(2);
        }
    };

    // `--xref <va>` mode: report code that references an address (RIP-relative lea/mov), which is how a data
    // table gets used without the constant ever appearing as an immediate.
    let xref = arguments.iter().position(|value| value == "--xref");
    let xref_targets: Vec<u64> = if let Some(index) = xref {
        arguments[index + 1..]
            .iter()
            .filter_map(|value| u64::from_str_radix(value.trim_start_matches("0x"), 16).ok())
            .collect()
    } else {
        Vec::new()
    };

    let mut formatter = IntelFormatter::new();
    formatter.options_mut().set_first_operand_char_index(0);

    let mut hits = 0usize;

    for section in sections.iter().filter(|section| section.executable) {
        let start = section.raw_offset;
        let end = (section.raw_offset + section.raw_size).min(image.len());

        if start >= end {
            continue;
        }

        let bytes = &image[start..end];
        let mut decoder = Decoder::with_ip(64, bytes, section.virtual_address as u64, DecoderOptions::NONE);

        // Ring buffer of the last few instructions, so each hit can print what led to it.
        let mut history: Vec<(u64, String)> = Vec::with_capacity(context);

        while decoder.can_decode() {
            let instruction = decoder.decode();

            if !xref_targets.is_empty() {
                // Resolve RIP-relative memory operands to an absolute (image-relative) address.
                for index in 0..instruction.op_count() {
                    if instruction.op_kind(index) != iced_x86::OpKind::Memory {
                        continue;
                    }

                    if !instruction.is_ip_rel_memory_operand() {
                        continue;
                    }

                    let address = instruction.ip_rel_memory_address();
                    let base = address & !0x3FFu64;

                    if xref_targets.iter().any(|wanted| (address as i64 - *wanted as i64).abs() < 0x800) {
                        hits += 1;
                        println!();
                        println!("== xref {hits} in {} at RVA 0x{:X}", section.name, instruction.ip());

                        for (ip, text) in history.iter() {
                            println!("   0x{ip:08X}  {text}");
                        }

                        println!(
                            " > 0x{:08X}  {}   ; -> 0x{:X}",
                            instruction.ip(),
                            format(&mut formatter, &instruction),
                            address
                        );
                    }
                }
            }

            if !xref_targets.is_empty() {
                history.push((instruction.ip(), format(&mut formatter, &instruction)));
                if history.len() > context {
                    history.remove(0);
                }
                continue;
            }

            if mentions(&instruction, target) {
                hits += 1;

                println!();
                println!("== hit {hits} in {} at RVA 0x{:X}", section.name, instruction.ip());

                for (ip, text) in history.iter() {
                    println!("   0x{ip:08X}  {text}");
                }

                println!(" > 0x{:08X}  {}", instruction.ip(), format(&mut formatter, &instruction));

                // A little look-ahead for the branch that follows (consumes these instructions).
                for _ in 0..4 {
                    if !decoder.can_decode() {
                        break;
                    }

                    let next = decoder.decode();
                    println!("   0x{:08X}  {}", next.ip(), format(&mut formatter, &next));
                }

                history.clear();
                continue;
            }

            history.push((instruction.ip(), format(&mut formatter, &instruction)));
            if history.len() > context {
                history.remove(0);
            }
        }
    }

    println!();
    println!("{hits} hit(s) for constant {target}");
}

fn format(formatter: &mut IntelFormatter, instruction: &Instruction) -> String {
    let mut text = String::new();
    formatter.format(instruction, &mut text);
    text
}

/// True when the instruction carries the constant as an immediate (push/mov/cmp and friends).
fn mentions(instruction: &Instruction, target: i64) -> bool {
    let immediate32 = instruction.immediate32() as i64;
    let immediate8 = instruction.immediate8() as i64;
    let immediate8to32 = instruction.immediate8to32() as i64;
    let immediate64 = instruction.immediate64() as i64;

    immediate32 == target || immediate8 == target || immediate8to32 == target || immediate64 == target
}

struct Section {
    name: String,
    virtual_address: u32,
    raw_offset: usize,
    raw_size: usize,
    executable: bool,
}

/// Minimal PE reader: DOS header → PE header → optional header → section table.
fn parse_sections(image: &[u8]) -> Option<Vec<Section>> {
    if image.len() < 0x40 || &image[0..2] != b"MZ" {
        return None;
    }

    let pe_offset = u32::from_le_bytes(image[0x3C..0x40].try_into().ok()?) as usize;

    if pe_offset + 0x18 > image.len() || &image[pe_offset..pe_offset + 4] != b"PE\0\0" {
        return None;
    }

    let coff = pe_offset + 4;
    let section_count = u16::from_le_bytes(image[coff + 2..coff + 4].try_into().ok()?) as usize;
    let optional_size = u16::from_le_bytes(image[coff + 16..coff + 18].try_into().ok()?) as usize;
    let optional = coff + 20;

    if optional + 2 > image.len() {
        return None;
    }

    let magic = u16::from_le_bytes(image[optional..optional + 2].try_into().ok()?);
    let characteristics_offset = if magic == 0x20B { 0x06 } else { 0x06 };

    let table = optional + optional_size;
    let mut sections = Vec::with_capacity(section_count);

    for index in 0..section_count {
        let entry = table + (index * 40);

        if entry + 40 > image.len() {
            return None;
        }

        let name_bytes = &image[entry..entry + 8];
        let name = String::from_utf8_lossy(name_bytes.split(|byte| *byte == 0).next().unwrap_or(&[])).to_string();

        let virtual_size = u32::from_le_bytes(image[entry + 8..entry + 12].try_into().ok()?);
        let virtual_address = u32::from_le_bytes(image[entry + 12..entry + 16].try_into().ok()?);
        let raw_size = u32::from_le_bytes(image[entry + 16..entry + 20].try_into().ok()?);
        let raw_offset = u32::from_le_bytes(image[entry + 20..entry + 24].try_into().ok()?);
        let characteristics = u32::from_le_bytes(image[entry + 36..entry + 40].try_into().ok()?);

        let executable = (characteristics & 0x2000_0000) != 0;
        let size = if raw_size == 0 { virtual_size } else { raw_size };

        sections.push(Section {
            name,
            virtual_address,
            raw_offset: raw_offset as usize,
            raw_size: size as usize,
            executable,
        });
    }

    let _ = characteristics_offset;
    Some(sections)
}
