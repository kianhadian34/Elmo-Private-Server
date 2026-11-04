# Audit archive — index

The single-file audit (`docs/global-compatibility-audit.md`, 20,708 lines) is now split by phase era.
The split is **byte-faithful**: 15,855 non-blank lines, 0 missing, 0 extra, original order preserved —
only chapter headings were normalised to `## Phase N — title`.

Phase numbering **has gaps** (74 numbers were never used: 1, 53–68, 75, 95, 103, …). Those phases were
never written; nothing was lost in the split. Four chapter numbers appear twice (19, 108, 110, 165) —
both copies are kept, because both were written.

| File | Phases | Chapters |
|---|---|---:|
| [`01-phases-002-049.md`](01-phases-002-049.md) | 2–49 | 50 |
| [`02-phases-050-099.md`](02-phases-050-099.md) | 50–99 | 35 |
| [`03-phases-100-149.md`](03-phases-100-149.md) | 100–149 | 42 |
| [`04-phases-150-199.md`](04-phases-150-199.md) | 150–176 | 23 |
| [`05-phases-200-240.md`](05-phases-200-240.md) | 205–240 | 24 |
| [`06-phases-241-332.md`](06-phases-241-332.md) | 241–442 | 193 |

Total: **367 chapter headings** across the six era files — 50 + 35 + 42 + 23 + 24 + 193, counted with `grep -cE '^#{1,2} Phase '`. Recounted 2026-11-04 at Phase 442.
`grep -cE '^#{1,2} Phase '` and recounted 2026-11-01 at Phase 373. The counts include the duplicate-numbered chapters (19,
108, 110, 165), because both copies were written, which is why they exceed the number of distinct phase numbers. The `06`
file mixes `#` and `##` chapter headings (everything from Phase 358 on is `#`), so a `^## (Phase|Phases)` count reads
110 there and understates the total. It is named `241-332` because it kept growing past its original 300 ceiling.

## 01-phases-002-049.md

| Phase | Title | Line |
|---:|---|---:|
| 2 | Feasibility Investigation: the missing protocol artifacts | 7 |
| 3 | Installed Global Client Inspection (static, read-only) | 225 |
| 4 | Static Schema & Table Analysis (`intl` 2.0.3936) | 381 |
| 5 | Schema Acquisition Feasibility & Go/No-Go | 583 |
| 6 | Compiled-IL Schema Reconstruction Attempt (PoC + control) | 767 |
| 7 | Feasibility Assessment: Schema Recoverability Re-tested | 970 |
| 8 | Reproducible Offline Schema Harvester (built, validated, run) | 1237 |
| 9 | Opcode/Schema Gap Report + Envelope Inspection | 1489 |
| 10 | Offline Envelope Validation Against Repo CN Data | 1707 |
| 11 | Global `*Reflection` Marker Investigation | 1896 |
| 12 | Native IL2CPP Feasibility Investigation | 2045 |
| 13 | Metadata Provenance & Recovery-Path Assessment | 2219 |
| 14 | Opcode-to-Type Attribution Feasibility | 2429 |
| 15 | Independent Development Audit (work not blocked by the missing Global schemas) | 2576 |
| 16 | Attributing Obfuscated Message Types to Login Opcodes | 2713 |
| 17 | REA Evaluation for Native IL2CPP Login-Schema Attribution | 2824 |
| 18 | Verifiable Login Type-Mapping Path | 2961 |
| 19 | Exhaustive Login-Schema Search Across All Client Resources | 3115 |
| 19 | Correction Notice (superseded, retained for the record) | 3409 |
| 20 | Reconciling Phase 18/19 and the Real Cause of the Discrepancy | 3428 |
| 21 | Authorized Source Acquisition and Login-Schema Go/No-Go Probe | 3745 |
| 22 | Authorized Protocol-Schema Request (Sourcing Record) | 3940 |
| 23 | Independent Evidence Path: The IL Route and Its Definite Failure | 4141 |
| 24 | IL Validation and the Recovery of the Global Opcode Enum | 4315 |
| 25 | Auditing the Repository's Login Implementation Against Global Opcode Evidence | 4550 |
| 26 | CN Client (4.0.5136) Protocol Schema Recovery Attempt | 4771 |
| 27 | Provenance of the Missing Protocol Package | 4957 |
| 28 | Pinned CN Protobuf Definitions RECOVERED | 5153 |
| 29 | Global Login Schema Compatibility Assessment | 5424 |
| 30 | Minimal Global Login Schema Request (Ready to Send) | 5616 |
| 31 | Field-Type Fingerprinting: A Meaningful Test That Narrowed the Problem | 5771 |
| 32 | Extract-or Validation Against Google.Protobuf: The Phase 31 Negative Is RETRACTED | 5927 |
| 33 | Type-Multiset Retest: The Extractor Is Sound, the Login Classes Are Absent | 6125 |
| 34 | REA Capability Assessment + One Native Test (Lead Found, Then Falsified) | 6314 |
| 35 | REA Setup Assessment: The Documented Boundary Excludes Our Target | 6471 |
| 36 | IL2CPP Metadata↔Native Bridge: Named Anchors Found, Discriminator Missing | 6641 |
| 37 | daiyan-patcher: Source Audit for Global Compatibility | 6903 |
| 38 | Global SDK Hostnames: The Allowlist Does Not Match | 7142 |
| 39 | daiyan-patcher Hook Trace and Cross-Build Function Equivalence | 7297 |
| 40 | IL2CPP `MethodInfo` Layout Validation | 7453 |
| 41 | Resolving the TLS Method Identity | 7693 |
| 42 | Global Patcher Port Plan | 7919 |
| 43 | Global Routing Policy Implementation (`util.rs` only) | 8123 |
| 44 | Restoring Exact CN Routing Compatibility | 8178 |
| 45 | Wiring the Routing Policy into the Network Hooks | 8228 |
| 46 | Fail-Closed Build and Hook Validation | 8285 |
| 47 | Independent Audit of the Phase 46 Gate (No Runtime) | 8385 |
| 48 | Minimal Safety Fixes and Pure Tests | 8470 |
| 49 | Interceptor Rollback and Validation Gate Audit (No Runtime) | 8589 |

## 02-phases-050-099.md

| Phase | Title | Line |
|---:|---|---:|
| 50 | Sealing Validated Profiles | 7 |
| 51 | Unifying Build Policy and Auditing the Memory-Protection Patch | 89 |
| 52 | Removing the Process Patch and Unifying Build Policy | 196 |
| 69 | TLS Bypass Scope Audit (Read-Only) | 309 |
| 70 | Static Trace of Global Certificate Validation | 486 |
| 71 | Isolated Harness Validation of the Local Certificate Trust Path | 647 |
| 72 | Temporary Trusted-Certificate Verification | 847 |
| 73 | Static Trace of Unity's Certificate-Validation Call Path | 1022 |
| 74 | Removal of the Broad TLS Bypass | 1216 |
| 76 | Documentation Cleanup | 1378 |
| 77 | Final Readiness Review | 1469 |
| 78 | Audit and Resolution of Server Build Prerequisites | 1640 |
| 79 | .NET 8 SDK Setup and Server Build Verification | 1829 |
| 80 | PostgreSQL Setup Assessment | 2043 |
| 81 | PostgreSQL 16 Installation and Server Startup Verification | 2237 |
| 82 | Preparation of a Trusted Local HTTPS Certificate | 2434 |
| 83 | Install Local Certificate and Verify Kestrel HTTPS | 2646 |
| 84 | Isolating the Windows Certificate Revocation Failure | 2866 |
| 85 | Reproducible File-Based Kestrel HTTPS Startup | 3022 |
| 86 | Pre-Injection Safety Review | 3205 |
| 87 | Synthetic ilhook Validation and Documentation Consistency | 3337 |
| 88 | Final Repository and Readiness Review | 3484 |
| 89 | Correction of the README Build-Status Claims | 3663 |
| 90 | Runtime Test Preflight | 3724 |
| 91 | Network Isolation Plan and Launcher Target Safety | 3953 |
| 92 | Launcher Target Guard and Egress Isolation | 4232 |
| 93 | Global Client Configuration Compatibility | 4376 |
| 94 | Verify Local Configuration Endpoints | 4520 |
| 96 | First Controlled Runtime Attempt | 4976 |
| 97 | Fix the Observed Config Route and Account for V2Ray | 5121 |
| 98 | Validate Client Progress After the Config Route Fix | 5271 |
| 99 | Diagnose the Config Response Rejection | 5414 |

## 03-phases-100-149.md

| Phase | Title | Line |
|---:|---|---:|
| 100 | Capture the Client's Config Request | 7 |
| 101 | Reconstruct SDK Initialization from Existing Player Logs | 151 |
| 102 | Capture the SDK Initialization Error (Control Run) | 300 |
| 104 | Controlled Patched-Client Test Without V2Ray | 431 |
| 105 | Final Config Contract Review | 593 |
| 106 | Controlled Config-Shape Experiment | 753 |
| 107 | Full Patcher Console Capture | 905 |
| 108 | Root Envelope Experiment (`msg` → `message`) | 1025 |
| 108 | Correction: invalid screenshot artifact | 1120 |
| 110 | Why the Global client rejects `/configs/10001` (root cause and fix) | 1154 |
| 110 | Correction: `D-5710` is dialog artwork, not an error code | 1217 |
| 111 | Post-init investigation: what the SDK actually reads | 1261 |
| 112 | Door closures (what cannot be read, and why) | 1344 |
| 113 | Network excluded by measurement; memory dump analysed | 1408 |
| 115 | Hot-update packs: the real blocker behind "Download Resources" | 1469 |
| 116 | TUN mode captures 127.0.0.1 and answers it with an empty body | 1533 |
| 117 | Correction: the CDN redirect caused the stall; record of the regression | 1571 |
| 118 | Steam handoff injection, resource packs, passport login, and the first working protocol exchange | 1682 |
| 119 | Incident: an empty asset-bundle manifest destroyed the client's local bundles | 1837 |
| 127 | Standalone Global (Mica) client: RVA identification, the resource-bucket root cause, and the first logged-in s | 1908 |
| 128 | Persistence and the first working gacha draw | 2082 |
| 129 | Gacha rates: three wrong models, and the retail disclosure as the spec | 2181 |
| 130 | Refitting room data path (Global `2.7.4330`) | 2282 |
| 131 | The banner list was closed by the server clock, not by the banner payload | 2403 |
| 132 | Character-banner distribution: retail base rates, a real 10th-access floor, per-banner pity | 2493 |
| 133 | The guarantee worked; the pool was eight names wide | 2631 |
| 134 | Duplicates keep the doll card and attach the conversion | 2692 |
| 135 | The client was told it owned nothing, so every drop read as NEW | 2740 |
| 136 | The archive id was a formula that pointed at nothing | 2812 |
| 137 | The reveal and the grid are two different views over two different fields | 2890 |
| 138 | Archive-as-drop disproved with a correct id; the duplicate payload is now final | 2959 |
| 139 | Retail capture: the actual duplicate contract, decoded | 2999 |
| 140 | Elite pool is curated per banner, not "every rarity-5 doll" | 3097 |
| 141 | the pity countdown was a canned snapshot, not a counter | 3154 |
| 142 | the lost-50/50 guarantee was never tracked | 3208 |
| 143 | fortification spent the archives but never said so | 3268 |
| 144 | weapon drops were counted as items, not granted as weapons | 3331 |
| 145 | the Procurement rail belongs to the client, and cannot be added to server-side | 3403 |
| 146 | the server clock selects the banner rotation | 3475 |
| 147 | a banner's duration is one int64 in the client's region table | 3569 |
| 148 | Phaetusa's rules applied to the October rotation | 3724 |
| 149 | weapon banners ("Military Upgrade"), the Squirrel Nova event | 3832 |

## 04-phases-150-199.md

| Phase | Title | Line |
|---:|---|---:|
| 150 | every banner at once (the rail, widened) | 7 |
| 151 | the drops now come from the client's own gacha table | 56 |
| 152 | character banners had no rate-up: `f30` is a string | 116 |
| 153 | one card per character: closing the re-runs | 174 |
| 154 | every account owns every costume | 233 |
| 155 | costume accessories (Headwear / Top / Legwear) | 288 |
| 156 | the outfit choice survives a relaunch | 332 |
| 157 | accessories after a relaunch: narrowed to the client, not fixed | 386 |
| 158 | cosmetics, dug to the bottom: this client never applies accessory state | 455 |
| 159 | why the client could not log in: TLS cert, then CN version defaults | 543 |
| 160 | decision: accessory persistence accepted as a limitation | 613 |
| 161 | launch scripts clear the proxy environment | 666 |
| 162 | Target Practice: the first battle, and how far it gets | 708 |
| 163 | Hunting the empty battle team: two hypotheses tested, both wrong | 793 |
| 164 | Instrumenting the client: what the build actually is, and the end-of-battle gap | 885 |
| 165 | 174 — The battle team: a real capture, the wrong schema, and a working side | 983 |
| 165 | What the client build actually is | 990 |
| 166 | A real capture settles the protocol | 1008 |
| 167 | 172 — What was tried and what it cost | 1031 |
| 173 | Two structural discoveries | 1041 |
| 174 | Hand-built `SC_StageInto` | 1051 |
| 175 | Where the search stands | 1072 |
| 176 | P198 — a version-matched 2.7 capture, and the camp structure it revealed | 1091 |

## 05-phases-200-240.md

| Phase | Title | Line |
|---:|---|---:|
| 205 | root cause: large replies must be length-masked (battle now works) | 7 |
| 206 | P211 — every doll deploys; skills are generated, stats are still borrowed | 58 |
| 212 | P213 — per-doll stats from the client's own tables | 107 |
| 214 | is the level curve in the client tables? (research note, no code change) | 149 |
| 215 | P216 — level-up implemented, and the level curve found in the client | 189 |
| 217 | P219 — weapon level-up, the weapon attack curve, and the weapon shown in battle | 227 |
| 220 | P223 — neural expansion, starter materials, and the expansion animation | 273 |
| 224 | Neural Helix and Remolding Pattern: both are placeholder data, not a level bug | 300 |
| 225 | Neural Helix: the unlock switch is `IsAllTalentUnlock`, and Claim is `GetGunPublicSkillItem` | 342 |
| 226 | weapon ownership: `Gun.WeaponId` is the weapon ROW id, not the stc id | 368 |
| 227 | decoding a retail capture properly, and what retail's Gun record actually contains | 394 |
| 228 | Neural Helix: Activate Node implemented, conductors found, level gate still open | 439 |
| 229 | the starter account is a snapshot file, not a procedure | 464 |
| 230 | Elite doll rate raised to 20 % on every banner (deliberate deviation from retail) | 495 |
| 231 | the dormitory is entirely client-side, and the pose gate is not server data | 530 |
| 232 | the level gates are client-side and the doll record is provably not the input | 585 |
| 233 | IL2CPP reversing attempt: the metadata is protected, and what that costs us | 634 |
| 234 | counters exonerated, and the requirement is not in any table | 689 |
| 235 | the helix gates are per-doll condition counters, and we only ever emitted the dorm ones | 724 |
| 236 | every retail login input replayed on the wire, and the gates still do not move | 755 |
| 237 | a trustworthy live capture, and the two handler assumptions it broke | 831 |
| 238 | the unlock map: `SC_CountSection` achievement rewards, not counters | 938 |
| 239 | Pattern Remolder: data IS on the wire; my decoder could not read it | 994 |
| 240 | Neural Helix: activation, phantom rewards, and the persistence dead end | 1048 |

## 06-phases-241-332.md

| Phase | Title | Line |
|---:|---|---:|
| **241** | 3.0.5400 client: the patcher was the whole failure, and the update gate is beaten | **6** |
| **242** | 3.0.5400 content gates: the clock decides dolls, the tables only decided two smaller things | **148** |
| **243** | Future dolls: models ship, visibility is clock-gated, and the gate stops at Cecilia | **215** |
| **244** | A granted doll with no weapon collapses the deploy list (`Deploy 0/0`) | **283** |
| **245** | Why Koleda empties the deploy list: a client-side `ArgumentOutOfRangeException`, not a data gap | **330** |
| **246** | All banners live at once, deduplicated to one card per featured item | **414** |
| **415** | **REGRESSION FIX: the key-state import crashed the key list, so NO keys rendered.** ImportFromGuns asked EF per key with FirstOrDefault, and a query does not see Add()ed-but-unsaved entities -- two dolls holding the same key produced two rows and SaveChanges hit 23505 duplicate key on IX_PublicTalentKeys_AccountUid_KeyId. Because it ran at the top of CS_PublicTalentSkillItems, the throw suppressed the whole reply: no Common Key, no Affinity Key. Fixed: the import tracks a Dictionary<uint, PublicTalentKeyEntity> seeded from the DB and updated as it adds, merging richest-value; the import AND Build's state load are wrapped in try/catch so nothing in the migration path can stop the list being served. DATA COST, stated plainly: the original word 9939041525258 (attr 30/29/9) was destroyed by P413's stray-trim; only 7690 (Groza) and 11038217608714 (Welrod) survive, both key 901017, and the import keeps the larger -- the key must be re-evolved once. | **10469** |
| **416** | **`f23` is now retail-shaped -- and the bytes match exactly.** Decoded from four retail units / three dolls / three levels: f23 = {101: f22[2] MaxHp, 102: f22[6] Ap, 103: f22[8] WillValue, 105: 3 Potential} -- the mirror is exact and unconditional, and 105 reads 3 on all four. BuildStatMap now returns (Map, Values) so the caller reuses the numbers it already computed; BuildInheritMap emits f23; SendStageIntoRaw sends it instead of an empty LenDelim(23, []). Encoding doll 1035 reproduces the capture BYTE FOR BYTE (0a05086510cb23...), the strongest check available without a live capture. First combat/deployment work since P409; the old open item 4 is closed. | **10526** |
| **417** | **f51 (helix mask) added -- plus a correction: the affinity STATS were never missing.** The operator asked why the affinity key counts as open when Groza's stats rise correctly with it; both are true of different things. Affinity numbers come from LovePropertyGroupData -> f22 (P394, working and confirmed in game); f52/f59/f60 are key-ring bookkeeping. Retail's nested gun record decodes as f51 ff7f = mask 16383, f52 cb9b38 = 921035 (Peak key id = 920000 + gunId), f59 bbcd37 = 927419, f60 = a key uid -- NONE of them carry stats. f51 was absent from BuildRecordTail entirely; it is now sent from DollTalentMask.Build as a packed varint, matching retail's three shapes (9a0302ff7f for a complete 14-node tree, ff3f for 13 nodes, and the field OMITTED when nothing is activated). | **10587** |
| **418** | **Work started on the +/-1: the level curve is NOT the whole growth.** Binary search first: global-metadata identifiers are obfuscated so no readable names; GameAssembly.dll carries no 6.95 literal, and the seven float 8.6875 hits sit in 1/16-step curve tables (8.625/8.6875/8.75) -- coincidence on that grid. Then the model was re-tested against LOW-level retail data: the L2 level-up preview (97->102 = x1.05 = curve(2)/curve(1)) and a retail L8 capture (244x1.35=330 HP, 68x1.35=92 armour) BOTH show growth = curve(level) alone. But at L60 the real factor is 8.7010 (ATK) / 8.1189 (HP), i.e. 6.95 x 1.2519 / x 1.1682. So a SECOND level-dependent multiplier G exists, G=1 up to at least L8 and ~1.168/1.25 at L60. All 1,887 LevelPropertyData groups checked for a ladder with L60/L1 in 8.0-8.9: ZERO candidates, so G is not one of those. The +/-1 is the tail of this missing term, not rounding. Next: one intermediate-level doll panel (at L30, pow 62 reads 189 if G=1 and 221 if G=1.168). | **10643** |
| **419** | **Harpsy at level 30 proves ATK is over-reported for every non-60 doll.** The intermediate-level panel asked for in P418 arrived; Harpsy is doll 1032 (crit 30.00% and stability 8 match her row, and her panel HP/DEF 706/220 = 3.2091 equals the row's 199/62 = 3.2097 to three decimals; the 145% crit damage is equipment over the row's 120%). At level 30 her Basic Doll reads 294/706/220 against our model's 318/710/222: **ATK +24 (+8.2%)**, HP +4, DEF +2. The implied factor at L30 is ONE number for all three stats (~1.1614/1.1632/1.1634), while at L60 ATK is 1.249-1.254 and HP/DEF 1.1682 -- so HP/DEF are near-constant and anchor-and-scale works (0.6-0.9% at L30), but ATK's factor RISES with level and a level-60 anchor cannot capture it. That is a far bigger defect than the +/-1 and it hits every doll that is not 60. Next: one level-1 doll panel for G_atk(1). No code change -- a two-point extrapolation would be inventing a curve, which is what P386 did. | **10714** |
| **420** | **Faye at level 1: our model inflates every low-level doll's stats.** Faye is doll 1043 -- PropertyData 11043 reads 84/198/65 with f9 = 300 (crit 30%), f8 = 8, and her Lv.1/20 panel shows Basic Doll 84/198/65 with crit 30.00% and stability 8, exact on all five (her 145% crit damage is equipment over the row's 120%). At level 1 the curve is 1.0, so Basic Doll = pow x G(1) with nothing else in the way: **G(1) = 1.0000 for all three stats.** Our model, which anchors at level 60 and scales by the curve ratio, therefore applies G(60) at every level and reads 106/232/76 for her: **+26% ATK, +17% HP/DEF**. The error is largest at level 1 and vanishes at 60 -- every non-max-level doll is over-reported. Measured G across three levels: L1 1.000 (all), L30 1.1614/1.1632/1.1634 (Harpsy), L60 ~1.251 ATK / 1.1682 HP-DEF (five dolls); HP/DEF saturate by L30 while ATK is still climbing at 60. No code change -- fitting G from three points is P386 again. Next: the same doll at level 10 and 20. | **10777** |
| **421** | **Faye at level 10: the curve is exact there, so G engages between 10 and 30.** Faye L10 panel is Basic Doll 122/288/95; her L1 row 84/198/65 with curve(10) = 1.45 gives 121.80 -> 122, 287.10 -> 288, 94.25 -> 95, **all ceil-exact** -- G(10) = 1. With P420's G(1) = 1, the server's level curve is CORRECT at low level and the multiplier does not exist there. The Training Complete card (1 -> 10; 84 -> 122, 198 -> 288, 65 -> 95) agrees with the panel integers. Negative check: at curve(30) = 3.05 no integer pow lands in (96.07, 96.39], so 294 cannot come from 3.05 x pow -- the level-30 multiplier is real, not a misidentification. So G = 1 through L10, ~1.162 by L30, 1.1682 HP-DEF / ~1.251 ATK by L60; the transition is in 11-30. **Hypothesis: the ascension cap grants it** -- Faye is Lv.10/20 (below cap), Harpsy was 30/30 and every doll at 60 was 60/60 (at cap). Next: Faye at level 20, her cap. No code change. | **10835** |
| **422** | **Faye at level 20: G is 1 through level 20, and the ascension-cap theory is dead.** Faye at Lv.20/20 -- her cap -- reads Basic Doll 181/426/140, and curve(20) = 2.15 gives 180.60 -> 181, 425.70 -> 426, 139.75 -> 140, **all ceil-exact**. Three levels now (1, 10, 20) are exactly the table curve with no multiplier, and the last was measured AT CAP, refuting P421's ascension-cap idea. The Training Complete card (10 -> 20; 122 -> 181, 288 -> 426, 95 -> 140) agrees with the panel. The ladder PropertyData[100000+L] carries the curve in f2/f3/f5 (all equal) and runs **1 -> 60 only** -- there is no 100061 -- holding 3050 at L30 where Harpsy's panel needs **3545**; it steps 3490 -> 3600 at levels 34/35, so no index offset explains it either. Above level 20 the effective curve is the ladder x a factor of ~1.162 at L30 and ~1.168 (HP/DEF) at L60, with ATK reaching ~1.251 by 60. Our model would send 227/498/164 for Faye at L20 (+25% on all three). No code change -- the operator has identified a missing piece; get it before fitting anything. | **10893** |
| **423** | **Neural Expansion grants flat stats -- the missing term, and the end of the fitted constants.** The operator named the missing system: expanding a doll raises its level cap AND grants a flat stat block. Source: `GunData.f35 (class group) -> GunClassData[group][class].PropertyId -> PropertyData[f2 Pow, f3 MaxHp, f5 Armor]`, summed over every class bought and added AFTER the level multiplier. Instrument: Faye's class-2 preview (181->208, 426->469, 140->154 = +27/+43/+14) is the CLIENT's retail formula -- our handler grants no stats -- and PropertyData[10003301] = (27,43,14) is the only class-2 row of 68 groups matching it. Verified exact on **19 figures across 7 dolls**: Faye at L1 (84/198/65), L10 (122/288/95), L20 (181/426/140) and her expansion preview (208/469/154); Harpsy **1049** at L30 class 2 (294/706/220 = 87x3.05+28 / 216x3.05+47 / 67x3.05+15); Groza at L60 class 5 (539/1981/553 = 62x6.95+108 / 244x6.95+285 / 68x6.95+80); plus Nemesis 703, Phaetusa 802, Soppo 844, Welrod 671. **The three fitted growth constants and the f7 "attack growth tier" are DELETED** -- the tier was a proxy for the grant sum, which is also why ATK seemed to grow at a different rate per doll, and the +/-1 of P407-P418 was this term rounded. Build 0 errors, server up on 7001 with 0 errors. | **10952** |
| **424** | **The expansion grant verified in game, and the one line still missing.** Faye after expanding to Lv.20/30 reads Basic Doll **208.00 / 469.00 / 154.00** -- the exact P423 prediction (84x2.15=181 +27, 198x2.15=426 +43, 65x2.15=140 +14), at a level and class the model had never been tested against, with the grant appearing the moment the expansion committed and no level gained. The whole panel reconciles: Attack (208+49+105+16+231)x1.05 = 639.45, Defense (154+109+16+231)x1.05 = 535.50, Health (469+247+48+616)x1.05 = 1449.00, Boost 5% (Covenant alone, no helix), header 640/1449/536 = the ceil. That is the FIRST confirmation of the multiplicative rule at a non-max level. One discrepancy remains: the panel counts a **Dispatch Room 16/16/48** that our f22 omits -- DispatchHandler answers CS_GetDispatchInfo with an empty list and StageHandler has no dispatch term, so the client supplies it itself; the gap is x1.05 ~ 17/17/50 on every doll. Operator decision required: add the constant so card and room agree, or keep the map honest to the exclusion. No code change this phase. | **11024** |
| **425** | **A falsifiable prediction ladder for levels 21-59.** The model is exact at 1, 10, 20, 20+expansion, 30 and 60, but 21-29 and 31-59 are unmeasured. Faye (1043, group 33, row 84/198/65) is at level 20 with one expansion and can walk the range, so predictions are recorded BEFORE the data exists -- a match is evidence, not a post-hoc fit. Model: `base = ceil(row x curve(L)/1000) + cumulative grants`; group-33 grants per class are (27,43,14) (34,53,17) (40,63,21) (46,73,24), cumulative (27,43,14) (61,96,31) (101,159,52) (147,232,76). **Predictions to measure: L25 = 246/558/183, L35 = 364/809/265, L45 = 505/1110/364, L55 = 668/1460/479** (plus L30 284/647/213, L40 410/918/301, L50 559/1239/407, L60 731/1609/528). The four spot checks sit in four DIFFERENT expansion classes, so they exercise the class-2/3/4/5 grant rows individually -- closing P423's gap where only the cumulative class-5 sum had been observed. A miss is diagnostic: L25 wrong = curve wrong for 21-29; L25 right but L35 wrong = class-3 grant wrong; all non-cap levels wrong but caps right = grant applied inside the curve instead of after it. No code change. | **11086** |
| **426** | **The prediction ladder came back 11 for 11; levels 1-60 are closed.** Every value pre-registered in P425 landed exactly -- 11 panels, **33 of 33 figures exact**, zero residual. Faye 1043: L25 246/558/183, L30 284/647/213, expand-cap-40 318/700/230, L35 364/809/265, L40 410/918/301, expand-cap-50 450/981/322, L45 505/1110/364, L50 559/1239/407, expand-cap-60 605/1312/431, L55 668/1460/479, L60 731/1609/528. The three expansion steps are the new evidence: class-3 (+34/+53/+17), class-4 (+40/+63/+21) and class-5 (+46/+73/+24) are now confirmed INDIVIDUALLY, where before only the cumulative class-5 sum had been seen through a level-60 doll. Closes levels 21-29, 31-59 and the class-3/4 grant rows. Remaining open in Combat and Deployment: dispatch (parked by the operator -- system not implemented), f6 fixed keys, f9 attachments, f62/f52/f59/f60, battle channel 20701-20713, and group coverage (7 of 68 classes sampled; the rule is uniform across those 7, so that is breadth, not an unknown). No code change -- verification is against the client's own Training Complete / Neural Expansion cards, compared programmatically. | **11142** |
| **427** | **Attachments: the f9 shape and the f2 join are sourced; the stat path is not.** First pass at the attachment system. The slot shape is decoded exactly from the retail fixture (doll 1009, four slots): `{f1, f2, f3, f4, f6, f7}`. **`f9.f2` = `WeaponModData.Id`** -- all four values are ids in the 782-row table and appear in no other field of any Mod* table: a clean join and the first properly sourced attachment field. `f1` (882/1485/524/1565) is per-instance and in no WeaponModData field; `f3` and `f7` are 64-bit uid-scale and match WeaponMods.Uid / PreviousSuit magnitude; `f4` is present on slots 1-3 and absent on slot 0; `f6` = 1. `f30.f11.f8` repeats the four f1 values as packed varints (08f206 = 882, 08cd0b = 1485). **Negative result on the stats:** all 27 Mod*/WeaponMod* tables were scanned for a field whose values are all PropertyData ids -- only WeaponModPackageData qualifies (7 rows, a packaging table); WeaponModData has 16 fields and none is a property ref; its f16 is the constant [211,0] on all 782 rows. The attachment stat is DERIVED (base + rank + refine + calibration) and that chain is not established. Our server already has a WeaponMods table (11 rows), the proto path (SC_GunWeaponMods) and an inventory command, but emits four EMPTY f9 slots and has no attachment->f22 path. Column names must not be trusted as the wire mapping: Field6 = 1 happens to match f9.f6, but Level = 0 sits against retail f4 = 7 and PreviousSuit = 0 against a 2.4e13-1.4e18 f7. No code change. Next: a controlled pair from ONE doll (no attachment / one equipped / removed). | **11205** |
| **428** | **Combat and deployment closed out for handoff; attachments blocked at 11068.** The operator reports attachments cannot be equipped and asks for a tight handoff. The blocker is named precisely: **`11068 CS_GunWeaponModBelong` (equip/unequip an attachment) has no handler** -- already recorded as MISSING in docs/refitting-room.md section 1.5 -- and it is the only path that fills Weapons.EquippedModIds. The chain is: no 11068 -> cannot equip -> no attachment on a doll -> no f30.f9 entry -> no f22 delta -> the attachment stat formula cannot be derived at all. So P427's "needs a controlled pair" was itself blocked upstream, and the order of work is now explicit: implement 11068, confirm a doll can wear one attachment, then take the pair (none / one / removed). Emitting an f9 slot before the stat path is sourced stays forbidden -- it is the record whose wrong byte emptied the battlefield in P380. DOCUMENTATION DELIVERED: new docs/handoff-combat-and-deployment.md -- one read, eight sections (state line; what works with its evidence; the formula and every input's source; the evidence ledger; code map + DB tables; open items in attack order with each blocker named; the traps that already cost phases; build/restart/launch/verify with the one StatMap log line). docs/README.md now routes Combat and deployment to it first; handoff-global-standalone.md header points to it; Combat-and-deployment.md section 9 item 4 rewritten with the decode and the 11068 blocker. No code change, no build, no restart -- server still up on 7001 with the P423 build. | **11288** |
| **429** | **Attachments can be equipped: 11068 answered, and the equip is persisted.** P428's blocker was a prediction; the operator's click made it a measurement. **11068 arrives twice with identical bytes** — `08 D8 10 10 04 18 C5 02` = `{ weaponId 2136, slot 4, weaponModId 325 }` — and the base threw at `GF2DeobfuscatedTcp.cs:3578` both times. Every field resolved against the database before any code was written: `weapon_id` is the **Weapons row id** (2136 = definition 10433 on gun 1043, Faye), `weapon_mod_id` is the **WeaponMods row id** (325 = definition 110121353, uid 32010459029030), `slot` is **1-based** (the client sent 4 for the fourth slot). That definition is slot 3 of retail's f9 golden, whose f3 is 32014704511282 — same magnitude as our uid, independently confirming f9.f3 = instance uid. **Negative result:** all 21 fixtures swept for the 1106x/1107x band; 11068/11069 appear **nowhere**, and `steam3.0-5388-attachments-equipped.pcap` has four attachments already on at login, so its equip predates the capture — the reply shape is therefore an inference from the family's echo contract (11064/11065, 11164/11165, 11181/11182). **Change:** `HandleGunWeaponModBelong` resolves weapon and attachment account-scoped, converts the 1-based slot, writes `Weapons.EquippedModIds[slot-1]` (a column with **no writer** before this phase; P430 corrected this line's original "no writer and no reader" — the reader was `ProtoExtensions.cs:150` all along), clears the instance from every other slot of every weapon, treats `weapon_mod_id = 0` as uninstall, answers refusals with the slot's current contents, and replies **echo-only with no pushes** (P376). A second unimplemented message surfaced from the same flow — 11056 red-dot clear — and is now an echo. **Verified:** build 0 errors; both routes mapped; a live equip logged `GunWeaponModBelong: uid 1 weapon 2136 slot 4 -> attachment 325 ([0,0,0,325])`, 11069 sent byte-identical to the request, DB row `2136 \| {0,0,0,325}`, and six seconds later the client sent `11056 {325}` — the red-dot clear for the attachment it had just equipped. **Open:** whether the panel repaints from the echo alone; f9 still empty (now has a real source, still forbidden before the stat path); the stat path underived; unequip untested. | **11358** |
| **430** | **The equip survives a relog because the reader already existed; the refitting room computes attachment stats itself.** Two operator observations, both explained by code already in the tree — and one of them corrects P429. **(1)** Attachments stay worn across relogs because `ToProtoWeapon` has always projected `Weapons.EquippedModIds` into `GunWeaponLite.WeaponMods { Id = mod row, GunId }` (`ProtoExtensions.cs:150`), which travels in the login `SC_GunWeapons`; P429's "no writer **and no reader**" was wrong on the reader and is corrected in place — the column was half-built, missing only the writer, so the first non-empty value this projection ever produced came from the operator's equip. The worn state is therefore **server-sourced**, not a client cache. **(2)** The refitting room's numbers move when an attachment is equipped, while `BuildStatMap` contains **no `WeaponMod` reference at all** (grep, zero hits) — so the attachment's contribution is the **client's own arithmetic** over the instance record we already send (`stc_id`, `locked`, `suit`, `mod_suit_power_id`, `exp`). That makes the panel an **oracle** for the attachment stat (controlled pair 0 → 1 → 0 yields the delta with no capture), retires the idea that the server needs a per-attachment stat table, and narrows the `f9` question: it may be the **"which instances are worn"** carrier rather than a stat input. **Prediction with its test:** emit `f9` for one doll, one slot, carrying only sourced fields (`f2` = definition, `f3` = instance uid, `f6` = 1; omit `f1`, `f4`, `f7` rather than guess) and compare the battle card to the room — card matches the room means `f9` is the carrier and the stat path closes with no formula; card stays base means the stat must be added to `f22` from the measured delta. Both outcomes are informative, which earlier `f9` attempts were not. **Implemented and running as P431** — with `f3` corrected to the base stat roll (all four retail `f9.f3` values are in `Data/base-rolls.json`, so `f3` is the `locked` roll, not a uid; `f7` is in neither and stays omitted). The prediction is registered in P431 §3; `NTR_F9_ATTACHMENTS=0` reverts to four empty slots without a rebuild. Do not add `f1`/`f4`/`f7` until the first result is read — this is still the record whose wrong byte emptied the battlefield in P380. | **11550** |
| **432** | **The weapon block carries no level (so `f11.f3` is it); three of four worn attachments share a slot, and retail's did too.** **(1) Weapon level.** The save is correct (`Weapons` 2136: definition 10433, Level 60, BreakTimes 1, gun 1043) and only one row exists for that definition, so it is not a duplicate-weapon pick. The camp unit record has **no weapon-level field at all** — the weapon is `f30.f11.f2` (definition) with two hardcoded constants beside it (`f3 = 1`, `f6 = 1`). The room prints 60 because that is `GunWeaponLite.Level` from the roster; the card prints 1, so it reads the record, and `f3` is the only candidate. Retail's `f3 = 1` on 11 units is consistent with the role — every capture came from an account with unlevelled weapons. **Change:** `f3 = weapon.Level`, `f6 = weapon.BreakTimes`, read from the row. Discriminator: the card must print 60. **(2) Only one attachment tile.** The 'one per slot type' theory is **falsified by the retail fixture**: retail's four worn mods are `f15` **54/53/53/53** — identical to Faye's `54/53/53/53` — and retail carried all four. The mapping message cannot carry placement either: `GunWeaponLite.WeaponMod` is `{id, gun_id}`, two fields, no slot (`GF2_deobfuscated.proto:10411`). Remaining candidate is the per-instance slot key in `f30.f9.f1` (retail `882/1485/524/1565`), which the P431 probe omits on purpose. Cheap discriminator needing no build: leave one slot-54 and one slot-53 mod equipped — two tiles means placement is by definition slot, one tile means it needs `f1`. Build 0 errors; server restarted, client relaunched. Neither finding read in game yet. | **11610** |
| **433** | **The room's breakdown names two terms the map never had: Dispatch and the attachments.** The operator's `View Details` panels are transcribed (Attack 731 Basic Doll / 341 Weapon / **242.54 Weapon Attachment** / 105 Affinity / 74.80 Covenant / **16 Dispatch** / 231 Pattern = 1741.34; Defence 528/109/44.20/16/231 = 928.20; Health 1609/247/126/48/616 = 2646.00). Covenant is **5 % of the other lines** — exact on Defence (884×5 %=44.20) and Health (2520×5 %=126.00) — so the panel is a plain sum with covenant as its own line, and our multiplicative form reproduces it: `1479=(731+341+105+231)×1.05`, `2596`, `912` all exact. **Implemented:** `DispatchFlats` (16/48/16, the constant omitted since P424) and `AttachmentFlats` (each worn mod's `locked` attr-1/2/4 words × its own `suit` multiplier: 4×24×2.0 = **192**). **Open, measured not modelled:** the panel's attachment line is 242.54, so ~50.54 is a set/boost layer (3 of 4 mods set 531, one 541) and crit damage is +40 points against one rolled `10/50`×2.0 = +10. Expected: Health 2646 and Defence 929 exact, Attack 1697 vs 1741.34 — ~44 short by a *named* term. Next: one attachment equipped, read the line (≈48 ⇒ set bonus; ≈60 ⇒ per-mod multiplier). Build 0 errors, server restarted, client relaunched; `StatMap` now logs `attach=` and `dispatch=`. | **11665** |
| **434** | **`f9.f1` is the attachment instance — its absence is why the battle had no attachment at all.** The operator's read was right: cosmetic in battle. Retail's captured `f9.f1` values are `882/1485/524/1565` — four *different* small numbers for four different attachments, i.e. an instance id, not a slot index. Alternatives falsified: slot index (not 0..3) and weapon family id (`GunWeaponData.f30` is `[2041,1032,9012,11012]` for weapon 10433 and `[2011,1011,12011,3011]` for 11010, matching neither). Signature that exposed it: with **one muzzle** the room reads **45 % crit / 160 % crit damage / 1741.34 attack** while the card reads **30 % / 120 % / 1546** — an attachment contributing to nothing is a record the client could not tie to an instance. **Change:** `BuildAttachmentSlots` now sends `f1 = WeaponMods.Id`, and emits **every** filled slot rather than the first. **Two outcomes:** (A) card jumps to 45/160/1741 ⇒ the client derives attachment stats in battle from the triple and the stat path closes with no server formula; (B) card unchanged ⇒ attachments are never computed in battle and the term must go into `f22`, with the one-muzzle room line as the target (+195.34 attack, +15 crit, +40 crit damage). Build 0 errors; server restarted; client relaunched. | **11720** |
| **435** | **Outcome B: the client never computes attachments in battle; and the room panel was cached.** With `f9` carrying the instance id (`slot1:id251/def20413453/roll…`) the battle card still read **1546 / 30.0 % / 120.0 %** — identical to the `f22` sent (`attr=48 attach, dispatch=16`). So `f1` was not the missing link and the client does not derive attachment stats in battle from the record: **the term must be computed server-side into `f22`**. **Second finding:** the `View Details` panel is cached — it reads 1741.34 / 45 % / 160 % in both screenshots, one taken with four attachments worn (`{251,330,283,224}`) and one with a single muzzle (`{251,0,0,0}`), while the save and the battle card both confirm the unequip. So P433/P434's `+195.34 attack / +15 crit / +40 crit dmg` describe **four** mods, and every future reading must force a panel refresh (relog) first. **Next:** with one mod worn and a fresh panel, the three deltas off 1444.4 attack / 30 % / 120 % solve the per-attribute coefficient for a roll of `24 / 38 / 50 / 50` at suit `2000`. | **11769** |
| **436** | **The attachment formula, from the attachment's own panel: `value × (1 + suit/1000)`.** The muzzle's panel prints **Attack +72 / Crit Rate +15.0 % / Crit Damage +15.0 % / Attack Boost +11.4 %** for roll words `24/50/50/38` at suit `2000` — every one is `value × 3`, so calibration **adds** its percentage over a 100 % floor; P433's `value × suit/1000` was the wrong side of that 1 (48 vs 72). Attribute ids corrected by the panel: **1 Attack, 9 Crit Rate, 10 Crit Damage, 29 Attack Boost** (P347 had 9/29 swapped). The weapon also carries crit damage — its property row `41118` has `f10 = 250`, i.e. the room's `120 + 25 + 15 = 160 %`. **Room reconciles to the decimal:** base `731+341+105+231+16+72 = 1496`, boost `170.544`, covenant `74.80` → **1741.344**. Health/Defence already exact from P433. Shipped: `AttachmentFlats` scaled by `(1+suit/1000)`, new `AttachmentPercents` (9/10/29), `WeaponContribution` returns `f10`, `BuildStatMap` feeds boost into `percents[29]` and crit terms into attrs 9/10, `StatMap` logs `crit+/critdmg+/boost+`. Expected on Faye: 1742 / 2646 / 929 / 45.0 % / 160.0 %. Build 0 errors; server restarted; client relaunched. | **11821** |
| **437** | **Weapon effects and set bonuses are rendered but never applied; the one record gap is `f11.f8`.** Operator measurement: `Vestal Suspire` (+10 % Physical, +10 % within 3 tiles) leaves HP damage identical at ≤3 and ≥4 tiles, so the damage-modifier layer is display-only. The stability figure (2 at every range) is not a valid metric — stability is a fixed channel, not damage %. Camp record diffed against `golden/msg_10307_attachments_3.0-5388.bin`: `f30` order identical; `f11.f2` definition, `f11.f3` level (60 vs retail's 1, consistent with P432) and `f11.f6` break count all match; **`f9` lacks retail's `f4 = 7` and `f7` (19-digit)**; **`f11.f8` was four empty entries where retail names each slot's attachment instance** (`882/1485/524/1565`). **Change:** `BuildAttachmentMirror` fills `f11.f8` with `{f1 = WeaponMods.Id}` per filled slot — the same ids `f9.f1` already sends. **Prediction:** if the client resolves per-slot effects through that mirror the trait/set go live; if damage stays flat, effects are not in the camp record at all and the honest close is 'rendered, not applied'. Build 0 errors; server restarted; client relaunched. | **11920** |
| **438** | **The weapon trait is not applied; the attachment set is untestable on this doll.** After the `f11.f8` mirror was filled (P437), the weapon trait's distance clause still does nothing: HP damage **1135 at both ≥4 and ≤3 tiles** (stability 2 both ways — an invalid metric, fixed channels). Valid test: Physical doll, Physical bonus, distance gate. **Eliminated for the trait:** attachment framing (`f9.f1` instance + `f11.f8` mirror — filled, retested); the weapon block (`f11.f2/f3/f6` match retail field for field); the client fetching effect state (`11036`/`11038` never requested, zero `not implemented`); stats as carrier (exact and already applied — modifiers are not stats). **The set bonus is NOT closed:** `Burn Boost` modifies Burn damage and Faye deals Physical, so no hit of hers can decide it — the client shows 3/3, application unverified, needs a Burn doll/weapon and a controlled comparison. **Remaining, ranked:** weapon polarization `11034/11036/11038` (MISSING, and the panel's Calibration Rank/trait-level system — but the client never asks for it); the battle channel `20701–20713` (if retail applies modifiers server-side, no client record can carry them); `f9.f4`/`f9.f7` (last unknowns, no table source). No code change. |
| **439** | **The 'elite weapon' fields were in a capture all along: `f11.f7` is rarity, `f11.f5` is conditional.** Operator hypothesis (captures had no elite weapon) is half wrong in the useful direction: `msg_10307_3.0-5388` carries four **tier-5** weapons (10353/10403/10563/10423, all `_5`), and their units send two `f11` fields we never send. **`f7` = the weapon's rarity grade** — equals `GunWeaponData.f11` on all four (5), and the one `_3` unit omits the field; it is not the table's `f6` (1/3/5/1 across the same units), so tier/break confusion is ruled out. **`f5` = conditional and matches no table id** (`4132834`, `4132184`, zero table references), present on exactly 2 of 4 tier-5 weapons — the shape of a signature/imprint value; Faye's weapon is her signature so retail would carry it, but the value is not derivable, so it stays omitted. Record `f6` varies per instance (1/6/1/1) against a table 1/3/5/1 → break count, not a definition property. **Change:** `f30.f11` now sends `f7` = rarity when non-zero; our elite weapon previously sent no grade. **Prediction:** grade-gated effects make the distance test show +10 %; if damage stays 1135/1135 the gate is `f5` (imprint) or an unseen field, and the next capture must come from an account with its signature weapon equipped. Build 0 errors; server restarted; client relaunched. | **12022** |
| **440** | **Effects are inert with the record at parity: closed, with the only two levers named.** `f11.f7` (rarity) added in P439 changed nothing: HP damage still **1135 at both ≥4 and ≤3 tiles**, stability 2 both ways. **Parity check:** 0 dropped/unmapped messages in the session; `11036`/`11038` never requested; `11096` is `GunWeaponSkinItems` (skins); `f30.f11` now sends `f1,f2,f3,f6,f7,f8×4` with **only `f5` absent** (imprint value, no table source); `f9` slots carry `f1,f2,f3,f6` with `f4`/`f7` absent (no source). **Conclusion:** weapon base + secondary stats apply (in `f22`, exact); imprint/effect/trait and the attachment set bonus are rendered and never applied. **Two levers, both needing evidence we lack:** a retail capture from an account whose signature weapon is equipped with an active imprint (to learn `f5`), or the battle channel `20701–20713` if retail applies these server-side. Recommended next workstream: **fixed keys `f30.f6`** — sourced gap, no dependence on this layer. No code change. | **12070** |
| **441** | **The weapon swap proved the client recomputes the loadout; `f11.f5` is the last candidate for effects.** Announcing a foreign weapon (`NTR_WEAPON_OVERRIDE=11010`) with `f22` untouched changed the battle card from 2579/90.0 %/160.0 % to **1496/30.0 %/145.0 %** and T-posed the doll. `1496 = (731+341+105+231+16)×1.05` — everything except the attachments' 288 flat and 45.6 % boost; `145 = 120+25` — base + weapon crit damage, without the attachments' +15. So the client **recomputes equipment terms from the record's components** and **slot-filters attachments against the weapon** (HG families `2041/1032/9012/11012` vs the AR's `2011/1011/12011/3011`). P385's 'card prints f22 verbatim' holds only while the record is self-consistent — under disagreement the client's computation wins; and P432's 'only the muzzle renders' shares that root. **Armed:** `NTR_WEAPON_EFFECT=4132834` puts the captured value into `f11.f5` — the only weapon-block field retail sends that we never do (conditional, in no table). Damage/panel change ⇒ `f5` is the effect carrier; no change ⇒ the remaining candidate is the weapon's **instance** state, which the camp record carries nowhere (`f11.f2` is a definition). Build 0 errors; both switches env-gated and off by default. | **12115** |
| **442** | **`f11.f5` is the weapon instance (proved by a broken rig), and the skills block carries an `f15` we never send.** `f5` evidence: absent → normal; captured `4132834` → **T-pose, SMG in hand, stats collapsed to 1496/30.0 %/145.0 %**; Faye's real `Weapons.Id` `2136` → **animations restored, stats normal**. An unresolvable value degrading exactly what an unresolvable weapon reference would break identifies the field: `f11.f2` is the definition, **`f5` is which copy she carries**. It does **not** activate the trait (damage 1135 both ranges). **Skills block diff:** retail carries **7** skill ids with levelled suffixes (`0403/0502/0702/0803` + two 9-digit variants) against our fixed **5**; and retail carries **`f15 = {f1 1010, f2 500, f3 0}`**, absent from ours. `f15` is conditional — present on the level-60/tier-5 and attachments captures, absent on both low-level ones; `f1` varies per doll (1010/1011/1014/1015). **Armed:** `NTR_UNIT_F15=1010` on top of `f5 = 2136` — one new variable against the 1135-damage baseline. Build 0 errors; switches env-gated, off by default. | **12162** |
| **247** | Weapon banners are a separate family and must be extended by `f4 == 4` | **456** |
| **248** | Resetting the account to the starter account (snapshot, not an ad-hoc wipe) | **495** |
| **249** | Neural Helix: the relog restore is field 51, and it was never being sent | **552** |
| 250–257 | The repaint hunt, the mask discovery, and the write that must never be repeated (one chapter) | 602 |
| **258** | Why the client cannot be decompiled, and the tool that proves it (IL2CPP, encrypted metadata) | **655** |
| **259** | The key column: field meanings, the equip mistake, and the agreed Common Key workaround | **760** |
| **260** | Key installation: persistence, uninstall intent, and the Peak key field (52) | **813** |
| **261** | Common Keys are universal; Fixed and Peak Keys are doll-bound | **901** |
| **262** | The three key rings: six defects fixed, and the Common Key unlock marked deferred / brute-forced | **924** |
| **263** | A universal key lives in one ring — move it on install, repaint the doll that lost it | **959** |
| **264** | Tooling: a tracked home for the capture pipeline, and two facts the fixtures settled | **1000** |
| **265** | `capture`: the arming tool, and the two defects its own checks found | **1094** |
| **266** | Steam is a valid capture target; three blind checks fixed; why the live session cannot be captured | **1158** |
| **267** | The first live capture: a 3.0.5388 battle, 1.47 M packets, 0 drops | **1249** |
| **268** | Closing the two gaps before calling the capture tool finished | **1338** |
| **269** | `CS_StageResultNext` is gzip-compressed on 3.0, and the capture tool proves it | **1408** |
| **270** | Tightening that disproved its own first answer: what a live capture can actually prove | **1475** |
| **271** | `gf2cap` lands: the seventh decoder is the first tracked one, and it closes the P239 gap | **1565** |
| **272** | Hole tolerance proved against a real loss, and the inference it replaced was wrong | **1663** |
| **273** | The 3.0-vs-2.7 `SC_StageInto` diff: the outer map holds, the unit record does not | **1747** |
| **274** | The level confound is broken: two of P273's claims were wrong | **1843** |
| **275** | The growth is equipment, not level: keys and attachments are in `f30`, as slots | **1923** |
| **276** | Keys are equipment, proven: a level-3 doll with three keys fills `f30.f8` | **1990** |
| **277** | Attachments land in `f9`, and the last five fields are level-correlated after all | **2051** |
| **278** | Fortification eliminated: the group is level-gated, with computable capacities | **2123** |
| **279** | `ntrtables`: the table reader/writer the last two phases kept hand-rolling | **2186** |
| **280** | `ntrlog`: which install wrote this log, what is failing, and what was never answered | **2247** |
| **281** | `coverage`: 20 % of the client's protocol, and 2,112 ids that number themselves | **2343** |
| **282** | `replay`: the emulator is drivable headlessly, and `SC_Index` differs only in its payloads | **2434** |
| **283** | `replay script` found a real protocol gap: `SC_Sync.active_time` was never sent | **2542** |
| **284** | Replaying the whole capture: 49 shape mismatches across 34 requests | **2597** |
| **285** | Proto-aware comparison: two of P284's gaps were the tool's own fault | **2705** |
| **286** | `StageRecord` is a canned fixture, and sequence replay flatters itself | **2774** |
| **287** | `StageRecord`, corrected: the key is right, the data is invented | **2827** |
| **288** | `StageRecords` foundation: entity, DbSet, table — and no migration tool | **2879** |
| **289** | `dotnet-ef` installed; a hand-written `Migration` is silently ignored | **2930** |
| **290** | Scaffolding from the server project builds against an empty model | **2953** |
| **291** | Duplicate-context error, and a snapshot a failed scaffold had rewritten | **2975** |
| **292** | `AddStageRecords` applied; the re-emitted `GachaProgress` block removed by hand | **2997** |
| **293** | Opening the `StageRecord` switch-over: where the seam actually is | **3034** |
| **294** | `IStageRecordService` — the seam, and no `HandleStageResult` to hook | **3078** |
| **295** | Stage-clear write path: `StageResultHandler` records cleared stages, win only | **3109** |
| **296** | `SC_StageRecord` answers from `StageRecords`; 9,510 lines of constants deleted | **3132** |
| **297** | `CS_StageInto` without a formation block: `NullReferenceException` at battle load | **3151** |
| **298** | The account was reset to "new player": the constants WERE the history | **3184** |
| **299** | Gap list re-derived from the running server: 93 % of real demand, 11 ids | **3219** |
| **300** | Top of the gap list closed: 1 real reply, 2 labelled stubs, 651 routes mapped | **3261** |
| **301** | Clear path complete: `old_ccs`/`new_ccs` reply, persisted objectives, `SC_StageRecordUpdate` push | **3298** |
| **302** | `complete_challenges` is an objective bitmask (1/3/5 measured); OR, never increment | **3321** |
| **303** | `GachaSelectUp` persisted; `ChapterTakeReward` blocked on undecoded reward data | **3356** |
| **304** | Up-selection verified live; permanent banners were excluded from every list | **3410** |
| **305** | Rate-up banner: inferred featured doll overrode the player's selection; rule 3 honoured | **3463** |
| **306** | Starter reset re-verified after the migration; it now resets stage progress and restores the baseline | **3514** |
| **307** | Starter reset is one self-verifying command; three PowerShell traps recorded | **3558** |
| **308** | Fidelity sweep: 24/25 answered, 16 shape matches; `GunWeaponLite.f7` baseline decoded | **3595** |
| **309** | `Guns`/`PublicTalentSkillItems` diffs decoded: account content, not builder defects | **3648** |
| **310** | Content-rich sweep abandoned on evidence: grants cannot create per-doll progress | **3690** |
| **311** | `SC_Guns` decoded: 39 dolls / 16 signatures, grade-gated fields, 3 unnamed | **3735** |
| **312** | `Exp = 120` traced to `CreateDefault` — a copy of Energy that made the first ~12 levels free | **3809** |
| **313** | `f9` analysed and shelved (needs a second capture); `SC_GetBgm` decoded, needs persistence | **3870** |
| **314** | Second capture: `f6`/`f9`/`f12` stable per doll, not derivable; `capture.py` verdict fixed | **3918** |
| **315** | Weapon mods: builder dropped `locked`/`suit_power_id`, fixed; acquisition still missing | **3982** |
| **316** | Weapon-mod source identified: Target Study (Supply) — a missing mode, phased plan | **4019** |
| **317** | Target Study decoded: ladder is `StageData` 271xx; type-21 universe does not cover it | **4059** |
| **318** | Target Study is SimCombat; attachments granted by `SC_NewGunWeaponMod` (capture decoded) | **4113** |
| **319** | Drop chain mapped to `DropPackageData`; attachment selection rule still unknown | **4165** |
| **320** | Target Study attachments work end to end — pool decoded, handler verified by replay | **4210** |
| **321** | Target Study screen was black — supply list was never answered | **4270** |
| **322** | Supply list answered, screen still black — weekly ladder is a zero stub | **4305** |
| **323** | `gf2cap` reads map values; Supply screen served retail's weekly ladder | **4353** |
| **324** | Spinner was `CS_Plan` — default branch sent no reply | **4401** |
| **325** | Target Study pays items + duplicate crystals, not just attachments | **4437** |
| **326** | Target Study progress is `type 41` — unmapped, so clears never showed | **4488** |
| **327** | Launcher is a resident watcher — relaunches piled up four instances | **4528** |
| **328** | Unpatched launch let the retail updater run; baseline + verify script added | **4556** |
| **329** | Logon task keeps one launcher resident; versions aligned at 1199858 | **4609** |
| **330** | Launcher runs hidden; starts only when none is running | **4665** |
| **331** | Logon task is now a watchdog — a dead launcher is replaced within 5 s | **4707** |
| **332** | Unpatched launch root-caused (missing launcher); repair-only watchdog proved | **4748** |
| **333** | Weapon Attachments: enrolment, and half the drop table was unrenderable | **4792** |
| **334** | Target Study drops belong to the clear, not to the claim (retail capture decoded) | **4904** |
| **335** | Attachment instances: `suit` carries the stats; generator replaces the fixture | **4956** |
| **336** | `suit` decoded: calibration is polarization; three percentages in tenths | **5012** |
| **337** | `locked` is the base stat roll; a drop is never calibrated | **5059** |
| **338** | Auto Mode is `CS_Raid`; implemented, set filter still open | **5108** |
| **339** | The selector is a suit plan, not a set: the drops now carry the chosen power | **5122** |
| **340** | Every Target Study mission cleared at once; `type 41` covers four ladders, not one | **5194** |
| **341** | Starter snapshot regenerated from live state; the reset can no longer forget a table | **5244** |
| **342** | Every rolled attachment is kept: no duplicate drop, and `8307` was never granted | **5291** |
| **343** | Every drop showed as Locked: the lock plan we answered was 17 invented rows | **5354** |
| **344** | The lock toggle answered; a grant now announces itself unlocked | **5435** |
| **345** | The operator's auto-lock rule (set + stats), and the plan shape that satisfies it | **5485** |
| **346** | The switch the server never sent (11145) — the actual cause of every attachment arriving Locked | **5530** |
| **347** | The lock-plan dialog stops freezing: plan editing (11148/11150/11152/11154) implemented | **5575** |
| **348** | Attachment stats are generated uniformly instead of replayed from retail's surviving samples | **5770** |
| **349** | The attribute count is fixed per definition, not drawn — muzzles always roll four | **5820** |
| **350** | Muzzles locked by a Burn plan: a family's secondary slot carries no set effect at all | **5868** |
| **351** | Drops draw their set effect per drop, spanning powers 1–16 — **WITHDRAWN by 360** | **5911** |
| **352** | The Lock Plan set list is inventory-derived on this client build, not a server bug | **5952** |
| **353** | Reverted: the suit plan decides the set effect again (P351's per-drop draw removed) | **5989** |
| **354** | Placeholder plan rows rejected — an empty attribute list crashes the client's handler | **6014** |
| **355** | Row 0 is the "No Set Effects" plan row — 17 rows, and its absence crashed the dialog | **6048** |
| **356** | The Lock Plan set list — mechanism measured; the seed was tried and reverted (broken tiles) | **6081** |
| **357** | Card list keyed on the powers the bag covers — **our build; "retail covers 1–16" withdrawn by 361** | **6123** |
| **358** | Attachment catalogue in the Lock Plan dialog — UNSOLVED at the time; see 361 for the defect | **6167** |
| **359** | The Lock Plan list is a login-time snapshot of the bag's powers — **our build only, NOT retail** (see 361) | **6331** |
| **360** | **Correction: the "per-drop set effect" was a duplicate announcement — 351 WITHDRAWN** | **6404** |
| **361** | **The catalogue defect restated: retail shows every card at count 0 — RESOLVED in 362** | **6472** |
| **362** | **FOUND AND FIXED: the Lock Plan catalogue is built from the enrolment stream (11062); login must send the list only** | **6531** |
| **363** | **Target Study: the other three categories now award attachments (all 32 stages generated)** | **6596** |
| **364** | **Refitting Room: panel-by-panel inventory + three stale documents corrected (no behaviour change)** | **6663** |
| **365** | **A doll drawn mid-session is level 1 immediately — the unlock map and the room's doll list are re-sent on the draw** | **6709** |
| **366** | **The Common Key node is FIXED: field 47 paints it, and the activation is derived from a complete spine** | **6823** |
| **367** | **Attachment calibration works — roll, Confirm, Restore — with a 100 %–200 % floor** | **6917** |
| **368** | **Extreme Calibration: the button is `AdvanceEnhance` 11058, the base stat climbs to its line, the multiplier to 200 %** | **7009** |
| **369** | **Calibration: one multiplier per base-roll word — a muzzle's fourth stat moves too; the four-row Extreme screen sends key 3 (verified in game)** | **7100** |
| **370** | **Dormitory hub written (`docs/dorm.md`): six routed messages, four handlers, the pose gate's input on the wire and unread, affinity display-only** | **7189** |
| **371** | **Dorm T-poses fixed: the server was sending the battle costume; the dorm needs the casual outfit (`ClothesData.Type == 2`) — verified in game** | **7266** |
| **372** | **Every outfit locked: `SC_Index` died on a duplicate attachment id (`MapField.Add`) — all index loops are set semantics now; verified in game** | **7353** |
| **373** | **Dorm poses: every pose renders unlocked on a level-1 account — the achievement map is the gate, verified in game** | **7423** |
| **374** | **Affinity: gifts, levels, rewards and the Affinity Key ring — eight defects fixed, level 9 by design, verified in game** | **7498** |
| **375** | **The Covenant: level 5 + the ring item — 5 % endowment and the hand ring, verified in game** | **7575** |
| **376** | **Remoulding Pattern: the gate was `grass_group`, slots are 1-based, and the reply is echo-only — verified in game + retail capture; §6 same-day correction reverted the roster push that broke doll expansion** | **7636** |
| **377** | **Universal key evolution: the `locked` word is three 16-bit row states — store and echo, never parse; verified in game across a relog** | **7740** |
| **378** | **Growth Data flowers: real retail capture (430 entries, 375 variants, 2-3 rolls) and the tile number is an attribute total, not a rarity — 4-rated set ships, verified in game** | **7820** |
| **379** | **Banners: patch the client's windows (a floor, not an offset), then dedupe reruns on `f30`/`f29` — 8 live to 194, then 90 — verified in game; chapter backfilled at P380** | **7891** |
| **380** | **Combat blocker 1: the 3.0 camp record (13-entry `f30` with four attachment slots, `f41` gone, `f3` from `GunBirthPoints`) — and the stat source that does not exist, so the 27-entry `f22` was NOT faked; §7 same-day correction: the `f3` slice carried the separator colon and emptied the battle** | **7927** |
| **381** | **Combat blocker 2: only one of the camp record's three equipment arrays can be honest — `f30.f8` universal keys wired from `PublicTalentSkillItems` (`{uid, keyId, dollId}`), while `f6`'s retail ids belong to no key family and `f9` needs per-instance values no table carries** | **8101** |
| **382** | **Blocker 2: the battle panel reads `f22` verbatim while the refitting room computes its own numbers — the Common key's rows decode as `attr << 8 | level` and are applied to crit rate/crit damage (+0.5 % per level); attrs 29/30 are that key's other two rows and stay unapplied** | **8212** |
| **383** | **Every `f22` id now has a name: `ClientInspect --consts` reads `ProtoObject.Property` (127 ids) out of the client's metadata — `29/30/33` are Pow %/MaxHp %/ShieldArmor %, `87-91` elemental mastery, `203-223` the doll's class block; `29/30/33` wired with their measured 50 baseline** | **8312** |
| **384** | **The stat formula from the operator: `(Initial + Flat) x (1 + %)` — ids `1/2/4` + `225/226/227` + `29/30/33`; the ratio table shows the flat scale stepping 5.5-7.1x up to level 20 and 42-47x at 60 (class ladder), and `%ATK` is gear-derived (79-96% on retail level-60 dolls vs our 5% baseline)** | **8412** |
| **385** | **Controlled capture kills P383's assumption: with `29:50 30:50 33:50` provably in the payload the unit card still printed 276/964/269 — it displays attrs 1/2/4 and does not apply the percentages; Combat Effectiveness tracks the doll record while the card tracks `f22`** | **8505** |
| **386** | **The per-level stat ladder exists: `GunPresetGroupPropertyByGroupIdData` → `PropertyData[group x 1000 + level]`, 74 groups x 60 levels — Groza's level-60 row is Pow 2726 / HP 8284 / Armor 745 / CritMult 1400 where the map had been sending 276 / 964 / 269 / 1200 from her level-1 row times an invented 5 %-per-level curve. Base switched, curve removed** | **8576** |
| **387** | **Retraction of P386. The operator's `View Details` panel decomposes Attack/Defense/Health ADDITIVELY — Basic Doll + Weapon + Neural Helix + Affinity + Covenant + Remolding Pattern — and Basic Doll at level 60 is 539/553/1981, so the P386 table row (2726/745/8284) is some other entity's block. Reverted. Basic Doll grows ~8.1x from the level-1 row, not the 3.95x the emulator assumes; the five system terms are absent from f22 entirely** | **8663** |
| **388** | **The stat model from the operator's DPS simulator (read-only): `ceil((base + flat) x (1 + pct))` at ONE final-stat point, a flat bucket per source (weapon/dispatch/remolder/helix/affinity/attachments/cooking), percentages applied PER SOURCE (helix +12% global + 5% nodes), and Basic Doll as per-doll level-N data the simulator sources externally — so the growth curve stays the single unknown. Target for Groza: 1181 / 4131 / 1163** | **8743** |
| **389** | **The level curve was in our own tables all along: `GunLevelExpData.PropertyId = 100000 + level` -> `PropertyData`, whose f2/f3/f5 (Pow/MaxHp/ShieldArmor ONLY) carry a per-mille multiplier of 1000 at L1 to 6950 at L60. `LevelPropertyData` never references that family, which is why table-name searches missed it. The old 3.95x curve is wrong by 3x. Residual on Basic Doll: 1.25x ATK / 1.17x HP-DEF, and 1.17 is within 0.5% of the helix's 1.12 x 1.05** | **8859** |
| **390** | **The curve is wired.** `LevelFactor()` reads `PropertyData[100000 + level]` and `BuildStatMap` scales attrs 1/2/4 with it, replacing the invented 5%-per-level formula: Groza 276/964/269 -> ~462/1696/473. The 1.17 residual is deliberately NOT baked in, because folding the helix's 1.12 x 1.05 into the doll's own line double-counts once the helix is projected as its own term. Build 0 errors, server 7001 up, client relaunched.** | **8921** |
| **391** | **Helix flats projected.** Tree id = `SquadTalentGunData.SquadTalentTreeId` (Groza 1005, NOT her GunId); each stat node owns `PropertyData[8000000 + treeId*100 + nodeIndex]`, six per tree. Groza sums 131 Pow / 349 MaxHp / 97 Armor with +10% MaxHp; wired into f22 as additions on attrs 1/2/4 and 29/30/33. The panel's helix line for the SAME nodes reads 252.08/1064.44/216.28 — ratios 1.92/3.05/2.23, so the client scales per stat, not globally, and the scale is still unmodelled.** | **8974** |
| **392** | **The stat map is multiplicative**, per the operator: `ceil((base*curve + flats) x (1 + SUM%))`. A contribution's percentage comes from EVERY system, not only its own -- which is why 131 of helix flat prints as 252.08 and 430.9 of Basic Doll prints as 539. Solving the panel for P gives 99.1% / 102.0% / 104.2% (ATK/HP/DEF), one consistent ~2.0x that the additive reading never produced. Wired. The missing ~90% must come from affinity, covenant, pattern, weapon sub-stats and dispatch as PERCENTAGES, not flats -- which is why adding flats one by one never converged.** | **9048** |
| **393** | **The percentages are sourced and EXACT.** The operator's in-game Boost panels: Attack 17% = Helix 12% + Covenant 5%; Defense 17% = same; Health 27% = Helix 22% + Covenant 5%. The helix node rows already carry the extra +10% MaxHp, and PercentBaseline=50 IS the Covenant line -- so a single new constant, HelixGlobalPercent=120, reproduces all three totals to the hundredth. Card -> 694/2598/667. The percentage half of the model is now exact; only the flats (affinity, pattern, dispatch) remain.** | **9116** |
| **394** | **Affinity projected, and EXACT.** `LovePropertyGroupData[GunId]` row ids are themselves PropertyData ids (`6551<gunId><tier>`); Groza's four tiers give Pow 15+27+35=77, MaxHp 86+98+122=306, Armor 34+79=113 -- precisely her panel's Affinity line, with no scale applied. Note the tier count is per doll (4 rows) not the affinity level (9), so love 9 and love 4 pay the same. Dispatch is EXCLUDED by instruction: not implemented here, so it must not contribute. Card -> 784/2986/800. Remaining: covenant flat, remolding pattern.** | **9180** |
| **395** | **Covenant is a percentage, not a flat.** Each panel total divided by its own multiplier gives a pre-% sum (1009.00 / 3252.00 / 994.00), and the Covenant line is EXACTLY 0.0500 of it on all three stats. It is self-referential -- the sum already contains it -- so the other terms divide by (1 - 0.05) rather than adding a 5% line beside them. Card -> 826/3143/842. This also exposes the last gap: ATK's pre-sum needs ~339 more than our flats supply, and Health's ~901, both LARGER than the pattern's displayed 231/616 -- so the pattern line, like the helix line, is displayed after the multiplier. That per-line display scaling is the final unknown.** | **9242** |
| **396** | **THE MODEL IS FULLY RECONCILED.** Read the panel as the formula's OUTPUT: Initial (the Basic Doll line, used RAW) + Flat (weapon+helix+affinity+pattern, RAW) times (1 + 17/27/17%) gives 1180.53 / 4130.04 / 1162.98 -- three for three, exact, no residual. The helix line is flat PLUS its % share: ATK 131 + 12% of 1009 = 252.08; DEF 97 + 12% of 994 = 216.28; HP 349 + 22% of 3252 = 1064.44. Covenant's 50.45/162.60/49.70 is 5% of the pre-% sum. This RETRACTS P395's covenant divisor -- the 5% was always inside Sigma -- and the divisor is removed from code. Single remaining error: our Initial is 431 (62 x 6.95), the game's is 539.** | **9298** |
| **397** | **The Initial is NOT in the grade ladder.** Groza's Grade is 0, so gunGradeData[101701] has no property ref at all; grades 2-7 point at ids absent from PropertyData (only f5=101705021 resolves, 315/371/111, a grade bonus). LevelPropertyData groups 101701-101709 run 80 levels and give 1924-2050 Pow / 4540-4782 HP / 1362-1435 Armor at L60 -- an order of magnitude off 539/1981/553. Also killed a tempting coincidence: 539 = 430.9 + 12% of 900.9 holds for ATK but gives 2051.8 for HP (vs 1981) and 582.2 for DEF (vs 553). Next: GunPresetGroupProperty*, or the Initial is client-computed from GunData the server already sends.** | **9355** |
| **398** | **THE CHAIN CLOSES.** The Unit Information panel shows 539/1981/553 is Groza's BASE BLOCK, not a derived value. All 1,572 tables were scanned: no row contains that triple, and no row contains the pattern's 231 with 616 -- both are client-computed. They are now recorded as per-doll data in Services/GunBaseStats.cs (anchor + pattern) and added to the map. Result: 1181 / 4131 / 1163 against the panel's 1180.53 / 4130.04 / 1162.98 -- EXACT to the ceil, which is what the client's own header row prints. Limitation: anchored for one doll; others fall back to level-1 x curve, ~25% low on ATK at 60. Dispatch excluded by instruction.** | **9403** |
| **400** | **The helix index bug -- found from the log, then fixed.** A StatMap log line now prints the f22 actually sent; in a live battle the card read 1367/1378/4165 and the log showed helix=290 %HP=320, both impossible under the table sums of 131 and 270. Cause: HelixBonuses keyed each node's PropertyData row with `PointId % 1000`, the index WITHIN ITS GROUP (1..3), not the node's place in the tree. Tree 1005 has 8 nodes with index 1 and 3 each with 2 and 3, so eight collapsed onto 8100501 and three each onto 8100502/8100503: Pow 290 not 131, MaxHpPercent 150 not 100, and rows 8100504-06 never reached. The buggy mapping reproduces the log's figures exactly. Fixed to the node's ORDINAL sorted by point id -- the same ordering DollTalentMask uses for the activation bits. Card -> 1181/4131/1163, %HP 270. | **9464** |
| **401** | **VERIFIED IN GAME -- the battle card equals the refitting room.** Groza's in-battle card reads 1181 / 1163 / 4131 against the room's 1180.53 / 1162.98 / 4130.04 (the ceil of each), with crit 20% / 120%, mobility 6 and stability reduction 60%. The StatMap log for the same battle shows helix=131 love=77 pattern=231 weapon=31 and %ATK=170 %HP=270 %DEF=170 -- every term the reconciled one. The combat-stats blocker is CLOSED for a fully-equipped level-60 doll. | **9533** |
| **402** | **THE BASE CURVE, FROM TWO DOLLS.** Nemesis's panel identifies her as doll 1008 (81/204/57 -> 703/1656/463 -- the only match among all 67) and turns the unknown into three measured constants: `ceil(L1 x K)`, K = 8.678216 Pow / 8.116201 MaxHp / 8.120227 Armor, each the INTERSECTION of both dolls' admissible intervals, so zero residual. Against the P389 curve: Pow 6.95x1.2487, HP 6.95x1.1678, DEF 6.95x1.1684 -- POW GROWS FASTER, which is why one curve could never fit and what P391-P397 were circling. Two more facts fell out: the Remoulding Pattern is a MAXED-PATTERN constant (231/616/231 on both dolls, and Nemesis has no plugins at all), and the helix 12% must apply ONLY when a helix exists (Nemesis prints 5% Covenant-only, Groza 17%) -- adding it unconditionally inflated every helix-less doll. All 67 dolls now compute; no per-doll table, no hand-filling. | **9605** |
| **403** | **Pow's growth depends on RARITY; MaxHp and ShieldArmor do not.** Phaetusa is doll 1060 (5-star, L1 92/245/65) with a base block of 802/1989/528. Her HP 1989 and DEF 528 both fall exactly inside the 4-star intervals, but Pow 802 is UNREACHABLE -- the 4-star Pow interval caps at 8.679, giving 799, while she needs (8.706522, 8.717391]. Disjoint intervals => rarity splits Pow ONLY. GunData field 15 is the discriminator (57 dolls 5-star, 10 4-star) and it is the only field confined to 4/5. Implemented: Pow 4-star 8.678216, 5-star 8.711957, MaxHp and Armor shared across rarity. All three verified dolls now exact. Caveat stated plainly: the 5-star Pow constant rests on ONE doll, so it is +/-0.4% (+/-3 points at 800) until a second 5-star confirms it. | **9687** |
| **404** | **THE PER-DOLL ATTACK GROWTH IS `f7` -- A TABLE FIELD, NOT RARITY.** The doll's PropertyData row carries a growth tier in field 7 (six values across the roster: 400/500/600/700/800/900). Groza 600 -> 539, Nemesis 400 -> 703, Phaetusa 900 -> 802. Solving `ceil(stat x (base + perTier x f7))` over all three returns perTier NON-ZERO for Pow but EXACTLY ZERO for MaxHp and ShieldArmor -- which is why ATK was the only stat whose growth looked per-doll. Rarity (GunData f15) and f7 are INDEPENDENT: both rarities span 400-900, so P403's two-constant rarity split was sampling luck and is withdrawn. Wired: ATK60 = ceil(Pow x (8.641310 + 7.83e-05 x f7)); all three dolls still exact. OPEN: three dolls bound but do not pin perTier (feasible 5.51e-05..1.014e-04), worth at most ~2 points. Decisive test: a tier-400 doll such as 1034 or 1070 -- this model says 841-842, a rarity split says 846. | **9767** |
| **405** | **Soppo settles the tier question AND exposes a weapon bug.** Doll 1076, L1 97/240/62, tier 600 -- the SAME tier as Groza but 5-star against her 4-star -- and the two admit a COMMON constant (8.690722, 8.693548]. Two dolls of different rarity sharing one tier kills the rarity hypothesis outright; f7 survives and its range halves again (5.51e-5..1.014e-4 -> 5.90e-5..8.85e-5, constants now base 8.647735 / perTier 7.40e-05). Her Boost panel also read 20% = Weapon 15% + Covenant 5%, and PropertyData[41196] = { Pow 56, PowPercent 150 } -- the weapon carries its OWN attack percentage in field 29, which WeaponAttack never read. WeaponContribution now returns both. All four dolls exact against their panels. | **9844** |
| **406** | **VERIFIED IN GAME -- Soppo 1502 / 881 / 3008** against her refitting room's 1501.20 / 880.95 / 3007.20, exactly the P405 prediction, and the server log for that battle reads %ATK=200 helix=0 love=120 pattern=231 weapon=56 -- i.e. 20% = weapon 15% + covenant 5%, the branch that was broken until P405. She is the first doll to exercise the weapon-percentage path. Four dolls are now verified against their own panels, covering helix and no-helix, 4-star and 5-star, percentage and percentage-free weapons, and growth tiers 400, 600 and 900: EVERY BRANCH OF BuildStatMap has been exercised in a live battle. | **9921** |
| **407** | **Welrod sets the precision floor: +/-1 point and no better.** Welrod = doll 1063, tier 600 (no new tier), identified by HP 3479.70 / DEF 973.35 EXACT; her weapon PropertyData[41175] = { Pow 45, PowPercent 150 } confirms the weapon path a third time. But tier 600 now holds three dolls whose admissible constants are DISJOINT (Groza 8.6774-8.6935, Soppo 8.6907-8.7010, Welrod 8.7013-8.7143) -- no (base, perTier) pair fits all five. Brute force over the whole space bottoms out at total error 1, which the code already achieves (Welrod -1, the rest exact). Constants left unchanged. CONSEQUENCE: measuring tiers 500/700/800 would NOT make the model exact -- the residual is per-doll, not per-tier, so that work is now optional rather than the last gap. | **9972** |
| **408** | **THE CAUSE OF THE LAST POINT: the game multiplies a FRACTIONAL Pow we cannot read.** With K = 8.68 held fixed, solving for the pow each verified base needs gives offsets of -0.07 / +0.04 / +0.18 / +0.34 / +0.25 -- ALL inside +/-0.5, the exact signature of a decimal rounded to an integer. Our tables are protobuf varints, so the fractional input is simply absent. Every family searched bottoms out at error 1: single constant (4), ceil/round/floor of pow x (a + b*tier) (1), a three-parameter form (1), two-step rounding (NO solution). It is also structurally excluded: within tier 600 Welrod needs a HIGHER multiplier than Soppo despite a SMALLER pow, so no monotone function of (pow, tier) can fit regardless of parameter count. CONSEQUENCE: more dolls and the unmeasured tiers cannot help. Only the client binary can. No code change -- the constants are provably optimal for integer inputs. | **10040** |
| **409** | **OPERATOR CONFIRMED: combat and refitting room agree -- combat-stats workstream CLOSED.** The chain is computed entirely from tables: no per-doll data, no hand-filled table, so the whole roster and any future doll are covered by the same three expressions. ATK base accurate to +/-1 (the pow-rounding floor of P408); MaxHp, ShieldArmor, weapon flat + %, helix, affinity, pattern and covenant are exact. Dispatch out of scope by instruction. Five dolls verified (screenshots + server log where possible) covering helix/no-helix, 4-star/5-star, percentage/no-percentage weapons and tiers 400/600/900 -- every branch of BuildStatMap exercised against real game data. | **10105** |
| **410** | **BUG FIX: a universal key's evolution now follows the KEY, not the doll.** Reported by the operator: evolve a Common Key, move it to another doll, upgrades drop. Cause: TalentKeyClaims.InstanceId packs the DOLL ID into bits 20-51 (needed to route CS_PublicTalentItemLevelUp) and GunEntity.KeyStates was keyed by that doll-scoped id, so the same key on another doll minted a different id and read back 0. Wire id left UNCHANGED; new StateId() clears bits 20-51 leaving high|keyId, stable across dolls. Level-up writes canonical (and drops the legacy copy), State() and KeyPercentBonuses read canonical with a doll-scoped fallback so existing saves migrate, and TransferState() moves the evolution onto the new doll on install. Verified in code: the same key on Groza and Soppo collapses to one slot 0xB0000000000DBC1B, common/expansion stay separate, and routing fields remain recoverable. | **10156** |
| **411** | **BUG FIX second pass -- P410's migration had an id bug and existing saves stayed split.** The DB after the repro showed the key installed on Soppo (1076) while the evolution sat on Groza (1017). TransferState searched for the legacy id with the high half ZEROED (0x000000003F9DBF99) while the save carries 0xB00000003F9DBF99 -- the 0xB0 family marker must be preserved. It now takes the family from the incoming id and matches canonical OR legacy (same key id + same family, any doll). Added HealInstalledKeyStates, run at the top of HandlePublicTalentSkillItems (which fires on login), moving every installed key's state onto the doll that holds it and saving once. Dry-run on the real values: Groza {0xB00000003F9DBF99: 9939041525258} -> Soppo {0xB0000000000DBF99: 9939041525258}, rows attr 30/29/9 all level 10. Wire proof of the symptom: the post-move SC_PublicTalentSkillItems entry carried NO locked field, which is exactly what renders as 3.0% plus two Unknown rows. | **10212** |
| **412** | **BUG FIX third pass -- the uid names the MINTING doll, not the holder.** The DB showed the same key id with DIFFERENT values on two dolls: Groza {..: 7690} (partial, attr 30 only) and Soppo {..: 9939041525258} (full). 12682136551742619545 = 0xB00000003F9DBF99 decodes to gunId 1017 / keyId 901017 ALWAYS -- 901017 is Groza's own Common Key and the client re-sends that id wherever the key is installed. So level-ups routed to Groza while the panel read Soppo; seeing no state, each Evolve restarted from zero and left the partial behind. Fix: state keyed by KEY ID alone (StateId); ResolveHolder routes a level-up to the doll that actually holds the key; StateAcross returns the RICHEST word for that key anywhere on the account and Build uses it for both installed and owned entries, so the damaged save displays correctly with NO migration; level-up trims stale copies from other dolls. StateOn keeps the P410/P411 shapes as fallbacks. P410 assumed the doll id in the wire id was reliable; P411 assumed the family half was the only loss. Neither looked at what the client actually SENDS -- the log had been printing the same uid 1017 for every install all along. | **10283** |
| **413** | **THE ACTUAL BUG: the move reply hard-coded `Locked = 0`.** `HandleGunPublicTalentSkillItemBelong2` (GunHandler.cs:1220) DOES exist and performs the move correctly -- P412's 'no handler' claim came from a grep piped through head -6 that truncated the handler off the list, and compiling caught the duplicate (CS0111). The real defect is one literal in the reply: `Public1 = { ..., Locked = 0 }`, so every move told the client the key had never been evolved and the panel repainted at default regardless of what the database held. Fixed to `Locked = TalentKeyClaims.StateOn(gun, uid)`, and `TransferState(roster, gun, ...)` now runs before the slot is written so the word lands on the doll holding the key (keeping KeyPercentBonuses right in battle too). P412's StateId / StateAcross / StateOn / ResolveHolder all stand. Lesson: a truncated grep result is not an absence. | **10342** |
*Every line number above was recomputed from the headings at Phase 380 (2026-11-02), in code:
nine `06`-era rows had drifted by 4–8 lines and P372 by one. Re-run the same recompute after inserting a chapter —
never hand-edit these numbers.*
