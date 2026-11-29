using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;

namespace ElmoSimulator.GameServer.Extensions;

public static class ProtoExtensions
{
    public static Gun ToProtoGunCharacter(this GunEntity gun, ITableService tables)
    {
        ArgumentNullException.ThrowIfNull(gun);

        var proto = new Gun
        {
            Id = gun.GunId,
            Timestamp = new DateTimeOffset(gun.TimeCreated).ToUnixTimeSeconds(),
            Level = (uint)gun.Level,
            GunClass = gun.GunClass,
            Costume = gun.CostumeId,
            CostumeParts = gun.CostumeParts,
            Grade = gun.Grade,
            Exp = gun.Exp,
            Energy = gun.Energy,
            AuthLevel = gun.AuthLevel,
            IsGetPublicTalentSkillItem = gun.IsGetPublicTalentSkillItem,
            IsAllTalnetUnlock = gun.IsAllTalentUnlock,
            Preset = (GunPresetType)gun.Preset,
            PresetId = gun.PresetId,
            TalentResetNum = gun.TalentResetNum,
            WeaponId = gun.WeaponId,
            Love = new LoungeChatMessage
            {
                KFIAKLNJHMB = gun.LoveLevel,
                ABOJJOJODME = gun.LoveExp,
                // Covenant: f4 is the flag that paints the ring on her hand and enables the 5 % endowment, f5 the date
                // `SC_LoveVow` echoes. Retail's finished doll (steam6, 1048) carries `f4 = 1, f5 = 1785163482`.
                APPPIAJDHLD = gun.IsCovenanted,
                PCPEAMOJPCF = gun.CovenantTime,
            },
        };

        proto.PrivateTalentSkillItems.AddRange(gun.PrivateTalentSkillItems);
        proto.PublicTalentSkillItems.AddRange(gun.PublicTalentSkillItems);
        proto.PublicTalentSkillItemsUid.AddRange(gun.PublicTalentSkillItemsUid);

        // Field 44 (`is_get_public_talent_skill_item`) is the doll's own claim flag and comes straight from the
        // entity (assigned above). It used to be forced true here for every doll with a Common Key in the table —
        // that override is what kept `#-02` reading "Claimed" on dolls that had never unlocked the node, even after
        // the login reconciliation stopped granting it (P366). Do not restore it: ownership follows the node
        // (`TalentKeyClaims.Apply`), and the key itself is served in the account-level `SC_PublicTalentSkillItems`
        // list (PublicTalentHandler) — never written into field 43, which is the equip list the ring renders.

        // Mirror retail's key-state lists exactly. The live server sends `f52`, `f59` and `f60` as a
        // single zero for a doll with no keys (retail6 capture, doll 1017), i.e. present-but-empty rather than
        // missing. Omitting them entirely is the only remaining difference between a doll whose dorm poses are
        // unlocked on retail and ours, which stay locked behind "Doll reaches level N" despite a higher level.
        // Field 52 (`NJKHKDCNJPK`) is the doll's PEAK (Expansion) Key: retail doll 1048 carries `[921048]` here
        // once its Expansion Key node is active, and `[0]` before that (1069, 1049), while its fixed keys live in
        // field 42 and its universal keys in field 43. Every other value we sent was a bare 0, which is why the
        // Peak slot in the Key Regulation ring never rendered anything.
        proto.NJKHKDCNJPK.Add(TalentKeyClaims.PeakKey(tables, gun) ?? 0);

        // Field 55 (`grass_group`) is the doll's REMOULDING PATTERN state — `{ idx, plugin_uids, core_level }`.
        // Retail sends it on every levelled doll (`steam6`: 1048 → idx 60, 6 plugin uids, core_level 19; 1049 → idx 30
        // and nothing else). With NO `grass_group` the client prints "Unlocks after reaching Level 55" on a level-60
        // doll and the whole feature reads as level-gated — that hint is `HintData[398052]`, a static Growth Data
        // string, not a comparison. `idx` is the PATTERN level, not the doll's. See `RemouldingDefaults`.
        GrassGroup pattern = new()
        {
            Idx = gun.RemouldIdx,
            CoreLevel = gun.RemouldCoreLevel,
        };

        // All six slots are sent positionally WHILE any is filled, so `{0,uid,uid2,0,0,0}` keeps its indices.
        // When the ring is EMPTY the list is omitted entirely: an all-zero repeated field is indistinguishable from
        // "no data" to this client, which then keeps drawing the previous ring — that is why Remove All cleared the
        // database and the panel stayed full while Quick Equip repainted instantly.
        if (gun.RemouldPluginUids.Any(pluginUid => pluginUid != 0))
        {
            foreach (ulong pluginUid in gun.RemouldPluginUids)
                pattern.PluginUids.Add(pluginUid);
        }

        proto.GrassGroup.Add(pattern);

        // Fields 59/60 are the doll's AFFINITY ring: `INKGHGACOKA` holds the `TalentKeyData` type-4 key id and
        // `HMKBFECHGJD` its instance id, exactly the id/uid pair 43/45 use for the Common ring. Measured from retail
        // (`steam6`, doll 1048): `f59 = 911048` (= 910000 + 1048) with a 9-byte uid, and `[0]`/`[0]` on dolls that have
        // none — which is why these were hardcoded to zero and why the affinity slot never rendered after a
        // successful install. The same doll's `f50 love` is `{ f1 = 9, f2 = 41500 }`.
        proto.INKGHGACOKA.Add(gun.LoveTalentSkillItem);
        proto.HMKBFECHGJD.Add(gun.LoveTalentSkillItemUid);

        // Two fields carry Neural Helix state and they do different jobs in the client:
        //   * field 51 `DKKBDFJPOOA` PAINTS the tree (which nodes look active),
        //   * field 46 `talent_tree` is what the client's *requirement* maths reads — the key nodes ("#-02",
        //     "#-03") decide "all previous nodes" from it, and with it absent they refuse every key node even
        //     though every gated node is active and painted (observed 2026-10-29: 12 of 14 nodes active, mask
        //     4095, "#-02 Common Key" still showed "Must unlock all previous nodes").
        // Keys are the point ids (`SquadTalentPointData.GroupId`), values the level.
        foreach (KeyValuePair<ulong, uint> entry in gun.TalentTree)
        {
            proto.TalentTree[entry.Key] = entry.Value;
        }
        foreach (KeyValuePair<uint, uint> entry in gun.GunTalentConsume)
        {
            proto.GunTalentConsume[entry.Key] = entry.Value;
        }

        // Neural Helix activation travels in field 51 as a bitmask of the doll's activated nodes. Retail sends it
        // (Krolik 1001: absent before her first activation, `1` in the next session) and this server never did —
        // which is why `TalentTree` was stored and re-sent in field 46 while the panel came back dark. Field 46 is
        // absent on all 39 dolls of the retail captures, so it is not the restore path. A doll with nothing
        // activated must send no value at all, exactly as retail does. See DollTalentMask for the bit ordering.
        uint talentMask = DollTalentMask.Build(tables, gun);

        if (talentMask != 0)
        {
            proto.DKKBDFJPOOA.Add(talentMask);
        }

        return proto;
    }

    /// <summary>Value retail sends for an owned, unequipped weapon in <c>GunWeaponLite.LPEEABKNKKE</c>.</summary>
    private const uint OwnedWeaponBaseline = 2;

    public static GunWeaponLite ToProtoWeapon(this WeaponEntity weapon)
    {
        ArgumentNullException.ThrowIfNull(weapon);

        var proto = new GunWeaponLite
        {
            Id = weapon.Id,
            StcId = weapon.WeaponId,
            Level = (uint)weapon.Level,
            Exp = weapon.CurExp,
            GunId = weapon.GunId,
            BreakTimes = (uint)weapon.BreakTimes,
            // Retail's own payload sets this on every owned weapon: a decoded `SC_GunWeapons` capture (50 weapons)
            // carries 2 on all 47 unequipped ones and 5 on the two equipped ones, and one modded-but-unequipped row
            // omits the field. Our column defaults to 0, which proto3 omits entirely, so the client was never told
            // the state at all -- that is the structural difference P308 measured. The 2 is a *baseline*, not an
            // interpretation: what the equipped weapons' 5 means is still unknown (two samples), so a stored value
            // always wins over it.
            LPEEABKNKKE = weapon.Flags == 0 ? OwnedWeaponBaseline : weapon.Flags,
        };

        // `weapon_mods` is POSITIONAL: one entry per slot, an empty slot is an empty entry. The list is NEVER omitted —
        // P512 measured that a record with no entries leaves the open attachment page drawing nothing (the row keeps
        // its old icons), while the four-entry shape re-binds it to four empty tiles (P510).
        //
        // What separates a worn slot from a placeholder is `gun_id`: the refitting-room tile counts the entries that
        // carry it (P511/P513, measured — one worn + three placeholders = ONE pip at login, and four placeholders with
        // `gun_id` set on every one = four pips). So an empty slot must stay a len-0 message, exactly as retail's
        // placeholders are (`f8` with len 0, e.g. weapon 328 in `steam6`), and only a worn slot names the doll's gun.
        if (weapon.EquippedModIds is { Length: > 0 } modSlots)
        {
            foreach (uint modId in modSlots)
            {
                proto.WeaponMods.Add(new GunWeaponLite.Types.WeaponMod
                {
                    Id = modId,
                    GunId = modId != 0 ? weapon.GunId : 0,
                });
            }
        }

        return proto;
    }

    public static GunWeaponMod ToProtoWeaponMod(this WeaponModEntity weaponMod)
    {
        ArgumentNullException.ThrowIfNull(weaponMod);

        // Field mapping checked against a decoded retail `SC_GunWeaponMods` (P315): every entry carries
        // f1 id, f2 stc_id, f3 `locked` and f4 `mod_suit_power_id`, with f6 exp and f7 suit optional. The first
        // version of this method emitted only id/stc/level/exp/suit, so `locked` and the suit-power id were
        // dropped and the client had nothing to group mods by — a mod list that renders empty even when the
        // account owns mods. `Uid` is the entity's 64-bit per-mod value (numeric column) and `Field5` the power id.
        return new GunWeaponMod
        {
            Id = weaponMod.Id,
            StcId = weaponMod.WeaponModId,
            Locked = (ulong)weaponMod.Uid,
            ModSuitPowerId = (uint)weaponMod.Field5,
            Level = weaponMod.Level,
            Exp = weaponMod.Field6,
            Suit = weaponMod.Field7
        };
    }
}
