using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using Serilog;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// The Remoulding Pattern (Growth Data): per-doll pattern level, **core id** and the six plugin slots.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **What the client needs to draw the panel.** `Gun.f55 grass_group = { idx, plugin_uids, core_id }` — with no
    /// `grass_group` at all the Overview slot prints "Unlocks after reaching Level 55" on a level-60 doll and the whole
    /// feature reads as level-gated (P376 measured this; the hint is `HintData[398052]` → "Unlocks after reaching
    /// Level 55", a static Growth Data tooltip string, not a level comparison). `idx` is the PATTERN level, not the
    /// doll's combat level.
    /// </para>
    /// <para>
    /// **A plugin is a rolled instance, not a definition.** `GunRemouldingPlugin` is
    /// `{ id (instance uid), stc_id, ACEIFDEGLMH (two rolled ids), gun_id, MDFIDAFPBJN }`, and the two values in
    /// `ACEIFDEGLMH` differ between two copies of the same `stc_id` — the capture below holds `983101` three times with
    /// three different pairs. Filling those two slots with `PluginData`'s definition ids (`f7`/`f8`) is what made every
    /// entry render as **corrupt** in the live panel — those are DEFINITION ids, five digits, not instance ids. A real
    /// instance id is seven digits, `slot · family · 00 · level · 0 · tier`. The set below is a **verbatim capture of a
    /// live retail account** (430 entries, 375 distinct variants, two or three rolls each); `Expand` collapses duplicate
    /// variants and replicates the ones whose rarity matches `FlowerRarity`.
    /// </para>
    /// <para>
    /// **NTR override:** every doll is created at the pattern cap retail's own maxed doll carries (`idx 60`,
    /// `core_level 19` — `steam6` doll 1048), in the same spirit as the affinity cap. Retail starts at `idx 0` with no
    /// Growth Data at all.
    /// </para>
    /// </remarks>
    public static class RemouldingDefaults
    {
        /// <summary>Pattern level every doll carries. Retail's maxed doll (steam6, 1048) is `idx 60`.</summary>
        public const uint PatternLevel = 60;

        /// <summary>Core level every doll carries. Retail's maxed doll carries `core_level 19`.</summary>
        public const uint CoreLevel = 19;

        /// <summary>The Imagoform tiers in panel order — the six plant stages of `MasterEntryData`.</summary>
        public static readonly string[] ImagoTiers = ["Embryo", "Seedling", "Sprout", "Shoot", "Bud", "Blossom"];

        /// <summary>
        /// The doll's Imagoform **core id** — the `CoreData` row that carries her six pattern entries.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **`grass_group.f3` is a core id, not a level (P485).** Retail's maxed doll `1048` carries `f55.f3 = 19`, and
        /// `CoreData[19]` is *"Vanguard Core - Qiuhua"* — gun 1048 **is** Qiuhua. This server copied that single value onto
        /// every doll, so every Imagoform claimed Qiuhua's core and Qiuhua's six entries. The client resolves the core
        /// straight from this field, which is how the bug surfaced: a Qiongjiu battle tooltip read
        /// *"Vanguard Core - Qiuhua"*.
        /// </para>
        /// <para>
        /// `CoreData` has one row per doll, and its `f9…f14` **are** the six Master Entries — so the entries were never
        /// per-account state at all (P482's "no source" was wrong). The row is matched to the doll by the icon tail
        /// (`RemouldingPattern_Core_&lt;Type&gt;_&lt;Doll&gt;.png`) against `GunData.en_name` (`QiongjiuSSR`): 61 of 61
        /// dolls present in this build's `GunData` match exactly, and the cores whose dolls are not in the table stay
        /// unmatched.
        /// </para>
        /// </remarks>
        public static uint CoreForDoll(ITableService tables, uint gunId) =>
            CoreMap(tables).TryGetValue(gunId, out uint core) ? core : 0;

        /// <summary>The six `MasterEntryData` ids a core carries, in tier order.</summary>
        public static uint[] CoreEntries(ITableService tables, uint coreId)
        {
            CoreData? core = tables.GetTable<CoreData>().FirstOrDefault(row => row.Id == coreId);

            return core is null
                ? []
                : [core.JOMBLOKOHIH, core.JFCHDKJCHCD, core.PACICGIMOEG, core.GOLNGDAPPPO, core.IOLFLPDLCDN, core.CPPNJPACFAJ];
        }

        /// <summary>
        /// Builds the doll → core map at start-up so its resolution log appears before any login (P489).
        /// </summary>
        public static void WarmUp(ITableService tables) => _ = CoreMap(tables);

        /// <summary>
        /// Doll → core id, built once from `CoreData`'s icons and `GunData`'s English names.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **The two tables spell some dolls differently**, so resolution is exact-first and every gap is logged:
        /// (1) normalise both sides to lowercase alphanumerics; (2) try the raw English name and the name with one
        /// trailing rarity token removed — **longest token first, one token at a time**, because `EndsWith("SSR")`
        /// matches `"NemesisSR"` (it ends `sSR`) and a 3-char strip ate the doll's last letter, which is exactly how
        /// Nemesis and Makiatto kept Qiuhua's core; (3) map the known romanisation drifts through `CoreAliases`.
        /// </para>
        /// <para>
        /// Anything still unresolved is logged by name instead of silently keeping whatever id was on the row. Fuzzy
        /// matching was considered and rejected: Levenshtein scores `macqiato`/`makiatto` at 0.50 while scoring
        /// unrelated pairs higher, so a threshold cannot separate them safely.
        /// </para>
        /// </remarks>
        private static Dictionary<uint, uint> CoreMap(ITableService tables)
        {
            if (coresByDoll is not null) return coresByDoll;

            Dictionary<string, uint> byIconKey = [];

            foreach (CoreData core in tables.GetTable<CoreData>())
            {
                string icon = core.LDHLHGMFEOF;
                if (string.IsNullOrEmpty(icon)) continue;

                string file = icon[(icon.LastIndexOf('/') + 1)..];

                if (!file.StartsWith("RemouldingPattern_Core_", StringComparison.OrdinalIgnoreCase)) continue;
                if (!file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;

                string tail = file["RemouldingPattern_Core_".Length..^4];
                int split = tail.IndexOf('_');

                if (split < 0) continue;

                byIconKey[Normalise(tail[(split + 1)..])] = core.Id;
            }

            Dictionary<uint, uint> map = [];
            List<string> aliased = [];
            List<string> unresolved = [];

            foreach (GunData gun in tables.GetTable<GunData>())
            {
                if (string.IsNullOrEmpty(gun.EnName)) continue;

                string[] keys = Candidates(gun.EnName);
                uint? coreId = null;

                foreach (string candidate in keys)
                {
                    if (!byIconKey.TryGetValue(candidate, out uint exact)) continue;

                    coreId = exact;
                    break;
                }

                if (coreId is null)
                {
                    foreach (string candidate in keys)
                    {
                        if (!CoreAliases.TryGetValue(candidate, out string? alias)) continue;
                        if (!byIconKey.TryGetValue(alias, out uint aliasedCore)) continue;

                        coreId = aliasedCore;
                        aliased.Add($"gun {gun.Id} '{gun.EnName}' -> core {aliasedCore} ('{alias}')");
                        break;
                    }
                }

                if (coreId is { } resolved) map[gun.Id] = resolved;
                else unresolved.Add($"gun {gun.Id} '{gun.EnName}'");
            }

            coresByDoll = map;

            Log.Information("RemouldingDefaults: {Resolved}/{Total} dolls matched to a CoreData row",
                map.Count, tables.GetTable<GunData>().Count(row => !string.IsNullOrEmpty(row.EnName)));

            foreach (string line in aliased) Log.Information("RemouldingDefaults: alias core match — {Line}", line);
            foreach (string line in unresolved) Log.Warning("RemouldingDefaults: NO core match — {Line}", line);

            return map;
        }

        /// <summary>
        /// `GunData.en_name` → `CoreData` icon key, for dolls the two tables spell differently (P489).
        /// </summary>
        /// <remarks>
        /// Each entry is the same doll under two romanisations — the left side is the gun table's `en_name` with its
        /// rarity token stripped, the right side is the tail of `CoreData`'s icon. `CharolicSR` and `BiyocaSSR` are
        /// deliberately absent: neither has a phonetically defensible counterpart (`krolik` / `belka`) and guessing
        /// would attach a whole stat block to the wrong doll. They log as `NO core match` instead.
        /// </remarks>
        private static readonly Dictionary<string, string> CoreAliases = new(StringComparer.Ordinal)
        {
            ["macqiato"] = "makiatto",
            ["clukay"] = "klukai",
            ["mishty"] = "mechty",
            ["dusevnyj"] = "dushevnaya",
        };

        /// <summary>Lowercase alphanumerics only — the form both tables are compared in.</summary>
        private static string Normalise(string value) =>
            new([.. value.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

        /// <summary>
        /// A doll's English name as candidate map keys: the raw name first, then with **one** trailing rarity token
        /// removed (longest first). One token at a time so `"NemesisSR"` cannot lose its final `s` to the `SSR` test.
        /// </summary>
        private static string[] Candidates(string enName)
        {
            List<string> keys = [Normalise(enName)];

            foreach (string token in (string[])["SSR", "SR", "R"])
            {
                if (!enName.EndsWith(token, StringComparison.OrdinalIgnoreCase)) continue;

                string stripped = Normalise(enName[..^token.Length]);

                if (stripped.Length > 0 && !keys.Contains(stripped)) keys.Add(stripped);
            }

            return [.. keys];
        }

        private static Dictionary<uint, uint>? coresByDoll;

        /// <summary>Slot count in `grass_group.plugin_uids` (the panel draws six).</summary>
        public const int Slots = 6;

        /// <summary>
        /// The account's Growth Data inventory, captured from a retail session: instance uid, `stc_id`, and the two
        /// rolled ids the client resolves the plugin's stats from.
        /// </summary>
        /// <summary>
        /// The account's Growth Data instances, captured from a live retail account (2026-11-02).
        /// </summary>
        /// <remarks>
        /// <para>
        /// 430 entries arrived in nine 50-entry pages and are held here deduplicated by (stc id, rolls) — 375 distinct
        /// variants. **A plugin can roll two OR three stats**: 220 of retail's 430 carry a third roll, which the older 98x
        /// capture never showed, so the roll list is variable length and has to stay that way.
        /// </para>
        /// <para>
        /// `Rarity` is `ItemData.f9` for the same id — 3, 4 or 5 — recorded at capture time so the tier filter needs no
        /// table lookup and cannot drift from the data.
        /// </para>
        /// </remarks>
        /// <summary>
        /// The account's Growth Data instances, captured from a live retail account (2026-11-02).
        /// </summary>
        /// <remarks>
        /// <para>
        /// 430 entries arrived in nine 50-entry pages and are held here deduplicated by (stc id, rolls) — 375 distinct
        /// variants. **A plugin can roll two OR three stats**: 220 of retail's 430 carry a third roll, so the roll list is
        /// variable length and has to stay that way.
        /// </para>
        /// <para>
        /// `Star` is **`PluginData.f5`**, the number the store room prints on the tile — measured, not assumed: a ★3
        /// `984102` printed "3" while retail's γ printed "5". It is NOT `ItemData.f9`: that field says 4 for every `984xxx`,
        /// which is what made a ★3 set look like a ★4 import. Within one family the suffix decides — `984101` is ★4,
        /// `984102` is ★3.
        /// </para>
        /// </remarks>
        /// <summary>
        /// The account's Growth Data instances, captured from a live retail account (2026-11-02).
        /// </summary>
        /// <remarks>
        /// <para>
        /// 430 entries arrived in nine 50-entry pages; 375 distinct variants survive deduplication by (stc id, rolls).
        /// **A plugin can roll two OR three stats**, so the roll list is variable length and has to stay that way.
        /// </para>
        /// <para>
        /// `Star` is measured, not assumed. The number the store room prints on a tile is the **total stat level of one
        /// attribute**, not a rarity: the roll id's second digit is the attribute and its last digit is the level. Proven
        /// on five live tiles — Lv.3+Lv.3 same attribute printed "6", Lv.2+Lv.2 printed "4", and Lv.2 blue + Lv.1+Lv.1 red
        /// printed "2 · 2". `ItemData.f9` and `PluginData.f5` were both falsified by that reading.
        /// </para>
        /// </remarks>
        private static readonly (ulong Id, uint StcId, int Star, uint[] Rolls)[] Captured =
        [
            (1876426870063378486UL, 985201u, 6, [1200103u, 2200802u, 2200901u]),
            (1849869164370472978UL, 985101u, 6, [1100103u, 2100703u]),
            (1862134446891741189UL, 985302u, 4, [1300103u, 2300201u, 2201001u]),
            (1845080780957560841UL, 985202u, 3, [1200203u, 2400502u]),
            (1877140156567269376UL, 995126u, 6, [1400103u, 2400403u]),
            (1878629173547773954UL, 985302u, 3, [1300403u, 2200102u]),
            (1871347033426636800UL, 985302u, 4, [1300303u, 2300301u, 2100901u]),
            (1853968167472214017UL, 985302u, 3, [1300203u, 2200302u]),
            (1866453453599944704UL, 985202u, 3, [1200303u, 2400502u]),
            (1865116752161026048UL, 985402u, 4, [1400103u, 2100201u, 2400901u]),
            (1870987145640947712UL, 985202u, 3, [1200403u, 2400701u, 2300901u]),
            (1846060627290763264UL, 985202u, 4, [1200303u, 2300301u, 2201001u]),
            (1874276324241059840UL, 985202u, 3, [1200203u, 2300701u, 2101101u]),
            (1874093861552271361UL, 985302u, 3, [1300403u, 2100501u, 2201101u]),
            (1848241794207199232UL, 995102u, 6, [1400103u, 2400503u]),
            (1867907179992854537UL, 985202u, 4, [1200103u, 2300201u, 2201101u]),
            (1869553683722678338UL, 985402u, 3, [1400103u, 2200501u, 2301101u]),
            (1878629167028776960UL, 995130u, 6, [1300403u, 2300403u]),
            (1853966350780739589UL, 984401u, 2, [1400302u, 2200702u]),
            (1846175722172854272UL, 995136u, 6, [1400303u, 2400202u, 2400901u]),
            (1874093861552271362UL, 985202u, 3, [1200403u, 2300401u, 2401101u]),
            (1878343388033462327UL, 985102u, 5, [1100103u, 2100101u, 2101101u]),
            (1878343575698157574UL, 985301u, 3, [1300403u, 2100103u]),
            (1843647361939681297UL, 984301u, 4, [1300202u, 2300502u]),
            (1868276696577224745UL, 985402u, 5, [1400103u, 2400502u]),
            (1848616230984888320UL, 995105u, 4, [1200403u, 2400702u, 2201001u]),
            (1853965451539787822UL, 985101u, 3, [1100203u, 2200302u, 2401101u]),
            (1878701840712871957UL, 985401u, 3, [1400403u, 2200803u]),
            (1841631529137090561UL, 985202u, 3, [1200403u, 2100302u]),
            (1864030042919546885UL, 985301u, 3, [1300303u, 2200403u]),
            (1849688974352723968UL, 985402u, 5, [1400103u, 2400302u]),
            (1866458068946006058UL, 985402u, 4, [1400303u, 2400401u, 2100901u]),
            (1853870542105358336UL, 995145u, 6, [1200303u, 2200602u, 2201001u]),
            (1874093861552271360UL, 985302u, 4, [1300103u, 2100101u, 2300901u]),
            (1837476031678656513UL, 985302u, 3, [1300103u, 2100202u]),
            (1873529178594226176UL, 985202u, 5, [1200103u, 2200502u]),
            (1849252024098500608UL, 985402u, 3, [1400403u, 2200701u, 2101001u]),
            (1872980430834118656UL, 985302u, 5, [1300103u, 2300401u, 2301001u]),
            (1871380842398363648UL, 985102u, 4, [1100303u, 2400101u, 2101101u]),
            (1846175746660249600UL, 985302u, 5, [1300203u, 2300301u, 2301101u]),
            (1876427054347464705UL, 985302u, 5, [1300103u, 2300702u]),
            (1846175247353524230UL, 984402u, 2, [1400102u, 2300101u]),
            (1846989998020112384UL, 984102u, 2, [1100402u, 2200301u]),
            (1865006934581588002UL, 995140u, 6, [1300303u, 2300202u, 2300901u]),
            (1875270542507913217UL, 9951103u, 6, [1400303u, 2400802u, 2400901u]),
            (1843646345081008174UL, 985101u, 3, [1100303u, 2300402u, 2401101u]),
            (1874976928466743309UL, 985201u, 3, [1200403u, 2400603u]),
            (1878796103257698306UL, 985402u, 3, [1400403u, 2200402u]),
            (1845820507642933274UL, 985202u, 3, [1200103u, 2400702u]),
            (1870174398287196160UL, 985102u, 4, [1100303u, 2100101u, 2300901u]),
            (1846175746660249602UL, 985302u, 3, [1300203u, 2200202u]),
            (1862134506962563072UL, 9951104u, 4, [1200103u, 2400702u, 2201001u]),
            (1870264222099714048UL, 985301u, 3, [1300203u, 2400402u, 2201001u]),
            (1872283037472927744UL, 985202u, 3, [1200303u, 2100801u, 2300901u]),
            (1849351415841959936UL, 985202u, 5, [1200403u, 2200402u]),
            (1866347239425716226UL, 985201u, 3, [1200203u, 2100303u]),
            (1869557208141803524UL, 985402u, 3, [1400403u, 2100502u]),
            (1863854884365807616UL, 985202u, 5, [1200103u, 2200702u]),
            (1846990847197851648UL, 995134u, 6, [1400103u, 2400303u]),
            (1870188521793269850UL, 985202u, 5, [1200103u, 2200201u, 2201101u]),
            (1871437322417877022UL, 985201u, 3, [1200103u, 2400603u]),
            (1862134446891741188UL, 985202u, 3, [1200103u, 2100602u]),
            (1839365696338800640UL, 985402u, 4, [1400403u, 2100501u, 2401001u]),
            (1844175147004604419UL, 985401u, 3, [1400303u, 2100103u]),
            (1877245885660803072UL, 985102u, 4, [1100203u, 2100801u, 2301001u]),
            (1862134446891741185UL, 985302u, 4, [1300103u, 2300201u, 2100901u]),
            (1875269523958935557UL, 985202u, 4, [1200203u, 2200701u, 2401001u]),
            (1855868594963886088UL, 985202u, 3, [1200403u, 2400102u]),
            (1878701818774564881UL, 985302u, 3, [1300403u, 2100302u]),
            (1841631529137090560UL, 985402u, 4, [1400403u, 2400701u, 2301001u]),
            (1866391027141586946UL, 985302u, 5, [1300103u, 2300502u]),
            (1847700060402364416UL, 995135u, 6, [1200403u, 2200103u]),
            (1845451844658147328UL, 985302u, 3, [1300403u, 2200602u]),
            (1867199045374586882UL, 995142u, 6, [1400103u, 2400103u]),
            (1844175484075651074UL, 985202u, 3, [1200403u, 2400202u]),
            (1845070460099768321UL, 985402u, 5, [1400403u, 2400301u, 2401001u]),
            (1864030234453487619UL, 985102u, 3, [1100203u, 2400402u]),
            (1868903262803996673UL, 995122u, 6, [1300203u, 2300703u]),
            (1843009594342780928UL, 985102u, 3, [1100203u, 2400702u]),
            (1876427054347464704UL, 985102u, 3, [1100203u, 2400102u]),
            (1874543128618217481UL, 985302u, 3, [1300203u, 2400601u, 2100901u]),
            (1855868002673635363UL, 984102u, 2, [1100302u, 2400201u]),
            (1853966147958878221UL, 984301u, 2, [1300402u, 2400801u, 2400901u]),
            (1845820507642933277UL, 984402u, 3, [1400102u, 2400101u]),
            (1852065175316738050UL, 985302u, 3, [1300303u, 2200602u]),
            (1870733344000454656UL, 985202u, 3, [1200203u, 2300402u]),
            (1877140201343561730UL, 985402u, 4, [1400203u, 2400301u, 2100901u]),
            (1878700996773818385UL, 985402u, 3, [1400403u, 2300301u, 2200901u]),
            (1868277139856437251UL, 985302u, 4, [1300303u, 2200401u, 2300901u]),
            (1864936044724498432UL, 985102u, 3, [1100303u, 2200202u]),
            (1848614758050181123UL, 985402u, 4, [1400403u, 2400101u, 2201001u]),
            (1863311081916608512UL, 985102u, 3, [1100103u, 2400202u]),
            (1870188434613612561UL, 985102u, 5, [1100303u, 2100702u]),
            (1849072355390795776UL, 985102u, 5, [1100303u, 2100801u, 2101101u]),
            (1873440657031311388UL, 985401u, 4, [1400303u, 2200202u, 2401101u]),
            (1869555555480121425UL, 985102u, 3, [1100103u, 2400802u]),
            (1864030304325349378UL, 985202u, 3, [1200303u, 2400801u, 2301101u]),
            (1845074618779447298UL, 985302u, 3, [1300403u, 2100102u]),
            (1863310033636306944UL, 985202u, 3, [1200403u, 2400601u, 2101101u]),
            (1846987435398934536UL, 985102u, 3, [1100103u, 2300102u]),
            (1864500290737156096UL, 985402u, 3, [1400303u, 2200702u]),
            (1871438112702345218UL, 985402u, 3, [1400203u, 2200102u]),
            (1870554410827919395UL, 985102u, 4, [1100403u, 2200701u, 2100901u]),
            (1849868217852375072UL, 984201u, 2, [1200102u, 2100602u]),
            (1847629869067808822UL, 985302u, 4, [1300303u, 2400501u, 2301001u]),
            (1871345007773888512UL, 985402u, 5, [1400303u, 2400402u]),
            (1865368336487952419UL, 985401u, 4, [1400103u, 2200202u, 2401001u]),
            (1869557128681762820UL, 985302u, 3, [1300103u, 2200101u, 2101101u]),
            (1872921675259981824UL, 985202u, 3, [1200103u, 2300802u]),
            (1852065099447021570UL, 985202u, 3, [1200203u, 2100601u, 2100901u]),
            (1853968167472214018UL, 985302u, 5, [1300403u, 2300702u]),
            (1842639846405845003UL, 983401u, 1, [1400301u, 2300101u]),
            (1867908087586762752UL, 985102u, 4, [1100103u, 2300201u, 2101101u]),
            (1865377042327941171UL, 985102u, 3, [1100103u, 2300401u, 2200901u]),
            (1848614758050181173UL, 985302u, 4, [1300103u, 2300501u, 2100901u]),
            (1846990796325138448UL, 985402u, 5, [1400303u, 2400202u]),
            (1870993298460520448UL, 985302u, 4, [1300403u, 2300201u, 2101101u]),
            (1850765101362065408UL, 985302u, 5, [1300403u, 2300802u]),
            (1870188580425445378UL, 995118u, 6, [1400103u, 2400603u]),
            (1837476031678656512UL, 985102u, 5, [1100303u, 2100202u]),
            (1868991925221076994UL, 985102u, 3, [1100303u, 2200802u]),
            (1874093822289391669UL, 985202u, 3, [1200203u, 2100702u]),
            (1843894893675556864UL, 985202u, 3, [1200303u, 2400301u, 2301101u]),
            (1875091577466007552UL, 985102u, 3, [1100403u, 2400301u, 2301101u]),
            (1865576110055501824UL, 985402u, 4, [1400303u, 2400301u, 2201001u]),
            (1873441190562508838UL, 985302u, 3, [1300303u, 2100801u, 2101001u]),
            (1873972137616748544UL, 985202u, 5, [1200203u, 2200802u]),
            (1848251732077850628UL, 985402u, 3, [1400203u, 2200502u]),
            (1864668479584481280UL, 985402u, 3, [1400103u, 2300701u, 2300901u]),
            (1878343388033462316UL, 985302u, 3, [1300403u, 2400301u, 2101001u]),
            (1875178319212720168UL, 985302u, 3, [1300103u, 2400702u]),
            (1852065147624894464UL, 995146u, 6, [1300103u, 2300203u]),
            (1842910555394813952UL, 985402u, 5, [1400403u, 2400301u, 2400901u]),
            (1878040882985316352UL, 985402u, 4, [1400403u, 2400401u, 2101101u]),
            (1852064474877407287UL, 985401u, 5, [1400203u, 2400302u, 2301001u]),
            (1876442205828165670UL, 985402u, 5, [1400103u, 2400402u]),
            (1867908087586762754UL, 985102u, 3, [1100203u, 2300801u, 2300901u]),
            (1845715027145797632UL, 985302u, 3, [1300303u, 2400602u]),
            (1848240329642225712UL, 984202u, 2, [1200302u, 2300101u]),
            (1847699456728772608UL, 985202u, 3, [1200203u, 2300302u]),
            (1865004167194488834UL, 985302u, 5, [1300403u, 2300501u, 2301101u]),
            (1872921675259981826UL, 985302u, 3, [1300103u, 2200502u]),
            (1866458577935282176UL, 985202u, 3, [1200103u, 2300302u]),
            (1871438141416550400UL, 985302u, 4, [1300203u, 2300701u, 2201001u]),
            (1863309386516017163UL, 985201u, 3, [1200303u, 2400603u]),
            (1844175147004604469UL, 984201u, 4, [1200102u, 2200602u]),
            (1874524715484196895UL, 985301u, 3, [1300203u, 2400102u, 2101101u]),
            (1850346866511720448UL, 985402u, 3, [1400103u, 2100401u, 2301101u]),
            (1852065175316738049UL, 985302u, 4, [1300103u, 2300501u, 2400901u]),
            (1876981784708657153UL, 985202u, 3, [1200303u, 2300601u, 2101001u]),
            (1873441234245136386UL, 995137u, 6, [1200203u, 2200402u, 2200901u]),
            (1845081106571866112UL, 985302u, 3, [1300303u, 2200601u, 2401001u]),
            (1870993298460520450UL, 985302u, 3, [1300203u, 2100801u, 2101101u]),
            (1850765101362065412UL, 985202u, 5, [1200303u, 2200801u, 2200901u]),
            (1843648404739076099UL, 985202u, 3, [1200203u, 2300801u, 2100901u]),
            (1852064474877407278UL, 984101u, 2, [1100302u, 2400801u, 2401001u]),
            (1878225083781099520UL, 985302u, 3, [1300403u, 2200402u]),
            (1869629176765493248UL, 995129u, 6, [1200103u, 2200102u, 2201001u]),
            (1864029769174102016UL, 985102u, 4, [1100103u, 2300401u, 2100901u]),
            (1868903949530050580UL, 985201u, 3, [1200303u, 2100302u, 2101001u]),
            (1872091915884703745UL, 995103u, 6, [1200103u, 2200103u]),
            (1877140201343561731UL, 985202u, 3, [1200403u, 2400701u, 2401101u]),
            (1870993215251820566UL, 985302u, 3, [1300303u, 2200802u]),
            (1872921102033891330UL, 985301u, 3, [1300303u, 2100402u, 2100901u]),
            (1877140117451190298UL, 985102u, 5, [1100103u, 2100202u]),
            (1875322856221454336UL, 985402u, 3, [1400103u, 2300802u]),
            (1873441305431912452UL, 985302u, 3, [1300203u, 2400101u, 2101101u]),
            (1866391027141586944UL, 985202u, 3, [1200303u, 2300101u, 2101001u]),
            (1875270558711558146UL, 985202u, 3, [1200103u, 2100502u]),
            (1847699456728772642UL, 984302u, 3, [1300102u, 2300201u]),
            (1872920611702976549UL, 985402u, 3, [1400103u, 2100802u]),
            (1843648404739076096UL, 985202u, 4, [1200203u, 2200501u, 2301001u]),
            (1850765157482901504UL, 995138u, 6, [1300103u, 2300303u]),
            (1878700996773818403UL, 985302u, 4, [1300403u, 2100701u, 2300901u]),
            (1865004167194488891UL, 985301u, 5, [1300303u, 2300702u, 2201001u]),
            (1850765101362065410UL, 985302u, 3, [1300103u, 2100501u, 2101101u]),
            (1844798503899901952UL, 985302u, 3, [1300103u, 2100502u]),
            (1844175484075651073UL, 985202u, 3, [1200403u, 2100502u]),
            (1852065175316738048UL, 985402u, 3, [1400203u, 2100101u, 2201001u]),
            (1848240329642225710UL, 985302u, 4, [1300303u, 2100201u, 2301001u]),
            (1843647361939681289UL, 985101u, 3, [1100203u, 2300102u, 2401101u]),
            (1876426945561899010UL, 9951107u, 6, [1300403u, 2300702u, 2300901u]),
            (1845820507642933283UL, 985302u, 4, [1300203u, 2400301u, 2300901u]),
            (1871438095629430784UL, 995104u, 6, [1400203u, 2400402u, 2401101u]),
            (1866458349007024132UL, 985202u, 3, [1200403u, 2300502u]),
            (1866348764923441157UL, 985301u, 3, [1300103u, 2100702u, 2400901u]),
            (1868277695716012060UL, 985301u, 4, [1300303u, 2400502u, 2301001u]),
            (1866010025904844800UL, 985402u, 3, [1400303u, 2100601u, 2101101u]),
            (1862134446891741184UL, 985402u, 3, [1400303u, 2100202u]),
            (1863854884365807617UL, 985202u, 3, [1200403u, 2100201u, 2400901u]),
            (1842638148684754967UL, 985402u, 3, [1400203u, 2300702u]),
            (1876505070587097088UL, 985102u, 3, [1100403u, 2300502u]),
            (1866458507138576384UL, 995141u, 6, [1100103u, 2100702u, 2101001u]),
            (1846991025984253952UL, 985202u, 3, [1200103u, 2400801u, 2301101u]),
            (1850451087538008064UL, 985402u, 3, [1400103u, 2100301u, 2100901u]),
            (1866388571793928192UL, 985302u, 3, [1300303u, 2200301u, 2200901u]),
            (1865116752161026050UL, 985102u, 3, [1100203u, 2300602u]),
            (1865830382682779648UL, 985102u, 5, [1100203u, 2100302u]),
            (1871437984492957745UL, 985402u, 5, [1400403u, 2400801u, 2400901u]),
            (1870188434613612608UL, 985101u, 4, [1100303u, 2300402u, 2101101u]),
            (1846790042976006144UL, 985402u, 3, [1400403u, 2100201u, 2301001u]),
            (1870188649007558656UL, 985102u, 3, [1100203u, 2400802u]),
            (1850765101362065411UL, 985402u, 3, [1400203u, 2100802u]),
            (1846991025985302529UL, 985402u, 4, [1400403u, 2400101u, 2301101u]),
            (1878629173547773953UL, 985102u, 3, [1100103u, 2400302u]),
            (1875270558711558145UL, 985202u, 4, [1200203u, 2400301u, 2201001u]),
            (1876981784708657152UL, 985302u, 3, [1300403u, 2100802u]),
            (1871438112702345217UL, 985102u, 5, [1100403u, 2100602u]),
            (1872160437524508672UL, 985302u, 3, [1300103u, 2200302u]),
            (1868276696577224723UL, 985302u, 3, [1300203u, 2400401u, 2200901u]),
            (1866458577935282177UL, 985102u, 4, [1100303u, 2400801u, 2101101u]),
            (1877140201343561729UL, 985402u, 3, [1400403u, 2300601u, 2301001u]),
            (1852064931871993856UL, 985402u, 4, [1400303u, 2400701u, 2201101u]),
            (1852064931871993904UL, 984401u, 2, [1400102u, 2200201u, 2101101u]),
            (1845910142493667329UL, 985202u, 3, [1200103u, 2100402u]),
            (1845522809344765952UL, 984202u, 2, [1200102u, 2400601u]),
            (1865116596533473280UL, 985302u, 3, [1300203u, 2200802u]),
            (1876064315378774016UL, 985102u, 4, [1100303u, 2100801u, 2401001u]),
            (1866458577935282178UL, 985302u, 5, [1300403u, 2300301u, 2300901u]),
            (1876879022922674199UL, 985202u, 3, [1200403u, 2300401u, 2301001u]),
            (1863310476563197952UL, 985202u, 3, [1200403u, 2100201u, 2300901u]),
            (1872160437524508673UL, 985202u, 4, [1200203u, 2300701u, 2200901u]),
            (1843648241912000525UL, 985202u, 5, [1200403u, 2200602u]),
            (1855868002673635366UL, 985202u, 3, [1200103u, 2400601u, 2101101u]),
            (1849868217853423622UL, 985302u, 4, [1300203u, 2100601u, 2300901u]),
            (1875178774239129618UL, 985102u, 4, [1100203u, 2300101u, 2101101u]),
            (1867908087586762755UL, 985402u, 4, [1400103u, 2200101u, 2400901u]),
            (1877617578521669632UL, 985202u, 3, [1200303u, 2300501u, 2401001u]),
            (1843218374942797824UL, 984402u, 3, [1400302u, 2400301u]),
            (1845821146889465883UL, 985302u, 5, [1300403u, 2300302u]),
            (1848241678589112332UL, 985302u, 3, [1300303u, 2100402u]),
            (1839365696338800641UL, 985102u, 3, [1100203u, 2200101u, 2401001u]),
            (1843648404739076097UL, 985202u, 5, [1200303u, 2200102u]),
            (1869555555480121344UL, 985401u, 3, [1400203u, 2200402u, 2100901u]),
            (1870992668174069801UL, 985101u, 6, [1100203u, 2100603u]),
            (1853966350780739591UL, 985302u, 4, [1300303u, 2200601u, 2301101u]),
            (1846175247353524229UL, 985102u, 3, [1100103u, 2300502u]),
            (1845070460099768320UL, 985402u, 5, [1400303u, 2400502u]),
            (1873799891389526016UL, 985202u, 3, [1200303u, 2100501u, 2301101u]),
            (1848969409379446784UL, 985302u, 4, [1300103u, 2300501u, 2200901u]),
            (1877419766996545536UL, 985402u, 3, [1400403u, 2200601u, 2201001u]),
            (1849245775601610767UL, 985101u, 3, [1100403u, 2300802u, 2301001u]),
            (1872160437524508674UL, 985202u, 3, [1200203u, 2300401u, 2301101u]),
            (1864030304325349377UL, 985202u, 3, [1200303u, 2300301u, 2401101u]),
            (1870897596437901313UL, 985301u, 3, [1300403u, 2100303u]),
            (1875270500877348893UL, 985102u, 3, [1100103u, 2300801u, 2400901u]),
            (1846989998020112413UL, 985401u, 5, [1400203u, 2400402u, 2201001u]),
            (1868277819259236354UL, 985202u, 4, [1200103u, 2400101u, 2200901u]),
            (1867196294541357074UL, 985301u, 3, [1300203u, 2100103u]),
            (1848611895734448128UL, 985202u, 3, [1200403u, 2300102u]),
            (1848241678589112325UL, 984101u, 3, [1100102u, 2300101u, 2100901u]),
            (1848969409379446787UL, 985202u, 3, [1200303u, 2400801u, 2400901u]),
            (1867199006598246400UL, 985302u, 3, [1300403u, 2400801u, 2400901u]),
            (1870993189794492452UL, 985202u, 4, [1200403u, 2100401u, 2201001u]),
            (1845821146889465893UL, 984401u, 2, [1400102u, 2100702u]),
            (1875270059670122506UL, 985101u, 3, [1100303u, 2400803u]),
            (1869557208141803523UL, 985202u, 4, [1200103u, 2200801u, 2401001u]),
            (1867196294541357082UL, 985402u, 3, [1400403u, 2100601u, 2201101u]),
            (1867904757550559232UL, 985202u, 5, [1200303u, 2200502u]),
            (1872920611702976550UL, 985402u, 3, [1400403u, 2100702u]),
            (1844175484075651072UL, 985102u, 5, [1100103u, 2100501u, 2100901u]),
            (1867197075681193997UL, 985102u, 3, [1100103u, 2200701u, 2301101u]),
            (1850765101362065413UL, 985302u, 4, [1300103u, 2300101u, 2101101u]),
            (1844621296345821184UL, 984102u, 2, [1100102u, 2400601u]),
            (1872348673174679614UL, 985102u, 3, [1100303u, 2400601u, 2200901u]),
            (1872349012451930114UL, 985402u, 3, [1400203u, 2100201u, 2301001u]),
            (1842638148684755015UL, 984202u, 2, [1200102u, 2100801u]),
            (1866347239425716258UL, 985302u, 3, [1300403u, 2100602u]),
            (1846991025985302530UL, 985402u, 3, [1400303u, 2300102u]),
            (1853966147958878213UL, 985202u, 5, [1200203u, 2200401u, 2200901u]),
            (1856124682172903424UL, 985402u, 4, [1400303u, 2400201u, 2300901u]),
            (1842639846405845016UL, 984401u, 4, [1400102u, 2400502u]),
            (1847700014516678658UL, 985201u, 6, [1200103u, 2200303u]),
            (1878768143654989824UL, 985102u, 5, [1100403u, 2100102u]),
            (1853960804325404672UL, 985402u, 3, [1400403u, 2300201u, 2301101u]),
            (1835564693279748096UL, 985402u, 3, [1400403u, 2100201u, 2300901u]),
            (1872348673174679579UL, 985302u, 3, [1300103u, 2100301u, 2400901u]),
            (1845910142493667328UL, 985202u, 3, [1200303u, 2300401u, 2100901u]),
            (1873909983102382104UL, 985302u, 5, [1300203u, 2300402u]),
            (1835459741829050368UL, 985402u, 4, [1400203u, 2100501u, 2401101u]),
            (1868277819259236353UL, 985102u, 3, [1100303u, 2400502u]),
            (1865830382682779649UL, 985302u, 4, [1300303u, 2400401u, 2301001u]),
            (1875191318081187840UL, 985302u, 4, [1300303u, 2100701u, 2301101u]),
            (1842639907075403776UL, 985402u, 4, [1400303u, 2100101u, 2400901u]),
            (1868905757596987392UL, 985202u, 3, [1200103u, 2300601u, 2101101u]),
            (1863309922012246043UL, 985202u, 3, [1200303u, 2300801u, 2400901u]),
            (1855858132184477696UL, 984402u, 3, [1400102u, 2400201u]),
            (1848241678589112331UL, 985202u, 4, [1200103u, 2400701u, 2201001u]),
            (1855603238688010241UL, 985202u, 3, [1200103u, 2100501u, 2301001u]),
            (1878796103257698304UL, 985302u, 3, [1300303u, 2200502u]),
            (1862134446891741187UL, 985302u, 3, [1300103u, 2100101u, 2201101u]),
            (1867903821831745582UL, 985301u, 6, [1300103u, 2300103u]),
            (1863310033636306945UL, 985402u, 5, [1400203u, 2400201u, 2401001u]),
            (1868905693553111065UL, 985202u, 3, [1200303u, 2400501u, 2300901u]),
            (1872914318394142720UL, 985302u, 4, [1300403u, 2400601u, 2301001u]),
            (1873705288141385728UL, 985202u, 3, [1200203u, 2300601u, 2300901u]),
            (1869557208141803521UL, 985302u, 4, [1300403u, 2300501u, 2201101u]),
            (1847700014516678659UL, 985402u, 3, [1400203u, 2200402u]),
            (1877136383989002285UL, 985401u, 3, [1400103u, 2200803u]),
            (1842638148684755013UL, 984202u, 2, [1200102u, 2400701u]),
            (1862134446891741186UL, 985302u, 3, [1300103u, 2100402u]),
            (1846991025984253953UL, 985102u, 3, [1100103u, 2200801u, 2301001u]),
            (1846175746660249601UL, 985302u, 3, [1300103u, 2100401u, 2101001u]),
            (1872921675259981825UL, 985202u, 3, [1200303u, 2300201u, 2301001u]),
            (1845633426266271744UL, 985202u, 4, [1200303u, 2300301u, 2200901u]),
            (1865753497814708224UL, 985402u, 3, [1400103u, 2200202u]),
            (1846987435398934535UL, 985102u, 3, [1100303u, 2400802u]),
            (1877140201343561728UL, 985102u, 5, [1100203u, 2100602u]),
            (1871437322417877030UL, 985302u, 5, [1300203u, 2300801u, 2300901u]),
            (1848969409379446785UL, 985202u, 4, [1200203u, 2100101u, 2200901u]),
            (1848251732077850627UL, 985302u, 3, [1300303u, 2200702u]),
            (1866391027141586945UL, 985202u, 4, [1200303u, 2200501u, 2401001u]),
            (1865576110055501826UL, 985102u, 3, [1100103u, 2200702u]),
            (1875874669099233280UL, 985402u, 3, [1400103u, 2200302u]),
            (1868905757596987394UL, 985302u, 3, [1300203u, 2100801u, 2401001u]),
            (1875091577466007554UL, 985102u, 3, [1100403u, 2300302u]),
            (1842576656569479168UL, 984202u, 2, [1200102u, 2300301u]),
            (1876825146596012054UL, 985202u, 3, [1200203u, 2400301u, 2300901u]),
            (1872091828403056657UL, 985301u, 3, [1300203u, 2100703u]),
            (1848616091555737600UL, 985201u, 5, [1200403u, 2200702u, 2401001u]),
            (1866821021831540736UL, 985402u, 4, [1400303u, 2400101u, 2300901u]),
            (1878629173547773952UL, 985302u, 4, [1300403u, 2300401u, 2201101u]),
            (1866347833163001887UL, 985302u, 5, [1300403u, 2300402u]),
            (1870188649007558657UL, 985302u, 3, [1300403u, 2400802u]),
            (1848615436061519887UL, 985402u, 3, [1400403u, 2100501u, 2200901u]),
            (1847904126632996864UL, 984302u, 2, [1300402u, 2200201u]),
            (1848969409379446786UL, 985202u, 3, [1200403u, 2400802u]),
            (1845910142493667330UL, 985102u, 3, [1100303u, 2400602u]),
            (1873441305431912448UL, 985402u, 3, [1400303u, 2200202u]),
            (1873441305431912450UL, 985102u, 4, [1100103u, 2100501u, 2400901u]),
            (1876825146596012050UL, 985102u, 3, [1100103u, 2200601u, 2401101u]),
            (1849251546075770893UL, 985301u, 3, [1300403u, 2100502u, 2400901u]),
            (1868277819259236352UL, 985402u, 3, [1400203u, 2200301u, 2201001u]),
            (1870993298460520449UL, 985102u, 5, [1100203u, 2100202u]),
            (1845080444915167243UL, 985402u, 3, [1400403u, 2100401u, 2100901u]),
            (1868903163803742255UL, 985202u, 3, [1200103u, 2400802u]),
            (1862134446891741190UL, 985402u, 5, [1400303u, 2400102u]),
            (1873441305431912449UL, 985302u, 3, [1300103u, 2100501u, 2101001u]),
            (1875270558711558144UL, 985402u, 3, [1400403u, 2200201u, 2100901u]),
            (1845081106571866113UL, 985102u, 4, [1100403u, 2300801u, 2101101u]),
            (1876879978454331434UL, 985301u, 3, [1300203u, 2400603u]),
            (1874976928467791883UL, 985102u, 5, [1100203u, 2100402u]),
            (1845714040221872128UL, 984202u, 3, [1200302u, 2200601u]),
            (1863310033636306946UL, 985102u, 3, [1100403u, 2300402u]),
            (1877245885659754563UL, 985202u, 3, [1200103u, 2300502u]),
            (1867262523503292417UL, 985402u, 5, [1400203u, 2400702u]),
            (1850765101362065414UL, 985402u, 3, [1400303u, 2200101u, 2301001u]),
            (1848251732077850626UL, 985202u, 3, [1200303u, 2400401u, 2400901u]),
            (1870080029895962624UL, 985301u, 3, [1300303u, 2400803u]),
            (1874968040997662720UL, 985402u, 4, [1400203u, 2400801u, 2101001u]),
            (1848969409379446788UL, 985302u, 3, [1300403u, 2100401u, 2401001u]),
            (1848251732077850629UL, 985102u, 3, [1100403u, 2300802u]),
            (1872921497331314742UL, 985102u, 4, [1100203u, 2100401u, 2401001u]),
            (1846436385951592448UL, 984402u, 3, [1400202u, 2400701u]),
            (1878796103257698305UL, 985202u, 5, [1200203u, 2200702u]),
            (1867908087586762756UL, 985402u, 4, [1400303u, 2200401u, 2401101u]),
            (1864030304325349376UL, 985102u, 4, [1100403u, 2100701u, 2201001u]),
            (1873441305431912451UL, 985202u, 3, [1200103u, 2400701u, 2400901u]),
            (1850765101362065415UL, 985102u, 3, [1100403u, 2200202u]),
            (1846175672045678610UL, 985401u, 3, [1400403u, 2300502u, 2201101u]),
            (1868905757596987393UL, 985102u, 5, [1100403u, 2100702u]),
            (1867908087586762753UL, 985102u, 3, [1100203u, 2300402u]),
            (1845081033906597888UL, 995101u, 6, [1400103u, 2400703u]),
            (1867262523503292418UL, 985102u, 5, [1100303u, 2100402u]),
            (1866457354597314604UL, 985201u, 3, [1200103u, 2400802u, 2301001u]),
            (1875091577466007553UL, 985402u, 4, [1400203u, 2400501u, 2200901u]),
            (1843648404739076098UL, 985102u, 4, [1100103u, 2100501u, 2301101u]),
            (1867262523503292416UL, 985102u, 3, [1100303u, 2400302u]),
            (1865465689113899008UL, 985402u, 3, [1400103u, 2100701u, 2101001u]),
            (1865368994139090998UL, 985401u, 4, [1400303u, 2200702u, 2400901u]),
            (1878342931158413317UL, 985301u, 4, [1300203u, 2200802u, 2300901u]),
            (1853968167472214016UL, 985402u, 4, [1400103u, 2300501u, 2401101u]),
            (1865079171210817538UL, 985402u, 3, [1400103u, 2100701u, 2201101u]),
            (1865006934581587992UL, 985402u, 3, [1400203u, 2100202u]),
            (1873531321840578562UL, 985402u, 4, [1400203u, 2100701u, 2401001u]),
        ];

        /// <summary>How many copies every distinct variant keeps in the inventory.</summary>
        private const int CopiesPerVariant = 8;

        /// <summary>The only tile rating the account carries — the primary attribute's total stat level.</summary>
        /// <remarks>
        /// Retail's 375 variants read 1 (×1), 2 (×16), 3 (×199), 4 (×80), 5 (×53) and 6 (×26). The operator asked for
        /// the fours only ("only tier 4, fuck the rest"), which leaves 80 variants.
        /// </remarks>
        private const int FlowerStar = 4;

        private static readonly (ulong Id, uint StcId, int Star, uint[] Rolls)[] Inventory = Expand(Captured);

        private static (ulong Id, uint StcId, int Star, uint[] Rolls)[] Expand(
            (ulong Id, uint StcId, int Star, uint[] Rolls)[] captured)
        {
            // Retail can hold the same flower rolled identically more than once. One copy is enough: collapse duplicates
            // by (stc id, rolls), then replicate what survives — the first copy keeps the captured uid.
            List<(ulong Id, uint StcId, int Star, uint[] Rolls)> all = [];
            ulong nextUid = 0x1A00000000000000UL;

            foreach ((ulong id, uint stcId, int star, uint[] rolls) in
                     captured.Where(entry => FlowerStar == 0 || entry.Star == FlowerStar)
                             .DistinctBy(entry => (entry.StcId, string.Join(',', entry.Rolls))))
            {
                for (int copy = 0; copy < CopiesPerVariant; copy++)
                {
                    all.Add((copy == 0 ? id : nextUid++, stcId, star, rolls));
                }
            }

            return [.. all];
        }

        /// <summary>Raises a doll to the capped pattern state. Returns true when it changed the entity.</summary>
        public static bool Apply(GunEntity gun, ITableService tables)
        {
            bool changed = false;

            if (gun.RemouldIdx < PatternLevel)
            {
                gun.RemouldIdx = PatternLevel;
                changed = true;
            }

            // `RemouldCoreLevel` stores the doll's Imagoform **core id** (`grass_group.f3`) — see `CoreForDoll`.
            uint core = CoreForDoll(tables, gun.GunId);

            if (core != 0 && gun.RemouldCoreLevel != core)
            {
                // A non-zero stored value that disagrees is a stale core — the P485/P489 bug class. Log it, never hide it.
                if (gun.RemouldCoreLevel != 0)
                {
                    Log.Information("RemouldingDefaults: doll {Doll} core corrected {Old} -> {New}",
                        gun.GunId, gun.RemouldCoreLevel, core);
                }

                gun.RemouldCoreLevel = core;
                changed = true;
            }

            return changed;
        }

        /// <summary>True when <paramref name="pluginUid"/> is one of the account's Growth Data instances.</summary>
        public static bool OwnsPlugin(ulong pluginUid) =>
            Inventory.Any(entry => entry.Id == pluginUid);

        /// <summary>
        /// The captured definition and rolls behind one instance uid, or <c>null</c> when the uid is not an instance.
        /// </summary>
        /// <remarks>
        /// Used by the camp record's `f30.f6`: retail writes `{f1 stc id, f2 rolls, f3 uid}` per installed slot, and the
        /// rolls are what the client resolves a plugin's stats from (P480).
        /// </remarks>
        public static (uint StcId, uint[] Rolls)? Find(ulong pluginUid)
        {
            foreach ((ulong id, uint stcId, int star, uint[] rolls) in Inventory)
            {
                if (id == pluginUid) return (stcId, rolls);
            }

            return null;
        }

        /// <summary>
        /// Builds the plugin list the panel draws: every captured instance, with `gun_id` set on the copies installed in
        /// a doll's pattern slot.
        /// </summary>
        public static List<GunRemouldingPlugin> BuildPlugins(
            IInventoryService inventoryService, ITableService tables, uint uid)
        {
            Dictionary<ulong, uint> installedOn = [];

            foreach (GunEntity gun in inventoryService.GetPlayerInventory<GunEntity>(uid))
            {
                foreach (ulong slotUid in gun.RemouldPluginUids)
                {
                    if (slotUid != 0) installedOn[slotUid] = gun.GunId;
                }
            }

            List<GunRemouldingPlugin> plugins = [];

            foreach ((ulong id, uint stcId, int star, uint[] rolls) in Inventory)
            {
                GunRemouldingPlugin plugin = new()
                {
                    Id = id,
                    StcId = stcId,
                    GunId = installedOn.TryGetValue(id, out uint gunId) ? gunId : 0,
                    MDFIDAFPBJN = false,
                };

                // Two or three rolls, exactly as retail sent them.
                plugin.ACEIFDEGLMH.AddRange(rolls);
                plugins.Add(plugin);
            }

            return plugins;
        }
    }
}
