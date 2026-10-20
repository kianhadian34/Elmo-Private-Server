# daiyan-patcher — technical notes

Runtime injector + `GameAssembly.dll` hooks for **GF2 Exilium**, modeled after [sonetto-patch](https://github.com/yoncodes/sonetto-patch).

Redirects Mica SDK HTTP traffic from `*.sunborngame.com` (and `exiliumgf.com`) to `https://127.0.0.1`, so the client talks to NTRSimulator's SDK server on port 443 without a mitm proxy.

## Requirements

- [Rust](https://rustlang.org/tools/install/) (stable)
- GF2 Exilium (tested against client **4.0.5136**)
- NTRSimulator running with Kestrel bound to `https://0.0.0.0:443`

## Build

```bash
cargo build --release
```

Outputs:

- `target/release/daiyan.dll` — injected hook library
- `target/release/launcher.exe` — suspends `GF2_Exilium.exe`, injects, resumes

## What gets hooked

| Native offset (4.0.5136) | Target | Effect |
|--------------------------|--------|--------|
| `GameAssembly + 0x12B9150` | `WebRequestUtils.MakeInitialUrl` | Rewrite URL before request |
| `GameAssembly + 0x12B1100` | `UnityWebRequest.SetRequestHeader` | Force `Host: 127.0.0.1` when set |
| `GameAssembly + 0x12AC990` | `CertificateHandler.ValidateCertificateNative` | Accept Kestrel dev cert |
| `crypt32.dll!CertVerifyCertificateChainPolicy` | Windows TLS stack | Accept untrusted local HTTPS cert |

Sonetto redirects to **HTTP** (`http://127.0.0.1:21000`). NTRSimulator uses **HTTPS on :443**, so daiyan bypasses certificate validation for the ASP.NET dev cert on `127.0.0.1`.

RVAs are in `daiyan/src/rvas.rs`, from the current **IDA** `GameAssembly.dll` IDB. Re-dump after game updates and refresh offsets.

## Notes

- Hooks only **`GF2_Exilium.exe`**. `PCLauncher.exe` is unaffected.
- Game TCP (gate → `127.0.0.1:7001`) comes from NTRSimulator's `/zone/gatelist`; no socket hook needed.
- Replaces `proxy.py` / mitmproxy for SDK HTTP when injection is preferred.

## Project layout

```
daiyan-patcher/
├── daiyan/          # cdylib injected into the game process
├── launcher/        # CreateProcess + LoadLibrary injector
└── Cargo.toml       # workspace
```
