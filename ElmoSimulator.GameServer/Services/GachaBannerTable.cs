namespace ElmoSimulator.GameServer.Services
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using ElmoSimulator.Common.Table;

    /// <summary>
    /// One row of the client's gacha schedule, decoded from <c>GachaData.bytes</c>.
    /// </summary>
    /// <remarks>
    /// Field numbers are the table proto's: f1 id, f4 type, f7 start_time, f8 end_time, f11 ssr_times,
    /// f22 doll pools ("5:featured:standard…,4:…" — the same string the banner's rate screen prints),
    /// f23 weapon pools ("5:…,4:…,3:…"), f26 character rate-up shares, f28 weapon rate-up shares,
    /// f29 rate-up ids ("5:featuredWeapon,4:w1:w2:w3"), f30 featured doll, f32/f35 asset names.
    ///
    /// `ssr_times` is **not** used for pity: it carries 80 on weapon banners and 70 on character
    /// banners, the exact inverse of both disclosure screens (P149). Pity comes from the disclosures.
    /// </remarks>
    public sealed class GachaBanner
    {
        public uint Id { get; init; }
        public int Type { get; init; }
        public long Start { get; init; }
        public long End { get; init; }
        public int SsrTimes { get; init; }

        /// <summary>Doll id for a character banner, weapon id for a weapon banner, 0 when there is no rate-up.</summary>
        public uint Featured { get; init; }

        /// <summary>
        /// True when <see cref="Featured"/> came from the row itself (f30, or f29 on a weapon banner) rather than
        /// being inferred from the head of the elite list (P305).
        /// </summary>
        /// <remarks>
        /// The inference below is right for rate-up banner types, where the disclosure lists the rate-up first. It is
        /// **wrong for the standard banner**, which has no rate-up at all: the player selects one
        /// (`CS_GachaSelectUp`), and rule 3 of the disclosure says the 50/50 and its guarantee do not apply when
        /// nothing is selected. Without this flag the roll treated `dollElite[0]` as a rate-up the player never chose.
        /// </remarks>
        public bool FeaturedIsExplicit { get; init; }

        /// <summary>Disclosed share of Elite hits that land on <see cref="Featured"/> (0.5 or 0.75).</summary>
        public double FeaturedShare { get; init; }

        public IReadOnlyList<uint> DollElite { get; init; } = [];
        public IReadOnlyList<uint> DollStandard { get; init; } = [];
        public IReadOnlyList<uint> WeaponElite { get; init; } = [];
        public IReadOnlyList<uint> WeaponStandard { get; init; } = [];
        public IReadOnlyList<uint> WeaponRetired { get; init; } = [];

        /// <summary>The weapons named as rate-ups on the banner (75 % of Standard-weapon hits land here).</summary>
        public IReadOnlyList<uint> WeaponRateUp { get; init; } = [];

        /// <summary>
        /// The doll ids this row names as rate-ups (f27, "5:id:id,4:a:b"), 5-star list only. Retail's
        /// disclosure marks two dolls on some banners (Welrod + Cecilia). The server used to rely on the
        /// ELMO_SECOND_UP environment variable for this, which the release never set - so the second
        /// rate-up silently never dropped.
        /// </summary>
        public IReadOnlyList<uint> RateUpElites { get; init; } = [];

        public string Icon { get; init; } = string.Empty;

        public bool IsWeaponBanner => Type == 4;

        public bool HasWindow => End > 0;

        public bool IsLive(long unixNow) => HasWindow && Start <= unixNow && unixNow <= End;

        /// <summary>A banner whose drops this server knows how to model.</summary>
        public bool IsModelled => Type is 1 or 2 or 3 or 4 or 5;

        public override string ToString() =>
            $"banner {Id} (type {Type}, featured {Featured}, elite {DollElite.Count}/{WeaponElite.Count})";
    }

    /// <summary>
    /// Reads the client's per-region gacha table. The server has no copy of its own — `TableService`
    /// downloads the shared tables, and `GachaData.bytes` only ships inside the client's resource tree.
    /// </summary>
    /// <remarks>
    /// Container, identical to what the server's own table loader parses:
    /// <code>
    /// [u32 LE headerSize][header protobuf][row blob]
    /// header = { f1: 10, f2: 1, f3: [ { f1: key, f2: { f1: record offset, f2: record length } } ] }
    /// rows   = 0x0A &lt;varint len&gt; &lt;row protobuf&gt;
    /// </code>
    /// A missing or unreadable file is not fatal: every lookup falls back to the hand-written lists in
    /// <see cref="GachaRules"/>, which is what the server used before this table was read.
    /// </remarks>
    public static class GachaBannerTable
    {
        /// <summary>
        /// The banner schedule: the server's **own** table copy, overridable for experiments.
        /// </summary>
        /// <remarks>
        /// <para>
        /// P539: this used to default to the **client's** `LocalCache` on an absolute `F:\` path. Any machine that is
        /// not the development box therefore loaded no banner table at all — `Find()` returned null for every banner,
        /// `GachaRules.FeaturedFor` fell back to its four hardcoded entries (`168001, 248001, 201001, 209001`), and
        /// **every other banner drew with no rate-up doll**. On the dev box the file was there, which is why the
        /// defect only ever appeared on a fresh install.
        /// </para>
        /// <para>
        /// The release ships the same table at `Server\Resources\Tables\us\GachaData.bytes`, unpacked by the
        /// installer, so the default is now that file — relative to the server's own resource directory, never an
        /// absolute path. `ELMO_GACHA_TABLE` still wins when set.
        /// </para>
        /// </remarks>
        public static string Path
        {
            get
            {
                string? overridden = Environment.GetEnvironmentVariable("ELMO_GACHA_TABLE");
                if (!string.IsNullOrWhiteSpace(overridden)) return overridden;

                string regional = System.IO.Path.Combine(ResourceDir(), "Tables", "us", "GachaData.bytes");
                if (File.Exists(regional)) return regional;

                string root = System.IO.Path.Combine(ResourceDir(), "Tables", "GachaData.bytes");
                return File.Exists(root) ? root : regional;
            }
        }

        private static string ResourceDir() => TableService.ResourceDir;

        private static readonly Lazy<IReadOnlyDictionary<uint, GachaBanner>> Rows = new(Load);

        public static IReadOnlyDictionary<uint, GachaBanner> Banners => Rows.Value;

        public static GachaBanner? Find(uint gachaId) =>
            Banners.TryGetValue(gachaId, out GachaBanner? banner) ? banner : null;

        public static string LoadError { get; private set; } = string.Empty;

        private static IReadOnlyDictionary<uint, GachaBanner> Load()
        {
            string path = Path;
            try
            {
                if (!File.Exists(path))
                {
                    LoadError = $"not found: {path}";
                    return new Dictionary<uint, GachaBanner>();
                }

                Dictionary<uint, GachaBanner> rows = Parse(File.ReadAllBytes(path));
                if (rows.Count == 0) LoadError = $"no rows decoded from {path}";
                return rows;
            }
            catch (Exception ex)
            {
                LoadError = $"{path}: {ex.GetType().Name}: {ex.Message}";
                return new Dictionary<uint, GachaBanner>();
            }
        }

        public static Dictionary<uint, GachaBanner> Parse(byte[] data)
        {
            var result = new Dictionary<uint, GachaBanner>();
            if (data.Length < 8) return result;

            int headerSize = BitConverter.ToInt32(data, 0);
            if (headerSize <= 0 || 4 + headerSize > data.Length) return result;

            // The header index gives each record's offset and length, and the lengths cover the 0x0A
            // prefix. Walking the blob by those offsets is what makes a partially patched table safe
            // to read: an unindexed tail is simply ignored.
            List<(int Offset, int Length)> records = [];
            foreach ((int field, int wire, object value) in Fields(data.AsSpan(4, headerSize).ToArray()))
            {
                if (field != 3 || wire != 2) continue;

                byte[] entry = (byte[])value;
                foreach ((int f2, int w2, object v2) in Fields(entry))
                {
                    if (f2 != 2 || w2 != 2) continue;

                    int offset = 0, length = 0;
                    foreach ((int f3, int w3, object v3) in Fields((byte[])v2))
                    {
                        if (w3 != 0) continue;
                        if (f3 == 1) offset = (int)(long)v3;
                        else if (f3 == 2) length = (int)(long)v3;
                    }

                    if (length > 0) records.Add((offset, length));
                }
            }

            foreach ((int offset, int length) in records)
            {
                if (offset < 0 || offset + length > data.Length - (4 + headerSize)) continue;
                byte[] record = data.AsSpan(4 + headerSize + offset, length).ToArray();
                if (record.Length < 2 || record[0] != 0x0A) continue;

                int len = 0, pos = 1;
                if (!TryReadVarint(record, ref pos, out long lenValue)) continue;
                len = (int)lenValue;
                if (len <= 0 || pos + len > record.Length) continue;

                GachaBanner? banner = Decode(record.AsSpan(pos, len).ToArray());
                if (banner is not null) result[banner.Id] = banner;
            }

            // P539: the header index is **not always complete**. The GachaData this release ships is a patched
            // table whose index covers 104 of its 228 rows, and every banner past that point — 246001 among
            // them — was invisible to the server while the client, which reads the rows themselves, listed it
            // normally. Walking the body as well and merging costs one pass over ~116 KB and removes the index
            // from the trust path: the wrapper is a flat run of `0A <len> <row>` entries.
            int cursor = 4 + headerSize;
            while (cursor < data.Length && data[cursor] == 0x0A)
            {
                int pos = cursor + 1;
                if (!TryReadVarint(data, ref pos, out long lengthValue)) break;

                int rowLength = (int)lengthValue;
                if (rowLength <= 0 || pos + rowLength > data.Length) break;

                GachaBanner? fromBody = Decode(data.AsSpan(pos, rowLength).ToArray());
                if (fromBody is not null) result.TryAdd(fromBody.Id, fromBody);   // an indexed row wins

                cursor = pos + rowLength;
            }

            return result;
        }

        private static GachaBanner? Decode(byte[] row)
        {
            uint id = 0, featured = 0;
            int type = 0, ssrTimes = 0;
            long start = 0, end = 0;
            double share = 0;
            string icon = string.Empty;
            uint featuredWeapon = 0;
            List<uint> dollElite = [], dollStandard = [], weaponElite = [], weaponStandard = [], weaponRetired = [], weaponRateUp = [];
            List<uint> rateUpElites = [];

            foreach ((int field, int wire, object value) in Fields(row))
            {
                switch (field)
                {
                    case 1 when wire == 0: id = (uint)(long)value; break;
                    case 4 when wire == 0: type = (int)(long)value; break;
                    case 7 when wire == 0: start = (long)value; break;
                    case 8 when wire == 0: end = (long)value; break;
                    case 11 when wire == 0: ssrTimes = (int)(long)value; break;

                    // The featured doll is stored as a **decimal string**, not a varint ("1071").
                    // Reading only wire-0 here left every character banner with no rate-up at all:
                    // the pool still contained the doll, but nothing could ever guarantee it (P152).
                    case 30 when wire == 2:
                        if (uint.TryParse(System.Text.Encoding.UTF8.GetString((byte[])value), out uint featuredId))
                            featured = featuredId;
                        break;
                    case 30 when wire == 0: featured = (uint)(long)value; break;
                    case 35 when wire == 2: icon = System.Text.Encoding.UTF8.GetString((byte[])value); break;

                    case 22 when wire == 2:
                    {
                        Dictionary<int, List<uint>> pools = ParsePools((byte[])value);
                        if (pools.TryGetValue(5, out List<uint>? dollFive)) dollElite = dollFive;
                        if (pools.TryGetValue(4, out List<uint>? dollFour)) dollStandard = dollFour;
                        break;
                    }

                    case 23 when wire == 2:
                    {
                        Dictionary<int, List<uint>> pools = ParsePools((byte[])value);
                        if (pools.TryGetValue(5, out List<uint>? weaponFive)) weaponElite = weaponFive;
                        if (pools.TryGetValue(4, out List<uint>? weaponFour)) weaponStandard = weaponFour;
                        if (pools.TryGetValue(3, out List<uint>? weaponThree)) weaponRetired = weaponThree;
                        break;
                    }

                    // f27 = character rate-up ids ("5:1079:1080,4:..."), the sibling of f29 for weapons.
                    case 27 when wire == 2:
                    {
                        Dictionary<int, List<uint>> pools = ParsePools((byte[])value);
                        if (pools.TryGetValue(5, out List<uint>? five)) rateUpElites = five;
                        break;
                    }

                    case 29 when wire == 2:
                    {
                        Dictionary<int, List<uint>> pools = ParsePools((byte[])value);
                        if (pools.TryGetValue(5, out List<uint>? up) && up.Count > 0) featuredWeapon = up[0];
                        if (pools.TryGetValue(4, out List<uint>? four)) weaponRateUp = four;
                        break;
                    }

                    // f26 is a character banner's rate-up shares, f28 a weapon banner's; both are
                    // "5:0.5,4:0.5" / "5:0.75,4:0.75" and only the 5★ figure matters here.
                    case 26 or 28 when wire == 2:
                    {
                        string text = System.Text.Encoding.UTF8.GetString((byte[])value);
                        int colon = text.IndexOf(':');
                        int comma = text.IndexOf(',');
                        if (colon > 0 && comma > colon &&
                            double.TryParse(text[(colon + 1)..comma], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out double parsed))
                        {
                            share = parsed;
                        }
                        break;
                    }
                }
            }

            if (id == 0) return null;

            // A weapon banner's rate-up id lives in f29, not f30; f30 is a doll field.
            bool featuredIsExplicit = featured != 0 || featuredWeapon != 0;

            if (type == 4 && featured == 0) featured = featuredWeapon;

            // Belt and braces: every character row seen stores the featured doll as the first entry of
            // f22's 5: list (248001 → 1077, 242001 → 1076, 195001 → 1071), so a row that omits f30
            // still gets its rate-up instead of silently losing it.
            if (featured == 0 && type != 4 && dollElite.Count > 0) featured = dollElite[0];

            // The featured id heads the pool string as well, so drop it from the unfeatured list: the
            // disclosed share is then exactly the disclosed share.
            List<uint> elite = type == 4 ? weaponElite : dollElite;
            if (featured != 0) elite = elite.Where(x => x != featured).ToList();

            return new GachaBanner
            {
                Id = id,
                Type = type,
                Start = start,
                End = end,
                SsrTimes = ssrTimes,
                Featured = featured,
                FeaturedIsExplicit = featuredIsExplicit,
                FeaturedShare = share,
                DollElite = type == 4 ? [] : elite,
                DollStandard = dollStandard,
                WeaponElite = type == 4 ? elite : weaponElite,
                WeaponStandard = weaponStandard,
                WeaponRetired = weaponRetired,
                WeaponRateUp = weaponRateUp,
                RateUpElites = rateUpElites,
                Icon = icon,
            };
        }

        /// <summary>
        /// "5:1077:1015:1021,4:1001:1008" → { 5: [1077,1015,1021], 4: [1001,1008] }. Entries that are not
        /// integers (the rate strings use decimals) are skipped rather than failing the row.
        /// </summary>
        private static Dictionary<int, List<uint>> ParsePools(byte[] raw)
        {
            var pools = new Dictionary<int, List<uint>>();
            string text = System.Text.Encoding.UTF8.GetString(raw);

            foreach (string group in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = group.Split(':', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !int.TryParse(parts[0], out int rarity)) continue;

                List<uint> ids = [];
                for (int i = 1; i < parts.Length; i++)
                    if (uint.TryParse(parts[i], out uint id) && id != 0) ids.Add(id);

                if (ids.Count > 0) pools[rarity] = ids;
            }

            return pools;
        }

        private static IEnumerable<(int Field, int Wire, object Value)> Fields(byte[] buffer)
        {
            int i = 0;
            while (i < buffer.Length)
            {
                if (!TryReadVarint(buffer, ref i, out long key)) yield break;

                int field = (int)(key >> 3);
                int wire = (int)(key & 7);

                switch (wire)
                {
                    case 0:
                        if (!TryReadVarint(buffer, ref i, out long v)) yield break;
                        yield return (field, wire, v);
                        break;

                    case 1:
                        if (i + 8 > buffer.Length) yield break;
                        yield return (field, wire, BitConverter.ToUInt64(buffer, i));
                        i += 8;
                        break;

                    case 2:
                    {
                        if (!TryReadVarint(buffer, ref i, out long lenValue)) yield break;
                        int len = (int)lenValue;
                        if (len < 0 || i + len > buffer.Length) yield break;
                        yield return (field, wire, buffer.AsSpan(i, len).ToArray());
                        i += len;
                        break;
                    }

                    case 5:
                        if (i + 4 > buffer.Length) yield break;
                        yield return (field, wire, (uint)BitConverter.ToInt32(buffer, i));
                        i += 4;
                        break;

                    default:
                        yield break;
                }
            }
        }

        private static bool TryReadVarint(byte[] buffer, ref int i, out long value)
        {
            value = 0;
            int shift = 0;

            while (true)
            {
                if (i >= buffer.Length) return false;

                byte b = buffer[i++];
                value |= (long)(b & 0x7F) << shift;

                if ((b & 0x80) == 0) return true;

                shift += 7;
                if (shift > 63) return false;
            }
        }
    }
}
