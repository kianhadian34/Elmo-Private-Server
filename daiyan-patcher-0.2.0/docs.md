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

**Two hooks, URL routing only.** Certificate validation is not touched.

Earlier versions also hooked `CertificateHandler.ValidateCertificateNative`
(`GameAssembly + 0x12AC990`) and `crypt32.dll!CertVerifyCertificateChainPolicy` so that *any* certificate
was accepted. Both were removed — see the audit document, Phase 74. The client now validates TLS the way
the engine normally does: a chain built against the Windows certificate stores, with the requested
hostname checked.

Because NTRSimulator serves HTTPS on `:443` and this patch points the SDK host at `127.0.0.1`, the server
certificate must satisfy normal validation before the client will connect:

- it must carry `SAN IP:127.0.0.1` (a DNS-only certificate fails with `CERT_E_CN_NO_MATCH`, `0x800B010F`);
- it must be trusted by the Windows account running the client.

If either is missing the client refuses the connection — that is intended, and it replaces the old
behaviour where a broken certificate was masked.

The offsets above are for the CN build `4.0.5136`. The Global build `2.0.3936.0.14631` uses different
offsets; both profiles live in `daiyan/src/rvas.rs` and are selected by the loaded image's `SizeOfImage`.
An unrecognised build or a signature mismatch installs **nothing** (fail-closed, audit Phase 46/50).

RVAs come from the current **IDA** `GameAssembly.dll` IDB. Re-dump after game updates and refresh offsets.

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
