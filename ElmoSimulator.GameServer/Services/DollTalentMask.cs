using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Builds the Neural Helix activation bitmask that travels on <c>Gun.DKKBDFJPOOA</c> (field 51).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the field that carries a doll's activated Helix nodes between sessions, and it is the one the
    /// server never sent — which is why an activated node came back dark on the next login even though
    /// <c>Guns.TalentTree</c> held it and <c>SC_Guns</c> re-sent it in field 46.
    /// </para>
    /// <para>
    /// Evidence, decoded from a retail account on the build we patch (Haoplay 2.0.3936, same protocol family),
    /// with the corrected capture decoder that XOR-unmasks the main-message body length:
    /// </para>
    /// <list type="bullet">
    /// <item>Krolik (<c>1001</c>), login before her first activation (<c>steam6</c>): field 51 <b>absent</b>.</item>
    /// <item>Same doll, later session (<c>steam9</c>) after activating her root: field 51 = <c>1</c>. Nothing else
    /// in her record changed except level 5 -> 6, and her talent item lists stayed <c>{0,0,0}</c>.</item>
    /// <item>Field 46 (<c>talent_tree</c>) is <b>absent on all 39 dolls</b> in both captures, so retail does not
    /// restore activation through it — it restores through this mask.</item>
    /// <item>The mask is one bit per node of the doll's tree: a 14-node tree reads <c>16383</c> (0x3FFF) when
    /// everything is activated, a 13-node tree reads <c>8191</c> (0x1FFF), matching the node counts in
    /// <c>SquadTalentGroupData</c> exactly.</item>
    /// <item>Bit order is the node's position in the tree ordered by point id, not the group: Groza
    /// (<c>1017</c>) reads <c>0x13</c> = bits 0, 1 and 4, and sorted order puts
    /// <c>1005001001</c>(0), <c>1005002001</c>(1), <c>1005002002</c>(2), <c>1005002003</c>(3),
    /// <c>1005003001</c>(4) — the root, 2-01 and 3-01, i.e. the main spine. Ordering by group would have put
    /// <c>1005003001</c> at bit 2, so the node ordinal is confirmed rather than assumed.
    /// </item>
    /// </list>
    /// <para>
    /// A doll with nothing activated must send <b>no</b> value at all, exactly as retail does — not a zero.
    /// </para>
    /// </remarks>
    public static class DollTalentMask
    {
        /// <summary>The activation bitmask for one doll; <c>0</c> means "nothing activated, omit the field".</summary>
        public static uint Build(ITableService tables, GunEntity gun)
        {
            if (gun.TalentTree.Count == 0) return 0;

            SquadTalentGunData? talentGun = tables.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is null || talentGun.SquadTalentTreeId == 0) return 0;

            // The tree owns a fixed, ordered set of points; a node's bit is its index in that order.
            List<long> points = tables.GetTable<SquadTalentGroupData>()
                .Where(row => row.SquadTalentTreeGroup / 1000 == talentGun.SquadTalentTreeId)
                .Select(row => row.PointId)
                .OrderBy(point => point)
                .ToList();

            uint mask = 0;

            foreach (KeyValuePair<ulong, uint> node in gun.TalentTree)
            {
                if (node.Value == 0) continue;

                int bit = points.IndexOf((long)node.Key);

                // A point that is not in the doll's tree cannot be expressed in the mask; skipping it keeps the
                // mask honest instead of shifting every other bit.
                if (bit < 0 || bit > 31) continue;

                mask |= 1u << bit;
            }

            return mask;
        }

        /// <summary>
        /// True when every "normal" node of the doll's tree is active, which is when retail sets
        /// <c>IsGetPublicTalentSkillItem</c> (<c>Gun</c> field 44).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Field 44 is what opens the Common Key column (<c>#-01</c> .. <c>#-03</c>). With it absent the client
        /// refuses the key nodes with "Must unlock all previous nodes" no matter how many nodes are active — that
        /// is the wall hit on 2026-10-29 at <c>#-02</c> with 12 of 14 nodes active, mask <c>4095</c>.
        /// </para>
        /// <para>
        /// The rule below reproduces every doll in the retail captures (<c>steam6</c>/<c>steam9</c>, 39 dolls):
        /// </para>
        /// <list type="bullet">
        /// <item><c>1049</c>, 13-node tree, every node active: field 44 = <c>1</c>, key list still <c>{0,0,0}</c>.</item>
        /// <item><c>1013</c>, <c>1021</c>, <c>1048</c>, complete trees: field 44 = <c>1</c>.</item>
        /// <item><c>1017</c> (3 nodes), <c>1041</c> (2), <c>1036</c>/<c>1061</c> (1), and every doll with nothing
        /// activated: field 44 <b>absent</b>.</item>
        /// </list>
        /// <para>
        /// "Normal" means <c>PointType</c> 1 (spine) or 3 (side); the key column is <c>PointType</c> 4 and 6, which
        /// are exactly the nodes this flag unlocks, so they are excluded from the test.
        /// </para>
        /// </remarks>
        public static bool IsPublicTalentColumnOpen(ITableService tables, GunEntity gun)
        {
            SquadTalentGunData? talentGun = tables.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is null || talentGun.SquadTalentTreeId == 0) return false;

            IEnumerable<SquadTalentGroupData> normalNodes = tables.GetTable<SquadTalentGroupData>()
                .Where(row => row.SquadTalentTreeGroup / 1000 == talentGun.SquadTalentTreeId)
                .Where(row => row.PointType is 1 or 3);

            bool any = false;

            foreach (SquadTalentGroupData node in normalNodes)
            {
                any = true;

                if (!gun.TalentTree.TryGetValue((ulong)node.PointId, out uint level) || level == 0)
                {
                    return false;
                }
            }

            return any;
        }
    }
}
