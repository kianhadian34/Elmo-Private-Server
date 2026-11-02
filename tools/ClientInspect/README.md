# `tools/ClientInspect` — reading the client without a decompiler

`ClientInspect` answers one question: **which type in a Unity client assembly touches a given type, string or
constant?** It exists because the normal answer — run ILSpy — does not work on this client, and we needed to know
why before spending more time on it.

```
dotnet run --project tools/ClientInspect -- --assembly <Assembly-CSharp.dll.bytes> [mode]
```

| Mode | What it prints |
|---|---|
| `--uses <name>` (repeatable) | types whose method bodies call/reference a member whose name contains `<name>` |
| `--string <text>` (repeatable) | types whose bodies load a user string containing `<text>` |
| `--int <n>` (repeatable) | types whose bodies load the constant `<n>` (e.g. a localisation text id) |
| `--sig <name>` (repeatable) | types whose **signatures** mention `<name>`: fields, parameters, returns, base types, properties |
| `--dump-type <name>` | raw first bytes of every method body of one type — the quickest way to see whether code is readable |
| `--xor-probe` | scores all 256 single-byte XOR keys by how many bodies decode into a valid, exactly-sized opcode stream |

## Why it exists: this client's code is not in the file

`Assembly-CSharp.dll` (both the `3.0.5400` and the `2.0.3936` copies) is a valid PE with intact metadata but
**protected method bodies**. Every body starts with a byte in the `0x31`–`0x3A` range, which is not an opcode;
`--xor-probe` finds no single-byte key that decodes the assembly (best score ~32 %, i.e. chance, and neighbouring
keys score the same — the signature of noise, not of a correct key).

Consequences, each verified with this tool:

| Attempt | Result |
|---|---|
| `ilspycmd -p` (whole project) | exit 70 after 24 files — `BadImageFormatException: Read out of bounds` |
| `ilspycmd -il` (IL mode) | exit 70 after 3 KB — same exception from `ILParser.DecodeSwitchTargets` |
| `ilspycmd -il -t <Type>` | still aborts, because IL mode disassembles the whole module |
| `--dump-type DarkZoneGridManager` | 12/12 bodies start with a non-opcode byte |
| `--xor-probe` on `3.0.5400` | best key `0x53` at 31.6 % — indistinguishable from its neighbours |
| `--xor-probe` on `2.0.3936` | best key `0x73` at 29.7 % — same |

So the decompiler version is irrelevant: this is not a tooling weakness, it is the client's build process. No
offline decompiler can read this assembly, and a newer ILSpy would not have changed that.

## What still works: metadata

Metadata is **not** protected — type names, member names, field/method/property signatures and base types are all
plain. `--sig` therefore works even where every body is unreadable, which is enough to find a class by the types it
holds or passes (e.g. a UI class whose fields are `List<SomeTableRow>`).

`--consts <type>` prints a type's **literal fields** as `value  name`. This is how the game's stat enum was read
(P383): `ProtoObject.Property` holds 127 `*FieldNumber` constants whose values are the `f22` attribute ids, so
`--consts "ProtoObject.Property"` yields the complete `Pow = 1 / MaxHp = 2 / … / PowPercent = 29 / …` map. Constant
rows survive in metadata even when every method body is packed, which makes a type full of literals the one thing
this client will always tell you.

The one thing metadata cannot do is say *which* class contains a given instruction, because that requires reading
bodies. Anything below 「which method decides X?」 needs runtime instrumentation.

## The runtime route was tried and disproved

The next step was to dump IL at runtime — Mono returns decrypted bodies from `MethodBase.GetMethodBody()` — via a
small injected assembly (`tools/ClientIL` + `tools/IlProbe` + `tools/IlInjector`, all built and injected
successfully). It failed for a structural reason: **this client is IL2CPP**, not Mono. `GameAssembly.dll`
(95,104,576 B) is loaded and no `mono-*.dll` exists in the process, so there is no managed IL at runtime either.
The `.dll.bytes` assemblies are reflection stubs — that is why their bodies look like noise.

`global-metadata.dat` is protected as well: plain `AF 1B B1 FA` magic, then every identifier search returns zero
(`Awake`, `Update`, `get_`, `System`, `Manager`, `Node`, `Key`, `Talent` — 18 checks, all 0).

So: no static path exists to this client's code. The only remaining surface is the IL2CPP API
(`il2cpp_*` exports of `GameAssembly.dll`) at runtime, which is what `daiyan-patcher-0.2.0` already uses.
