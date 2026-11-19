# Asset bundles — what is inside the client, and what can be asked of it

The client's art lives in `GF2_Exilium_Data/LocalCache/Data/AssetBundles_Windows/`: **60,975 hash-named `.bundle`
files, 92 GB**, all encrypted. This page records how they can be read, what the addressables catalog does and does not
tell you, and the one thing no tool available here can do — which is the reason a doll can be owned, complete in every
table, and still invisible.

Written 2026-11-19 (audit P506) against the Darkwinter install at `F:\Exilium Standalone Global\GF2Exilium\GF2 Game`,
build `3.0.5400`, res `29578`.

## 1. The tool

<https://github.com/0x795E69D8/exilium-tools> → `gf2_ab_decrypt`. C++17, standard library only, GPL-3.0. It:

- decrypts GF2 `.bundle` files;
- splits concatenated bundles into numbered parts;
- optionally renames each output bundle to its **cataloged** name using `catalog.bin` (`--rename`);
- verifies headers and sizes (`--verify`, `--verify-only`).

**It decrypts. It does not re-encrypt, and there is no repack path.** That single sentence decides most questions below:
anything the client loads must be a bundle sealed with GF2's key, so a custom bundle cannot be built here.

Build on this machine (MSVC 2022 BuildTools is installed, `g++` is not):

```bat
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
cl /nologo /std:c++17 /EHsc /I include dump_catalog.cpp src\rename.cpp /Fe:dump_catalog.exe
```

## 2. The catalog — parseable without touching a bundle

`LocalCache/Data/AssetBundles_Windows/catalog_main_29578.bin` (53 MB) is an Addressables binary catalog. Its layout,
from `rename.cpp`: `version` at offset 4 (1–3), key-table pointer at offset 8, the table prefixed by its byte length, each
entry a `(key_object, locations)` pair of pointers, and every string stored as a length-prefixed object that may be
dynamic (a linked list of parts) or Unicode.

Two facts that save a great deal of time:

| Measurement | Value |
|---|---|
| Bundles in the catalog | **60,975** |
| Keys in the catalog | **263,030**, of which **202,055** are not `.bundle` keys |
| Bundle key shape | a hash, e.g. `6d64158c35a695e4f53b5c0999921f67.bundle` |
| Asset key shape | obfuscated prefix + path, e.g. `06-CE-53-6B-…-7F\Koleda0101_Scene.unity` |

**Doll names are not in the keys.** `Asteria`, `Eagletta` and `Cecilia` all return **zero** hits, and `Koleda` returns
exactly one — a scene. So "the catalog has no key for doll X" means nothing at all: the content is there under hashes,
and only decryption can name it.

## 3. Why this matters for a doll that will not render

Eagletta `1081` is the worked example (P506). She is owned, her `GunData` row is complete, her portrait row and prefab
strings exist, her pattern core resolves, her signature weapon is present — and the client still will not draw her, at
any of four date pins, with no exceptions logged. Two explanations survive, and the bundle toolchain can only separate
them, not fix either:

| Explanation | What the tooling says |
|---|---|
| her art **is** shipped, but a client-side rule hides her | decryption would prove it; nothing available can change the rule |
| her art **is not** shipped | decryption would prove it; only an official update can add it, because bundles cannot be re-sealed here |

Proving it needs a **decrypt pass over 92 GB**, and F: has **52 GB free** — so it must be batched: decrypt a chunk,
grep the output for the doll's prefab string (`EaglettaSSR01`), delete the chunk, repeat. That is an hour of I/O to
learn something that does not change the outcome, which is why it was not run.

## 4. Practical notes

- `StreamingAssets` is only 201 MB (`aa/`, `Audio/`, `ClientRes_Windows/`, `gfauthfile`, `build_info`) — it is **not**
  where the art is, and a grep there finds nothing for any doll, including ones that render.
- `LocalCache` is the 92 GB tree; a recursive `grep` across it does not finish in any useful time.
- The **tables** are not bundles: `LocalCache/Data/Table/*.bytes` are plain, parseable with `tools/ntrtables`, and greppable
  — which is why every table-level question in this project was answerable in seconds and every asset-level one is not.
