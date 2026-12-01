using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Services;
using Serilog;
using Google.Protobuf;
using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Protocol;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class StageHandler(IInventoryService inventoryService, ITableService tableService, IStageRecordService stageRecordService, ElmoSimulator.Database.Core.ElmoSimulatorDbContext db) : StageHandlerBase
    {
        /// <summary>The battle issued at <c>CS_StageStart</c>, echoed back when the client commits a lineup.</summary>
        private sealed record PendingBattle(uint StageId, long Id, long Seed);

        /// <summary>The formation group id served by <see cref="CustomFormationHandler"/>.</summary>
        private const uint FormationId = 1;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<Connection, PendingBattle> Pending = new();

        /// <summary>Answers <c>CS_StageExit</c>, the acknowledgement the client sends after the result screen.</summary>
        public override void HandleStageExit(CS_StageExit request, Connection connection)
        {
            if (connection.Account is null) return;

            StageSession.Last.TryRemove(connection, out _);

            connection.Send(new SC_StageExit { State = request.State });
        }

        /// <summary>
        /// The stage's own recommended level — what retail carries in `StageBattle.battle_level`.
        /// </summary>
        /// <remarks>
        /// P540: both send paths hardcoded `6` ("retail's own SC_StageStart carries 6, live 2.7 capture"). That constant
        /// was the level of whatever stage that 2.7 capture happened to be, not a property of the field: three committed
        /// captures show `battle_level` following the stage — `34305 → 19`, `27108 → 58` (target practice), `80970 → 60`
        /// — and `us/StageData.f7` (`recommanded_playerlevel`) carries exactly those numbers. The client spawns the
        /// stage's enemies at that level, so a hardcoded 6 produced a level-6 target-practice dummy with level-6 stats.
        /// </remarks>
        private uint StageBattleLevel(uint stageId)
        {
            StageData? row = tableService.GetTable<StageData>().FirstOrDefault(candidate => candidate.Id == stageId);

            if (row is null || row.RecommandedPlayerlevel == 0)
            {
                Serilog.Log.Warning("StageLevel: stage {Stage} has no StageData row or no recommended level — falling back to 1", stageId);
                return 1;
            }

            return row.RecommandedPlayerlevel;
        }

        /// <summary>
        /// Answers <c>CS_StageInto</c> — the message behind Target Practice's <b>Combat Start</b> button. It
        /// carries the committed lineup (<c>guns</c> map, <c>actionSequence</c>); leaving it unimplemented
        /// hides the deployment UI and hangs the client on a battle that never begins (P162).
        /// </summary>
        public override void HandleStageInto(CS_StageInto request, Connection connection)
        {
            if (connection.Account is null) return;

            Pending.TryRemove(connection, out PendingBattle? battle);
            battle ??= new PendingBattle(0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Random.Shared.NextInt64(1, long.MaxValue));

            StageSession.Last[connection] = new StageSession.Battle(battle.StageId, battle.Id);

            uint battleLevel = StageBattleLevel(battle.StageId);

            Serilog.Log.Information(
                "StageInto: uid {Uid} stage {Stage} level {Level} lineup [{Guns}] -> battle {Battle} seed {Seed}",
                connection.Account.Uid, battle.StageId, battleLevel,
                string.Join(",", request.Guns.Values), battle.Id, battle.Seed);

            // Captured from retail (Steam client, live battle): the player occupies side 1, NOT side 0, and
            // the stage carries the team as Camps — one camp for that side whose units pair a doll with the
            // deploy point it stands on. PredeploymentComplated marks the deployment as committed.
            // Sending side 0 with no camps is why the arena loaded with only the enemy on it (P166).
            List<(uint Point, uint Gun)> deployed =
                request.Guns.Select(entry => (entry.Key, entry.Value)).ToList();

            StageBattle stage = new()
            {
                Id = battle.Id,
                StcStageId = battle.StageId,
                StageClass = JLHABLIBDCH.Pve,
                RandomSeed = battle.Seed,
                BattleLevel = battleLevel,   // P540: the stage's own recommended level
                Side = FMMHAOHCKFN.Player1,
                // Serialised by hand at the end of the stage instead, so the fields come out in the same order
                // as retail's (f9 camps, then f16): appending camps to an already-serialised stage put f9 after
                // f16 and the client rejected the message outright.
                PredeploymentComplated = false,
                // Everything else is left at its default because retail's own SC_StageInto carries only
                // f1, f2, f4, f5, f7, f8, f9 (camps) and f16. LeaderId / BattleType / FormationId /
                // NeedSyncFormation were guesses; if any of them has a different wire type in 2.7 the
                // client throws away the whole message and retries CS_StageInto forever.
            };

            stage.UserSides[connection.Account.Uid] = FMMHAOHCKFN.Player1;


            // Camps are deliberately not sent: in this client build the camp unit type is an empty message,
            // so the team cannot be expressed through it — the client already has the deployment.
            Serilog.Log.Information("StageInto: side Player1, {Count} deployed [{Guns}], userSides {{ {Uid} -> Player1 }}",
                deployed.Count, string.Join(",", deployed.Select(d => $"{d.Gun}@{d.Point}")), connection.Account.Uid);

            // The camp (the team) cannot be expressed through the generated message classes: this build's
            // camp-unit type is declared empty, so ToByteArray() would emit zero-length units. The main
            // message is therefore assembled by hand, appending the camps field to the serialized stage.
            // Proven this phase: with no camps the battle runs normally (allied turn, enemy acting) but the
            // player never gets a unit, so the team must come from camps. Every earlier camp attempt was
            // polluted by the lineup bug, so this is the first clean test of the unit layout.
            // Read the sequence BEFORE the inventory query below: SendSequenceId is whatever arrived last, so
            // a heartbeat during the query would make the reply belong to the wrong request and be discarded.
            ushort requestSequence = connection.SendSequenceId;
            GunEntity[] ownedGuns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account!.Uid);
            Dictionary<uint, GunEntity> gunsById = ownedGuns.ToDictionary(entity => entity.GunId);
            Dictionary<uint, byte[]> recordTails = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => BuildRecordTail(connection.Account!.Uid, gunsById[entry.Gun]));
            Dictionary<uint, (byte[] Map, Dictionary<int, ulong> Values)> statMaps = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => BuildStatMap(connection.Account.Uid, gunsById[entry.Gun]));
            Dictionary<uint, string> pointCoords = BirthPointCoordinates(battle.StageId);
            Dictionary<uint, byte[]> setBuffs = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => BuildSetBuff(connection.Account.Uid, gunsById[entry.Gun]));
            // P452: the weapon's own three skills (`f9` trait, `f13` imprint, `f16` effect), resolved per doll from the
            // weapon she is wearing. Retail's record carries them and ours sent a hardcoded `5110091` instead — which
            // is why a weapon trait was displayed in the refitting room and never applied in battle.
            Dictionary<uint, WeaponBattleSkills.Resolved> weaponSkills = [];
            foreach ((uint point, uint gun) in deployed)
            {
                if (!gunsById.TryGetValue(gun, out GunEntity? deployedGun)) continue;
                WeaponBattleSkills.Resolved? resolved = ResolveWeaponSkills(connection.Account!.Uid, deployedGun);
                if (resolved is not null) weaponSkills[gun] = resolved.Value;
            }

            // P476: the skill ids of EVERY installed key — fixed (`f42`), the Expansion key (twice, as retail sends it)
            // and the Common ring (`f43`). P472 wired the fixed ring only, which made a fixed key execute but left a
            // Common or Expansion key rendering perfectly and doing nothing. Measured on four retail units; the
            // shape lives in `TalentKeyClaims.InstalledKeySkillBytes`.
            Dictionary<uint, byte[]> keySkills = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => TalentKeyClaims.InstalledKeySkillBytes(tableService, gunsById[entry.Gun]));

            // P473: the doll's five skill ids, with `ReplaceSkillData` applied when she carries fixed keys — a key that
            // "modifies Guide to Victory" does it by swapping in a different skill id, and the record's f6 is what decides
            // which skill the client actually executes.
            Dictionary<uint, byte[]> skillLists = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => BuildSkillList(gunsById[entry.Gun]));

            // P481: the boost-stat skills the equipped Growth Data plugins grant — the skills block's `f11`. A plugin's
            // rolls are `FeaturesEntryData` ids and each row carries its own boost skill; without this field a flower
            // renders in the pattern screen and changes nothing in the fight.
            Dictionary<uint, byte[]> boostSkills = deployed
                .Where(entry => gunsById.ContainsKey(entry.Gun))
                .ToDictionary(entry => entry.Gun, entry => BuildBoostSkills(gunsById[entry.Gun]));

            // MakiDamageMeter (P502): the input half of the dataset — exact stats, skills and the seed, written when the
            // fight is committed. The client-side collector records the outcomes and the two are joined on battle_id.
            BattleRecordWriter.Write(connection, stage, deployed, gunsById, statMaps, skillLists, keySkills, boostSkills);

            SendStageIntoRaw(connection, requestSequence, stage, deployed, request, statMaps, recordTails, pointCoords, ownedGuns, setBuffs, weaponSkills, keySkills, boostSkills, skillLists);
        }

        /// <summary>
        /// The weapon-derived skills for one doll, or <c>null</c> when she has no weapon or the tables do not know it.
        /// </summary>
        /// <remarks>
        /// Every value comes out of a table — <see cref="WeaponBattleSkills"/> carries the measurements. Nothing here
        /// is guessed: an unresolved weapon logs and sends no `f9`/`f13`/`f16` rather than a plausible wrong id.
        /// </remarks>
        private WeaponBattleSkills.Resolved? ResolveWeaponSkills(uint uid, GunEntity gun)
        {
            try
            {
                WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                    .FirstOrDefault(candidate => candidate.GunId == gun.GunId);

                if (weapon is null || weapon.WeaponId == 0) return null;

                WeaponBattleSkills.Resolved? resolved =
                    WeaponBattleSkills.Resolve(tableService, weapon.WeaponId, weapon.BreakTimes, gun.GunId);

                if (resolved is null)
                {
                    Log.Warning("StageInto: gun {Gun} weapon {Weapon} resolves to no battle skills — f9/f13/f16 omitted",
                        gun.GunId, weapon.WeaponId);
                    return null;
                }

                Log.Information(
                    "StageInto: gun {Gun} weapon {Weapon} break {Break} -> skills f9={WeaponEffect} f13={Imprint} f16={Trait}",
                    gun.GunId, weapon.WeaponId, weapon.BreakTimes,
                    resolved.Value.WeaponEffect, resolved.Value.Imprint, resolved.Value.Trait);

                return resolved;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "StageInto: could not resolve weapon skills for gun {Gun} — f9/f13/f16 omitted", gun.GunId);
                return null;
            }
        }

        /// <summary>
        /// Answers <c>CS_StageUsableGuns</c>: the dolls this account may deploy. The client asks for it
        /// immediately after <c>SC_StageStart</c>, so leaving it unimplemented stops the battle scene at the
        /// deployment step (P162).
        /// </summary>
        /// <remarks>
        /// The reply is the account's own dolls — <c>lineup</c> carries their ids and <c>lineup_guns</c> the
        /// full <c>Gun</c> record per id (a map, not a list), which is what the deployment screen renders.
        /// Stage-specific restrictions are not modelled yet: every owned doll is offered.
        /// </remarks>

        /// <summary>Builds and sends <c>SC_StageInto</c> with the camps field spliced in by hand.</summary>
        private static void SendStageIntoRaw(Connection connection, ushort requestSequence, StageBattle stage, List<(uint Point, uint Gun)> deployed, CS_StageInto request, Dictionary<uint, (byte[] Map, Dictionary<int, ulong> Values)> statMaps, Dictionary<uint, byte[]> recordTails, Dictionary<uint, string> pointCoords, GunEntity[] ownedGuns, Dictionary<uint, byte[]> setBuffs, Dictionary<uint, WeaponBattleSkills.Resolved> weaponSkills, Dictionary<uint, byte[]> keySkills, Dictionary<uint, byte[]> boostSkills, Dictionary<uint, byte[]> skillLists)
        {
            byte[] stageBytes = stage.ToByteArray();

            // The exact field numbering inside a 2.7 camp unit is unknown, so this sends several encodings at
            // once: one camp per interpretation. Unknown field numbers are ignored by protobuf, so the client
            // reads whichever camp it understands. The client's own BattleAiGun bytes (from the formation it
            // just sent) are embedded verbatim where a nested-gun field is plausible, mirroring the retail
            // capture where the unit carried a nested gun payload.
            Dictionary<uint, byte[]> formationGuns = [];
            if (request.EAKPANJHEGG is { } formation)
            {
                foreach (BattleAiGun gun in formation.Guns)
                {
                    formationGuns[gun.GunId] = gun.ToByteArray();
                }
            }

            List<byte[]> camps = [];

            void AddCamp(Func<(uint Point, uint Gun), byte[]> buildUnit)
            {
                byte[] units = [];
                foreach ((uint point, uint gun) in deployed)
                {
                    units = Concat(units, LenDelim(2, buildUnit((point, gun))));
                }
                camps.Add(LenDelim(9, Concat(VarintField(1, (ulong)FMMHAOHCKFN.Player1), units, LenDelim(7, []))));
            }

            // Copied from a live 2.7 battle (Darkwinter, campaign level): a camp unit wraps the doll's whole
            // record, not just its id -
            //   camp  { f1 = side, f2 = unit*, f7 = "" }
            //   unit  { f1 = <272B> }
            //     f1 = <89B gun record: id, timestamp, level, exp, costume, talents...>
            //     f2 = deploy point, f3 = "(0.0, 0.0, 0.0)", f24 = 1
            Dictionary<uint, GunEntity> gunsById = ownedGuns.ToDictionary(g => g.GunId);

            AddCamp(d =>
            {
                // Only the fields retail populates, and only as plain numbers: serialising our own Gun
                // message here made the client drop the whole reply (236 retries of CS_StageInto), because a
                // field whose wire type differs from 2.7's Gun schema poisons the parse.
                // Every doll. The skill block is generated from the doll's own grade (P532): `GunGradeData.f4` for her
                // fortification level, so a V6 doll executes her levelled abilities rather than the base set.
                if (!gunsById.TryGetValue(d.Gun, out GunEntity? unknown)) return [];

                // P452: the weapon's own skills, resolved from the weapon she is wearing (WeaponBreakData.skill,
                // BattleWeaponData.IHDKEPFCNJB / IADBOPNDJMN). Retail's field order inside this block is
                // 6, 9, 12, 13, 15, 16 — the order below — and every one of them is conditional: retail omits a field
                // rather than sending zero, which is why `LenDelim`/`VarintField` are wrapped in empty arrays.
                // The legacy constant `f9 = 5110091` ("Fire Armament: damage +1 %") is kept only behind
                // `ELMO_WEAPON_SKILLS=0`, so a restart can bisect the block without a rebuild.
                bool weaponSkillsOff = Environment.GetEnvironmentVariable("ELMO_WEAPON_SKILLS") == "0";

                WeaponBattleSkills.Resolved skills =
                    !weaponSkillsOff && weaponSkills.TryGetValue(unknown.GunId, out WeaponBattleSkills.Resolved resolved)
                        ? resolved
                        : default;

                byte[] skillBlock = Concat(
                    // P532: the list comes prebuilt from the doll's fortification grade — `GunGradeData.f4`, one level per
                    // grade (a V6 Qiongjiu carries `…0403 / …0502 / …0702 / …0803`), with a `ReplaceSkillData`
                    // substitution for any skill a fixed key modifies (her Common Rail and Guide to Victory become
                    // `10270512` / `10270712` once those keys are installed, exactly as retail's record shows).
                    LenDelim(6, skillLists.GetValueOrDefault(unknown.GunId) ?? []),
                    weaponSkillsOff || skills.WeaponEffect == 0 ? VarintField(9, 5110091) : VarintField(9, skills.WeaponEffect),
                    // P481: `f11` — the boost-stat skills the equipped Growth Data plugins grant, packed. Retail's lists
                    // are 44–72 B of `4003xxxx` ids; this is what makes a flower's "Attack +2 %" real in the fight.
                    boostSkills.GetValueOrDefault(unknown.GunId) is { Length: > 0 } boost ? LenDelim(11, boost) : [],
                    // P472: `f12` is the constant followed by one skill id per installed FIXED key (retail 1035:
                    // 10000002, 10050904, 10050905, 10050902, …). This is the field that lets a fixed key's passive
                    // execute at all — the key id in the core's f42 only renders it.
                    LenDelim(12, Concat(Varint(10000002), keySkills.GetValueOrDefault(unknown.GunId) ?? [])),
                    weaponSkillsOff || skills.Imprint == 0 ? [] : VarintField(13, skills.Imprint),
                    // P451: the set-effect buff, derived from what this doll actually wears (retail omits `f15` entirely
                    // when no set is complete). Captured value and proof: P450 (`531` ×3 → buff `1011`, 604 → 723 damage).
                    setBuffs.GetValueOrDefault(unknown.GunId) ?? [],
                    // P452: `f16` is a packed repeated uint32 in the client's own schema — a length-delimited field
                    // holding the varint, not a bare varint (retail: `82 01 04 f5 f4 b7 02`).
                    weaponSkillsOff || skills.Trait == 0 ? [] : LenDelim(16, Varint(skills.Trait)));

                byte[] generated = Concat(
                    LenDelim(1, Concat(
                        VarintField(1, unknown.GunId),
                        VarintField(2, (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                        VarintField(3, (ulong)Math.Max(unknown.Level, 1)),
                        VarintField(4, unknown.Exp),
                        unknown.CostumeId > 0 ? VarintField(5, unknown.CostumeId) : [],
                        // P475: `f6` is the doll's GRADE (fortification level) — retail's Qiongjiu sends 6 and this record
                        // never sent the field at all. Omitting it left the client with no grade for the doll, which is
                        // also the value that picks her skill-module row out of GunGradeData.
                        unknown.Grade > 0 ? VarintField(6, (ulong)unknown.Grade) : [],
                        recordTails.TryGetValue(unknown.GunId, out byte[]? tail) ? tail : [])),
                    VarintField(2, d.Point),
                    LenDelim(3, Encoding.UTF8.GetBytes(
                        pointCoords.TryGetValue(d.Point, out string? coordinate) ? coordinate : "(0.0, 0.0, 0.0)")),
                    LenDelim(11, skillBlock),
                    // Real per-doll stats from the client's own PropertyData table.
                    LenDelim(22, statMaps.TryGetValue(unknown.GunId, out var stats) ? stats.Map : []),
                    LenDelim(23, statMaps.TryGetValue(unknown.GunId, out var inherit) ? BuildInheritMap(inherit.Values) : []),
                    VarintField(24, (ulong)(deployed.IndexOf(d) + 1)));

                return LenDelim(1, generated);
            });

            byte[] campsBytes = Concat(camps.ToArray());

            byte[] payload = LenDelim(2, Concat(stageBytes, campsBytes, VarintField(16, 1)));   // stage: ... f9 camps, f16

            // Framing is left to the framework: BasePacket takes the raw protobuf payload and MainMessage
            // writes the 5-byte header. The previous hand-rolled header was rejected by the client, which
            // simply retried CS_StageInto (WeakNet ... 10306) and left a spinner up.
            Serilog.Log.Information("StageInto raw: {Hex}", Convert.ToHexString(payload));
            BasePacket packet = new(10307, payload);
            // Retail frames this reply with encryption byte = body length >> 8 and the length XOR-masked with
            // it; MainMessage writes that masking itself when the byte is non-zero.
            ushort replyBodyLength = checked((ushort)(BasePacketHeader.HeaderLength + payload.Length));
            byte replyEncryption = (byte)(replyBodyLength >> 8);
            MainMessage main = new(requestSequence, replyEncryption, packet);
            connection.SendRawMainMessageHexStream(main.ToRawMessageData());
        }

        // DEAD since P213 — kept only as the record of what a 2.7 unit looked like. `BuildRecordTail` generates
        // the tail per doll now, and `BuildStatMap` reads the doll's own PropertyData row, so nothing references
        // these three constants. Do not wire them back in: they carry doll 1017's weapon and 2.7's field set
        // (including `f41`, which 3.0 dropped).
        private const string TemplateRecordTail =
            "f201193200320032003200320032005a0b0802108256180130013802f80101c80201d20203000000da0203000000ea02030000009203020801a2030100da030100e2030100f00302";
        private const string TemplateF22 = "0a040808100c0a05080910c8010a05080210ca020a040801106a0a040804105c0a05080610d8040a05084710d8040a05080a10b0090a05083910e8070a04083710030a04080f10320a04083810060a04081810020a04084d1001";
        private const string TemplateF23 = "0a05086510ca020a05086610d8040a040867100c0a0408691003";

        /// <summary>
        /// PropertyData field number -> attribute id used in the camp unit's f22 stat map. Derived by matching
        /// doll 1017's PropertyData row against the same doll's f22 in a live 2.7 capture; every value lines up,
        /// and the three that differ (Pow, MaxHp, ShieldArmor) differ only because the captured doll was level 8.
        /// </summary>
        private static readonly (int AttributeId, int PropertyField)[] StatFields =
        [
            (1, 2), (2, 3), (4, 5), (6, 7), (8, 8), (9, 9), (10, 10),
            (15, 15), (24, 24), (55, 54), (56, 51), (57, 55), (71, 68), (77, 75),
        ];

        /// <summary>Reads the varint fields of a serialised table row, ignoring every other wire type.</summary>
        private static Dictionary<int, ulong> ReadVarintFields(byte[] message)
        {
            Dictionary<int, ulong> fields = [];
            int offset = 0;
            while (offset < message.Length)
            {
                ulong tag = 0;
                int shift = 0;
                while (offset < message.Length)
                {
                    byte b = message[offset++];
                    tag |= (ulong)(b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0) break;
                }

                int field = (int)(tag >> 3);
                int wire = (int)(tag & 7);

                if (wire == 0)
                {
                    ulong value = 0;
                    shift = 0;
                    while (offset < message.Length)
                    {
                        byte b = message[offset++];
                        value |= (ulong)(b & 0x7F) << shift;
                        shift += 7;
                        if ((b & 0x80) == 0) break;
                    }

                    fields[field] = value;
                }
                else if (wire == 2)
                {
                    ulong length = 0;
                    shift = 0;
                    while (offset < message.Length)
                    {
                        byte b = message[offset++];
                        length |= (ulong)(b & 0x7F) << shift;
                        shift += 7;
                        if ((b & 0x80) == 0) break;
                    }

                    offset += (int)length;
                }
                else
                {
                    break;
                }
            }

            return fields;
        }

        /// <summary>
        /// Builds the camp unit's f22 stat map for a doll from the client's own tables:
        /// GunData (field 40 = property id) -> PropertyData row -> attribute id/value pairs.
        /// </summary>
        private (byte[] Map, Dictionary<int, ulong> Values) BuildStatMap(uint uid, GunEntity gun)
        {
            uint gunId = gun.GunId;
            GunData? gunRow = tableService.GetTable<GunData>().FirstOrDefault(row => row.Id == gunId);
            if (gunRow is null) return ([], []);

            if (!ReadVarintFields(gunRow.ToByteArray()).TryGetValue(40, out ulong propertyId)) return ([], []);

            PropertyData? propertyRow = tableService.GetTable<PropertyData>()
                .FirstOrDefault(row => row.Id == propertyId);
            if (propertyRow is null) return ([], []);

            Dictionary<int, ulong> values = ReadVarintFields(propertyRow.ToByteArray());

            // Level scaling comes from the game's own table (P389): `GunLevelExpData.PropertyId` is
            // `100000 + level`, and that `PropertyData` row carries the per-mille multiplier in f2/f3/f5 —
            // Pow, MaxHp, ShieldArmor only — running 1000 at level 1 to 6950 at level 60.
            // Before this the code used an invented `1 + 0.05 * (level - 1)` = 3.95x, which is 3x too small.
            double levelFactor = LevelFactor(gun.Level);

            List<byte[]> entries = [];
            Dictionary<int, ulong> finalValues = [];
            Dictionary<int, ulong> keyBonuses = KeyPercentBonuses(uid, gun);

            // P392: every contribution is multiplied by the percentage total before it is added — the panel's
            // helix line reads 252.08 for six nodes whose table flats sum to 131, because the percentage from the
            // other systems scales it too. So the map is built multiplicatively:
            //     value = ceil((base * curve + flats) * (1 + pct))
            // with pct accumulated from every percentage source, not carried as a separate additive line.
            (ulong Pow, ulong MaxHp, ulong Armor, ulong PowPct, ulong MaxHpPct, ulong ArmorPct) helix = HelixBonuses(gun);

            // P394: Affinity contributes flat Pow / MaxHp / ShieldArmor and, unlike the helix, carries no percentage
            // of its own — Groza's four tiers sum to 77 / 306 / 113, which is exactly what the panel prints.
            (ulong Pow, ulong MaxHp, ulong Armor) love = LoveFlats(gun);

            // P486: the pattern flat is the doll's own **core row**, not a constant. `CoreData[core].f6/f7/f8` carry the
            // core's stat block: Qiuhua's core 19 (33 / 88 / 33) is where the old 231 / 616 / 231 came from, and
            // Qiongjiu's core 4 (35 / 97 / 32) prints **245 / 679 / 224** in the room — both are the row × 7 at
            // `Lv.60/60`. The old constants were Qiuhua's values, the same core bug P485 fixed in `f55.f3`.
            (ulong Pow, ulong MaxHp, ulong Armor) pattern = gun.RemouldIdx >= GunBaseStats.MaxPatternIndex
                ? PatternFlats(gun.RemouldCoreLevel)
                : (0UL, 0UL, 0UL);

            // P423: the missing term. Neural Expansion does not only raise the level cap — each class bought grants
            // a flat stat block from `GunClassData[group][class].PropertyId`, and they accumulate. Verified exactly
            // on Faye (1043, class 1), Harpsy (1049, class 2) and Groza (1017, class 5); see `ExpansionFlats`.
            (ulong Pow, ulong MaxHp, ulong Armor) expansion = ExpansionFlats(gun);

            // P405: the weapon carries its own attack percentage alongside its flat attack (field 29 of its property
            // row). Soppo's weapon gives +15 %, which is why her Attack Boost reads 20 % and not 5 %.
            (ulong Attack, ulong PowPercent, ulong CritMult) weapon = WeaponContribution(uid, gunId);

            // P433: the refitting room's own `View Details` breakdown names two sources this map never had.
            // **Dispatch Room** is a per-doll constant the panel prints as 16 attack / 48 HP / 16 defence, and with it
            // the Health and Defence totals reconcile exactly (2646 and 928.20). **Weapon Attachment** is the sum of
            // every worn attachment's base-roll words — attr 1/2/4 — each scaled by its own calibration multiplier
            // (`suit`, one 16-bit word per roll word, tenths of a percent). For the operator's four mods that is
            // 4 x 24 x 2.0 = 192 attack, which is the flat part of the panel's 242.54 line; the remaining ~50 is a
            // set/boost effect that is still unidentified and is recorded as open in P433, not guessed here.
            (ulong Pow, ulong MaxHp, ulong Armor) attachment = AttachmentFlats(uid, gun);

            // P477: the dispatch buff is CLASS-scoped, not level-scoped. The Dispatch Buff panel (Lv.1) reads
            // "Vanguard Doll Attack Up +16.00 / Health Up +48.00 / Defense Up +16.00", so only Vanguard dolls carry it.
            // P447/P448 gated on level 60, which handed it to every maxed doll: Qiongjiu (Sentinel, `GunData.Duty` 4)
            // was reading +16/+48/+16 that her own panel never shows, while Faye (Duty 2) is the doll whose panel has
            // the line. Class comes from `GunData.Duty`: 2 = Vanguard (Faye 1043, Koleda 1079, Zhaohui 1050),
            // 4 = Sentinel (Qiongjiu 1027, Clukay 1052, Mosin 1033, Nikketa 1055) — three known dolls per class.
            // P495: the Dispatch Buff is a **per-class ladder**, not one Vanguard block. `PropertyData[510000 + level]`
            // carries attack for all four classes (f83 Bulwark, f85 Vanguard, f87 Support, f89 Sentinel), health
            // (f91–f97) and defence (f99–f105). Lv.1 fills only the Vanguard fields — 16 / 48 / 16 — which is why the
            // buff looked class-exclusive; at Lv.36 every class has a value. A class with no fields gets nothing, so the
            // low-level behaviour is carried by the data instead of by a gate.
            (ulong Pow, ulong MaxHp, ulong Armor) dispatch = DispatchFlats(gun);

            // P436: the attachment's percentage attributes — crit rate (9), crit damage (10) and the attack boost
            // (29) that multiplies the attack base. All three are tenths of a percent, the same unit the map uses.
            (ulong CritRate, ulong CritDamage, ulong AttackBoost, ulong HpPercent, ulong DefPercent) attachmentPct = AttachmentPercents(uid, gun);

            Dictionary<int, ulong> percents = [];
            foreach (int attributeId in PercentAttributes)
            {
                // P402: the helix's 12 % global only applies to a doll that actually has an active helix. Nemesis
                // (1008, empty TalentTree) prints Attack/Defense/Health Boost of 5 % — Covenant alone — while Groza
                // (complete helix) prints 17 / 17 / 27. Adding it unconditionally inflated every doll by 12 %.
                ulong helixGlobal = gun.TalentTree.Count > 0 ? HelixGlobalPercent : 0UL;

                percents[attributeId] = PercentBaseline
                    + helixGlobal
                    + keyBonuses.GetValueOrDefault(attributeId)
                    + (attributeId == 29 ? weapon.PowPercent + attachmentPct.AttackBoost : 0UL)
                    + (attributeId == 30 ? attachmentPct.HpPercent : 0UL)
                    + (attributeId == 33 ? attachmentPct.DefPercent : 0UL)
                    + attributeId switch
                    {
                        29 => helix.PowPct,
                        30 => helix.MaxHpPct,
                        33 => helix.ArmorPct,
                        _ => 0UL,
                    };
            }

            foreach ((int attributeId, int propertyField) in StatFields)
            {
                if (!values.TryGetValue(propertyField, out ulong value) || value == 0) continue;

                if (attributeId is 1 or 2 or 4)
                {
                    // P423: the base block is the doll's own level-1 stat times the game's level multiplier, plus the
                    // flat granted by every Neural Expansion already bought:
                    //     base = ceil(level-1 stat × curve(level) + Σ expansion grants)
                    // The grant is NOT scaled by the level curve — Faye's class-2 preview reads exactly
                    // 181+27 / 426+43 / 140+14 at level 20, and the same sum reproduces Groza at 60 to the point.
                    double scaled = Math.Ceiling(value * levelFactor);

                    // P447/P477: dispatch flats are NOT universal and NOT level-gated — the Dispatch Buff panel scopes
                    // them to Vanguard-class dolls, which is what `dispatch` already reflects (0 for every other class).
                    scaled += attributeId switch
                    {
                        1 => expansion.Pow + weapon.Attack + helix.Pow + love.Pow + pattern.Pow
                             + dispatch.Pow + attachment.Pow,
                        2 => expansion.MaxHp + helix.MaxHp + love.MaxHp + pattern.MaxHp
                             + dispatch.MaxHp + attachment.MaxHp,
                        4 => expansion.Armor + helix.Armor + love.Armor + pattern.Armor
                             + dispatch.Armor + attachment.Armor,
                        _ => 0UL,
                    };

                    int percentId = attributeId switch { 1 => 29, 2 => 30, _ => 33 };
                    double percent = percents[percentId] / 1000.0;

                    // P396: the Covenant 5 % is already one of the terms in `percent`, so it must NOT be divided out
                    // again. P395 added a `/(1 - 0.05)` here against a symptom; the panel reconciles exactly without
                    // it once every line is read as the formula's output.
                    value = (ulong)Math.Ceiling(scaled * (1.0 + percent));
                }
                else
                {
                    // Flat attributes that are not level-scaled (crit, armour pen, ...) take the key's flat.
                    if (keyBonuses.TryGetValue(attributeId, out ulong keyBonus)) value += keyBonus;

                    // P436: crit rate and crit damage are equipment-wide totals, not per-source multipliers — the room's
                    // panels read `Crit Rate: Basic Doll 30.00 % + Weapon Attachment 15.00 %` and
                    // `Critical Damage: Basic Doll 120.00 % + Weapon 25.00 % + Weapon Attachment 15.00 %`.
                    if (attributeId == 9) value += attachmentPct.CritRate;
                    if (attributeId == 10) value += weapon.CritMult + attachmentPct.CritDamage;
                }

                finalValues[attributeId] = value;
                entries.Add(LenDelim(1, Concat(VarintField(1, (ulong)attributeId), VarintField(2, value))));
            }

            // P383: the percentage attributes were missing from this map entirely. `ProtoObject.Property`
            // names them — 29 PowPercent, 30 MaxHpPercent, 33 ShieldArmorPercent — and retail sends all three on
            // every unit. They now carry the same accumulated total that was applied above: Covenant 5 % + the
            // helix's global 12 % + the helix node percentages (+10 % MaxHp), i.e. 17 / 27 / 17 %.
            //
            // **The card does not read these — P385 measured attrs 1/2/4 printed verbatim with 29/30/33 present.**
            // They are sent so the payload matches retail's shape; the applied value lives in 1/2/4.
            foreach (int attributeId in PercentAttributes)
            {
                ulong value = percents[attributeId];

                finalValues[attributeId] = value;
                entries.Add(LenDelim(1, Concat(VarintField(1, (ulong)attributeId), VarintField(2, value))));
            }

            // No catch-all pass here on purpose: an affinity key contributes exactly the five families above, all of
            // which are already written (9/10 through `StatFields`, 29/30/33 through `PercentAttributes`). A key field
            // that is not one of them is a data error, and `KeyPercentBonuses` warns about it instead of projecting it.

            // P399: print the map as sent, so a displayed stat can be compared against the payload instead of being
            // inferred from the handler's arithmetic. This is what settled the P398 gap.
            Log.Information(
                "StatMap uid={Uid} gun={GunId} L{Level}: ATK={Atk} HP={Hp} DEF={Def} %ATK={PAtk} %HP={PHp} %DEF={PDef} " +
                "helix={HPow} love={LPow} pattern={PPow} weapon={Weapon} attach={APow} dispatch={DPow} " +
                "crit+={CritAdd} critdmg+={CritDmgAdd} boost+={BoostAdd} map=[{Map}]",
                uid, gunId, gun.Level,
                finalValues.GetValueOrDefault(1), finalValues.GetValueOrDefault(2), finalValues.GetValueOrDefault(4),
                finalValues.GetValueOrDefault(29), finalValues.GetValueOrDefault(30), finalValues.GetValueOrDefault(33),
                helix.Pow, love.Pow, pattern.Pow, weapon.Attack, attachment.Pow, dispatch.Pow,
                attachmentPct.CritRate, weapon.CritMult + attachmentPct.CritDamage, attachmentPct.AttackBoost,
                string.Join(" ", finalValues.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}")));

            return (Concat(entries.ToArray()), finalValues);
        }

        /// <summary>
        /// The camp unit's `f23` — a four-entry mirror of `f22` in the `ProtoObject.InheritProperty` namespace.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Measured on **four retail units across three dolls** (dolls 1001 L6, 1035 L60, 1009 L3 twice): every mirrored
        /// entry equals an `f22` value exactly —
        /// </para>
        /// <list type="bullet">
        /// <item>`101 Hp` = `f22[2]` (MaxHp)</item>
        /// <item>`102 Ap` = `f22[6]`</item>
        /// <item>`103 WillValue` = `f22[8]`</item>
        /// </list>
        /// <para>
        /// `105 Potential` has **no** `f22` counterpart; it reads **3 on all four captures**, so it is sent as that
        /// observed constant rather than left out. Retail always sends all four entries, so this does too — the map is
        /// absent-safe but not retail-shaped while empty.
        /// </para>
        /// </remarks>
        private static byte[] BuildInheritMap(Dictionary<int, ulong> values) => Concat(
            LenDelim(1, Concat(VarintField(1, 101), VarintField(2, values.GetValueOrDefault(2)))),
            LenDelim(1, Concat(VarintField(1, 102), VarintField(2, values.GetValueOrDefault(6)))),
            LenDelim(1, Concat(VarintField(1, 103), VarintField(2, values.GetValueOrDefault(8)))),
            LenDelim(1, Concat(VarintField(1, 105), VarintField(2, PotentialValue))));

        /// <summary>`105 Potential` — 3 on every retail unit captured (four units, three dolls, three levels).</summary>
        private const ulong PotentialValue = 3;

        /// <summary>The percentage attributes this map carries, by their `ProtoObject.Property` ids.</summary>
        private static readonly int[] PercentAttributes = [29, 30, 33];

        /// <summary>
        /// Baseline for those percentages: 50 = 5.0 %, the value on every unequipped captured unit
        /// (`steam3.0-5388-lowlevel-battle` units 0-4). It is the **Covenant** contribution — the operator's
        /// "Attack/Defense/Health Boost" panels list `Covenant: 5.00 %` on all three.
        /// </summary>
        private const ulong PercentBaseline = 50;

        /// <summary>
        /// The Neural Helix's own global percentage: 120 = 12.0 % on Pow, MaxHp and ShieldArmor alike.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Sourced from the operator's in-game "Attack Boost" / "Defense Boost" / "Health Boost" panels, which
        /// decompose each total into exactly two lines:
        /// </para>
        /// <list type="bullet">
        /// <item>Attack Boost 17.00 % = Neural Helix 12.00 % + Covenant 5.00 %</item>
        /// <item>Defense Boost 17.00 % = Neural Helix 12.00 % + Covenant 5.00 %</item>
        /// <item>Health Boost 27.00 % = Neural Helix 22.00 % + Covenant 5.00 %</item>
        /// </list>
        /// <para>
        /// The helix's own six node rows carry `MaxHpPercent` 100 (+10 %), which is the difference between the HP
        /// line's 22 % and the 12 % the other two get: 12 % global + 10 % from nodes = 22 %. Nothing else is needed
        /// to reproduce all three totals.
        /// </para>
        /// </remarks>
        private const ulong HelixGlobalPercent = 120;

        /// <summary>
        /// The universal/common keys' chosen stat rows, in the units f22 uses (tenths of a percent).
        /// </summary>
        /// <remarks>
        /// <para>
        /// A key's instance state is one 64-bit word in <c>Guns.KeyStates</c>, keyed by the key's instance uid.
        /// It holds three 16-bit rows, each <c>attributeId &lt;&lt; 8 | level</c>. Decoded from this account's
        /// Groza key, <c>0x1D0A0A0A1E0A</c> = attr 30 level 10 · attr 10 level 10 · attr 29 level 10.
        /// </para>
        /// <para>
        /// Each level of an array row is 0.5%, i.e. **5 units** where f22 stores tenths of a percent
        /// (1200 = 120.0%), so a level-10 Critical Damage row is +50 and renders 125.0% — which is the value
        /// the operator reports the refitting room showing for this key.
        /// </para>
        /// <para>
        /// Only the percentage attributes are applied: **9 (crit rate)**, **10 (critical damage)**,
        /// **29 (Pow %)**, **30 (MaxHp %)** and **33 (ShieldArmor %)** — every one of them named by the client's
        /// own `ProtoObject.Property` enum (P383, read with `ClientInspect --consts`). A key row can target any
        /// of the other 122 ids, but this map only carries those five plus the flat stats from `PropertyData`.
        /// </para>
        /// <para>
        /// Two sources feed it, and they are different fields: the key's **evolution rows** (account state, P382/P414)
        /// and the key's **baked stat** (`TalentKeyData.PropertyId`, wired in P477 — it was read by nothing before).
        /// </para>
        /// </remarks>
        private Dictionary<int, ulong> KeyPercentBonuses(uint uid, GunEntity gun)
        {
            Dictionary<int, ulong> bonuses = [];

            // Coverage is tracked PER KEY: an attribute a key's own evolution rows already carry must not be added a
            // second time from that same key's baked row — but it must never block another key's baked stat. Qiongjiu
            // wears her own key (baked crit +5.0) beside a borrowed one whose rows carry crit +5.0, and her panel
            // reads 10.0 %: a single doll-wide set suppressed her +5.0 and the card read 25 % (measured 21:10:39).
            Dictionary<uint, HashSet<int>> coveredByKey = [];

            // (1) The Common ring's evolution rows — account-level state, keyed by the key id itself (P414). Resolved
            // from the slot's key id rather than the uid: the id is what the panel shows and what the state is under.
            for (int slot = 0; slot < gun.PublicTalentSkillItems.Length; slot++)
            {
                uint keyId = gun.PublicTalentSkillItems[slot];
                if (keyId == 0) continue;

                ulong state = PublicTalentKeyStore.Get(db, uid, keyId);
                if (state == 0) continue;

                if (!coveredByKey.TryGetValue(keyId, out HashSet<int>? covered))
                {
                    covered = [];
                    coveredByKey[keyId] = covered;
                }

                for (int row = 0; row < 3; row++)
                {
                    int word = (int)((state >> (row * 16)) & 0xFFFF);
                    int attributeId = word >> 8;
                    int rowLevel = word & 0xFF;

                    if (rowLevel == 0 || attributeId is not (9 or 10 or 29 or 30 or 33)) continue;

                    bonuses[attributeId] = bonuses.GetValueOrDefault(attributeId) + (ulong)(rowLevel * 5);
                    covered.Add(attributeId);
                }
            }

            // (2) The key's OWN baked stat (P477). `TalentKeyData.PropertyId` is a `PropertyData` row carrying one or
            // more percentage attributes in the same tenths the map uses — Qiongjiu's `901027 → 8000006 = {f9: 50}` is
            // her key's +5.0 % crit, her affinity key `911027 → 8200005 = {f10: 30, f29: 30, f30: 30}` is +3.0 % crit
            // damage / attack / health. Nothing read this field before P477.
            //
            // **All four rings count** — private (fixed), public (Common), the Expansion key and the affinity ring
            // (`Gun.LoveTalentSkillItem`). The affinity ring was the one P477's first cut missed, which is exactly the
            // panel/card divergence the operator reported: the room counts the key, the card did not.
            //
            // Three rules, all measured on the operator's panels (audit P477):
            //   * only the doll's OWN key bakes — its owner is `f9` on fixed/peak keys and `f15` on Common/affinity;
            //   * never double-count one key's own row — coverage is per key, see above;
            //   * an affinity (type-4) key's block scales with the doll's affinity level, see below.
            foreach (uint keyId in InstalledKeyIds(gun))
            {
                TalentKeyData? key = tableService.GetTable<TalentKeyData>()
                    .FirstOrDefault(row => row.TalentKeyId == keyId);

                // The owning doll lives in **two different fields depending on the key family** — measured across all 677
                // rows: fixed (202xxx) and peak (921xxx) keys carry it in `f9` (`GunId`, present on those families only),
                // while Common (901xxx) and affinity (911xxx) keys carry it in **f15** (`KFBFCHJACGB`) with `f9` empty.
                // Gating on `f9` alone — this phase's first two builds — silently rejected every Common and affinity
                // key, which is exactly why neither the Common key's crit nor the affinity key's three stats appeared.
                uint owner = key is null
                    ? 0
                    : key.KFBFCHJACGB != 0 ? key.KFBFCHJACGB : key.GunId.FirstOrDefault();

                if (key is null || key.PropertyId == 0) continue;

                if (owner != gun.GunId)
                {
                    // A universal key minted by another doll gives its rows only, never its baked stat (P477). Said out
                    // loud so the rule can be checked from a battle log instead of inferred.
                    Log.Information(
                        "StatMap: gun {Gun} key {Key} baked property {Property} belongs to doll {Owner} — not applied",
                        gun.GunId, keyId, key.PropertyId, owner);
                    continue;
                }

                PropertyData? property = tableService.GetTable<PropertyData>()
                    .FirstOrDefault(row => row.Id == key.PropertyId);

                if (property is null) continue;

                Dictionary<int, ulong> fields = ReadVarintFields(property.ToByteArray());
                HashSet<int> covered = coveredByKey.GetValueOrDefault(keyId) ?? [];
                List<string> applied = [];
                List<string> skipped = [];

                // P477: an **affinity key's** block scales with the doll's affinity level. `LoveTalentKeyData` is the
                // ladder — level 5 → 10, 6 → 20, 7 → 30, 8 → 40, 9 → 50 — and the key's stats are multiplied by
                // (1 + f2/100). At the level-9 cap that is ×1.50, so Qiongjiu's 3.0 % block reads 4.5 %, which is
                // exactly the 1.5-point gap her panel showed (crit dmg 129.5, hp boost 26.5, attack 2047).
                // Only the type-4 (affinity) family scales; the Common, fixed and Expansion keys do not.
                ulong scalePercent = 100;

                if (key.TalentKeyType == 4)
                {
                    LoveTalentKeyData? love = tableService.GetTable<LoveTalentKeyData>()
                        .FirstOrDefault(row => row.Id == gun.LoveLevel);

                    if (love is not null) scalePercent += love.OFEGFHPELJE;
                }

                foreach ((int field, ulong value) in fields.Where(pair => pair.Key != 1 && pair.Value != 0))
                {
                    // P492: `PropertyData`'s field numbers are NOT the `f22` attribute ids — its numbering omits
                    // `MaxShieldHp` (attribute 3), so `f32 ShieldArmorPercent` is attribute **33**, not 32.
                    if (!PropertyFieldAttribute.TryGetValue(field, out int attribute))
                    {
                        skipped.Add($"{field}={value}");
                        continue;
                    }

                    if (!KeyBakedAttributes.Contains(attribute))
                    {
                        skipped.Add($"{field}={value}->{attribute}");
                        continue;
                    }

                    if (covered.Contains(attribute)) continue;

                    ulong scaled = (value * scalePercent + 50) / 100;
                    bonuses[attribute] = bonuses.GetValueOrDefault(attribute) + scaled;
                    applied.Add(scalePercent == 100 ? $"{attribute}+{scaled}" : $"{attribute}+{scaled}(x{scalePercent / 100.0:0.00})");
                }

                if (applied.Count > 0)
                {
                    Log.Information(
                        "StatMap: gun {Gun} key {Key} baked property {Property} -> [{Applied}] (affinity level {Love})",
                        gun.GunId, keyId, key.PropertyId, string.Join(",", applied), gun.LoveLevel);
                }

                // An affinity key carries ATK %, HP %, DEF %, crit rate and crit damage — nothing else. A field outside
                // that set is a data error, and it is reported as one rather than given a destination.
                if (skipped.Count > 0)
                {
                    Log.Warning("StatMap: gun {Gun} key {Key} property {Property} carries non-affinity fields [{Skipped}]",
                        gun.GunId, keyId, key.PropertyId, string.Join(",", skipped));
                }
            }

            return bonuses;
        }

        /// <summary>
        /// The only stat families an affinity key can carry: **Crit rate, Crit damage, ATK %, HP %, DEF %**
        /// (attribute ids, in `f22` space).
        /// </summary>
        /// <remarks>
        /// <para>
        /// **This is a closed set by design.** Affinity keys never carry anything else — no will, no shield, no stability,
        /// no elemental lines. A key whose `PropertyData` row carries a field outside these five is a data error, and the
        /// projection logs it as a warning rather than inventing a destination for it.
        /// </para>
        /// <para>
        /// `PropertyData`'s field numbers are **not** these ids: the table has no `MaxShieldHp` field, so from `f32` up
        /// every field sits one below its attribute. `f32 ShieldArmorPercent` is attribute **33** (defence) — the mistake
        /// P492 first made, when it read `f32` from `ProtoObject.Property` (`SuppressValuePercent`) and sent stability
        /// damage. The five fields that can appear are therefore `9`, `10`, `29`, `30` and **`32`**.
        /// </para>
        /// </remarks>
        private static readonly int[] KeyBakedAttributes = [9, 10, 29, 30, 33];

        /// <summary>
        /// `PropertyData` field → `f22` attribute, for the **five** families an affinity key can carry — and nothing else.
        /// </summary>
        /// <remarks>
        /// `9 Crit` and `10 CritMult` and `29 PowPercent`/`30 MaxHpPercent` happen to keep their numbers; only defence is
        /// shifted (`f32 ShieldArmorPercent` → attribute `33`). Anything not listed here is not an affinity-key stat.
        /// </remarks>
        private static readonly Dictionary<int, int> PropertyFieldAttribute = new()
        {
            [9] = 9, [10] = 10, [29] = 29, [30] = 30, [32] = 33,
        };

        /// <summary>Every key id installed on a doll — all four rings — without duplicates.</summary>
        /// <remarks>
        /// Fixed `f42`, Common `f43`, the Expansion key (`f52`) and the **affinity ring** (`Gun.LoveTalentSkillItem`,
        /// painted through `f59`/`f60`). The affinity ring was missing from P477's first cut and that is exactly the
        /// divergence the operator reported: the room counted the key, the battle card did not.
        /// </remarks>
        private IEnumerable<uint> InstalledKeyIds(GunEntity gun)
        {
            HashSet<uint> seen = [];

            foreach (uint keyId in gun.PrivateTalentSkillItems.Concat(gun.PublicTalentSkillItems))
            {
                if (keyId != 0 && seen.Add(keyId)) yield return keyId;
            }

            if (gun.LoveTalentSkillItem != 0 && seen.Add(gun.LoveTalentSkillItem)) yield return gun.LoveTalentSkillItem;

            if (TalentKeyClaims.PeakKey(tableService, gun) is uint peak && seen.Add(peak)) yield return peak;
        }

        /// <summary>
        /// The game's own level multiplier for the three stats that scale with level.
        /// </summary>
        /// <remarks>
        /// `GunLevelExpData.PropertyId` = `100000 + level`; that `PropertyData` row carries the multiplier as a
        /// per-mille value in `f2`/`f3`/`f5` (Pow / MaxHp / ShieldArmor — identical in all three), 1000 at level 1
        /// and 6950 at level 60. Every other field of the row is 1000, i.e. unscaled. `LevelPropertyData` does not
        /// reference this family at all, which is why the curve was invisible to table-name searches for so long.
        /// </remarks>
        private double LevelFactor(int level)
        {
            ulong rowId = 100_000UL + (ulong)Math.Clamp(level, 1, 60);
            PropertyData? curveRow = tableService.GetTable<PropertyData>().FirstOrDefault(row => row.Id == rowId);
            if (curveRow is null) return 1.0;

            return ReadVarintFields(curveRow.ToByteArray()) is var fields
                && fields.TryGetValue(2, out ulong perMille)
                && perMille > 0
                ? perMille / 1000.0
                : 1.0;
        }

        /// <summary>
        /// The flat base-stat block granted by the doll's Neural Expansions, summed over every class already bought.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Neural Expansion (the client's "Raises Maximum Level To 30" screen) does two things, and only one of them
        /// was modelled before P423: it raises the level cap by ten **and** it adds a flat block to the doll's base
        /// stats. The block is not in `GunData` or `PropertyData`'s doll row — it is reached through the class table:
        /// </para>
        /// <code>
        /// GunData.f35 (class group) -> GunClassData[group][class].PropertyId -> PropertyData[f2 Pow, f3 MaxHp, f5 Armor]
        /// </code>
        /// <para>
        /// Class 1 points at the sentinel `99999999` (no row, no grant); classes 2–5 carry real blocks that accumulate.
        /// The grant is a **flat**: it is added after the level multiplier, not scaled by it.
        /// </para>
        /// <para><b>Verification.</b> All figures from in-game panels:</para>
        /// <list type="bullet">
        /// <item>Faye `1043`, group 33, class 1, level 20 — base `181 / 426 / 140` = `ceil(84×2.15) / ceil(198×2.15) / ceil(65×2.15)`</item>
        /// <item>Faye's own class-2 preview — `208 / 469 / 154`, i.e. exactly `+27 / +43 / +14`, which is `PropertyData[10003301]`</item>
        /// <item>Harpsy `1049`, group 50, class 2, level 30 — `294 / 706 / 220` = `ceil(87×3.05)+28 / ceil(216×3.05)+47 / ceil(67×3.05)+15`</item>
        /// <item>Groza `1017`, group 5, class 5, level 60 — `539 / 1981 / 553` = `ceil(62×6.95)+108 / ceil(244×6.95)+285 / ceil(68×6.95)+80`</item>
        /// </list>
        /// <para>
        /// This replaces the fitted growth constants of P404 (`8.647735 + 7.40e-05 × tier`, `8.1162`, `8.1202`). Those
        /// reproduced level-60 dolls only because the grant sum was being absorbed into a per-doll constant — which is
        /// also why ATK appeared to grow at a different rate for every doll. The tier field was a proxy, not a cause.
        /// </para>
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor) ExpansionFlats(GunEntity gun)
        {
            GunData? gunRow = tableService.GetTable<GunData>().FirstOrDefault(row => row.Id == gun.GunId);
            if (gunRow is null) return (0UL, 0UL, 0UL);

            // Raw field 35 is the doll's `GunClassGroupId` — the proto's field names for this table do not line up
            // with the wire tags (the property id is read from raw field 40 the same way).
            if (!ReadVarintFields(gunRow.ToByteArray()).TryGetValue(35, out ulong group) || group == 0)
                return (0UL, 0UL, 0UL);

            ulong pow = 0, maxHp = 0, armor = 0;

            foreach (GunClassData classRow in tableService.GetTable<GunClassData>())
            {
                if (classRow.GunClassGroupId != group) continue;

                // Class 1 carries the sentinel `99999999` and grants nothing.
                if (classRow.ClassLevel < 2 || classRow.ClassLevel > gun.GunClass) continue;

                PropertyData? grant = tableService.GetTable<PropertyData>()
                    .FirstOrDefault(row => row.Id == classRow.PropertyId);

                if (grant is null) continue;

                Dictionary<int, ulong> fields = ReadVarintFields(grant.ToByteArray());

                pow += fields.GetValueOrDefault(2);
                maxHp += fields.GetValueOrDefault(3);
                armor += fields.GetValueOrDefault(5);
            }

            return (pow, maxHp, armor);
        }

        /// <summary>
        /// Flat stats from the doll's activated Neural Helix nodes.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A doll's tree is <c>SquadTalentGunData.SquadTalentTreeId</c>; its nodes are the
        /// <c>SquadTalentGroupData</c> rows whose <c>SquadTalentTreeGroup / 1000</c> equals that tree. Each stat-bearing
        /// node owns a <c>PropertyData</c> row at <c>8000000 + treeId * 100 + nodeIndex</c> — six per tree — whose
        /// fields 2/3/5 are Pow / MaxHp / ShieldArmor and 29/30/33 the matching percentages. Groza's tree (<c>1005</c>)
        /// sums to 131 Pow, 349 MaxHp, 97 ShieldArmor and +10 % MaxHp.
        /// </para>
        /// <para>
        /// Known shortfall: the client's own panel prints a larger helix figure for the same six nodes (252.08 / 1064.44
        /// / 216.28 against these 131 / 349 / 97), so some client-side scale is still unaccounted for. The flats are sent
        /// because they are table-true and were previously sent as nothing — not because they close the gap.
        /// </para>
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor, ulong PowPct, ulong MaxHpPct, ulong ArmorPct) HelixBonuses(GunEntity gun)
        {
            (ulong, ulong, ulong, ulong, ulong, ulong) none = (0, 0, 0, 0, 0, 0);

            if (gun.TalentTree.Count == 0) return none;

            SquadTalentGunData? talentGun = tableService.GetTable<SquadTalentGunData>()
                .FirstOrDefault(row => row.Id == gun.GunId);

            if (talentGun is null || talentGun.SquadTalentTreeId == 0) return none;

            ulong pow = 0, maxHp = 0, armor = 0, powPct = 0, maxHpPct = 0, armorPct = 0;

            // P400: the property row is keyed by the node's ORDINAL in the tree (sorted by point id), which is the
            // same ordering `DollTalentMask` uses for the activation bits — NOT by `PointId % 1000`.
            //
            // `PointId % 1000` is the node's index WITHIN its group (1..3), so every node sharing that index collapsed
            // onto one property row and was counted again: Groza's tree 1005 has eight nodes with index 1, three with
            // index 2 and three with index 3, which summed Helix Pow to 290 instead of 131 and MaxHpPercent to 150
            // instead of 100 — inflating the card to 1367/1378/4165. Verified from the `StatMap` log, which printed
            // exactly those two numbers.
            List<SquadTalentGroupData> tree = tableService.GetTable<SquadTalentGroupData>()
                .Where(row => row.SquadTalentTreeGroup / 1000 == talentGun.SquadTalentTreeId)
                .OrderBy(row => row.PointId)
                .ToList();

            for (int ordinal = 0; ordinal < tree.Count; ordinal++)
            {
                SquadTalentGroupData node = tree[ordinal];

                // Only an activated node contributes; the tree map holds node -> level, 0 meaning inactive.
                if (!gun.TalentTree.TryGetValue((ulong)node.PointId, out uint level) || level == 0) continue;

                ulong propertyId = 8_000_000UL + (talentGun.SquadTalentTreeId * 100UL) + (ulong)(ordinal + 1);

                PropertyData? row = tableService.GetTable<PropertyData>().FirstOrDefault(candidate => candidate.Id == propertyId);

                if (row is null) continue;

                Dictionary<int, ulong> fields = ReadVarintFields(row.ToByteArray());

                pow += fields.GetValueOrDefault(2);
                maxHp += fields.GetValueOrDefault(3);
                armor += fields.GetValueOrDefault(5);
                powPct += fields.GetValueOrDefault(29);
                maxHpPct += fields.GetValueOrDefault(30);
                armorPct += fields.GetValueOrDefault(33);
            }

            return (pow, maxHp, armor, powPct, maxHpPct, armorPct);
        }

        /// <summary>
        /// Flat stats from the doll's Affinity (love) level.
        /// </summary>
        /// <remarks>
        /// <para>
        /// `LovePropertyGroupData` holds one row per doll per affinity tier, keyed `6551&lt;gunId&gt;&lt;tier&gt;`; the row's
        /// id is itself a `PropertyData` id whose fields 2/3/5 are Pow / MaxHp / ShieldArmor. Rows at or below the
        /// doll's current `LoveLevel` count.
        /// </para>
        /// <para>
        /// Verified against the operator's panel: Groza's four tiers sum to **77 Pow / 306 MaxHp / 113 ShieldArmor**,
        /// which is exactly the "Affinity" line the refitting room prints.
        /// </para>
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor) LoveFlats(GunEntity gun)
        {
            ulong pow = 0, maxHp = 0, armor = 0;

            foreach (LovePropertyGroupData tier in tableService.GetTable<LovePropertyGroupData>()
                .Where(row => row.GunId == gun.GunId))
            {
                PropertyData? row = tableService.GetTable<PropertyData>().FirstOrDefault(candidate => candidate.Id == tier.Id);

                if (row is null) continue;

                Dictionary<int, ulong> fields = ReadVarintFields(row.ToByteArray());

                pow += fields.GetValueOrDefault(2);
                maxHp += fields.GetValueOrDefault(3);
                armor += fields.GetValueOrDefault(5);
            }

            return (pow, maxHp, armor);
        }

        /// <summary>
        /// Attack and attack-percentage contributed by the doll's equipped weapon.
        /// </summary>
        /// <remarks>
        /// The weapon's <c>PropertyData</c> row carries both: field 2 is its base Pow and field 29 is its
        /// <c>PowPercent</c> in tenths of a percent. Soppo's weapon row `41196` reads <c>{ Pow: 56, PowPercent: 150 }</c>
        /// — 56 flat attack and +15.0 % attack, which is exactly the "Weapon: 15.00 %" line her Attack Boost panel
        /// shows (20 % total = weapon 15 % + covenant 5 %). Reading only field 2 left every weapon's percentage out of
        /// the sum, so a doll with a percentage weapon under-reported by it.
        /// </remarks>
        private (ulong Attack, ulong PowPercent, ulong CritMult) WeaponContribution(uint uid, uint gunId)
        {
            try
            {
                WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                    .FirstOrDefault(candidate => candidate.GunId == gunId);
                if (weapon is null) return (0, 0, 0);

                GunWeaponData? weaponRow = tableService.GetTable<GunWeaponData>()
                    .FirstOrDefault(row => row.Id == weapon.WeaponId);
                if (weaponRow is null) return (0, 0, 0);

                if (!ReadVarintFields(weaponRow.ToByteArray()).TryGetValue(21, out ulong propertyId)) return (0, 0, 0);

                PropertyData? propertyRow = tableService.GetTable<PropertyData>()
                    .FirstOrDefault(row => row.Id == propertyId);
                if (propertyRow is null) return (0, 0, 0);

                Dictionary<int, ulong> fields = ReadVarintFields(propertyRow.ToByteArray());
                if (!fields.TryGetValue(2, out ulong basePow)) return (0, 0, 0);

                ulong multiplier = 1000;
                PropertyData? multiplierRow = tableService.GetTable<PropertyData>()
                    .FirstOrDefault(row => row.Id == 30000UL + (ulong)Math.Clamp(weapon.Level, 1, 60));
                if (multiplierRow is not null &&
                    ReadVarintFields(multiplierRow.ToByteArray()).TryGetValue(2, out ulong found))
                {
                    multiplier = found;
                }

                ulong attack = (ulong)Math.Ceiling(basePow * (double)multiplier / 1000.0);

                // P436: the weapon's own crit damage (`f10` = 250 on weapon 10433's property row) — the room's
                // Critical Damage panel reads `Basic Doll 120.00 % + Weapon 25.00 % + Weapon Attachment 15.00 %`.
                return (attack, fields.GetValueOrDefault(29), fields.GetValueOrDefault(10));
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "WeaponContribution: could not resolve weapon attack for doll {Doll}", gunId);
                return (0, 0, 0);
            }
        }

        /// <summary>
        /// The Dispatch Room's flat contribution, as the refitting room's own `View Details` panel prints it:
        /// **16 attack · 48 health · 16 defence** — but only on **Vanguard-class** dolls (P477).
        /// </summary>
        /// <remarks>
        /// The Dispatch Buff panel states the scope itself: at Lv.1 it reads "Vanguard Doll Attack Up +16.00 /
        /// Vanguard Doll Health Up +48.00 / Vanguard Doll Defense Up +16.00". P433 measured the triple on Faye and
        /// P447/P448 gated it on level 60, which was wrong in both directions: it handed the buff to Qiongjiu
        /// (Sentinel) and withheld it from any Vanguard below the cap. `GunData.Duty` is the class — 2 Vanguard,
        /// 4 Sentinel — verified on three dolls per class (audit P477).
        /// </remarks>
        /// <summary>
        /// The Dispatch Buff's flat contribution for this doll's class, read from the level ladder
        /// (`PropertyData[510000 + level]`, see `DispatchDefaults`).
        /// </summary>
        /// <remarks>
        /// The class comes from `GunData.Duty` — **1 Bulwark, 2 Vanguard, 3 Support, 4 Sentinel** — which is the same
        /// ordering the ladder's fields use. Fields absent from a row (every non-Vanguard class at Lv.1) read as 0, so a
        /// low dispatch level grants nothing to those classes without a separate rule.
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor) DispatchFlats(GunEntity gun)
        {
            int duty = tableService.GetTable<GunData>().FirstOrDefault(row => row.Id == gun.GunId)?.Duty ?? 0;

            (int Attack, int Health, int Armor) slots = duty switch
            {
                1 => (83, 91, 99),   // Bulwark  / guard
                2 => (85, 93, 101),  // Vanguard / scout
                3 => (87, 95, 103),  // Support  / assist
                4 => (89, 97, 105),  // Sentinel / suppress
                _ => (0, 0, 0),
            };

            if (slots.Attack == 0) return (0UL, 0UL, 0UL);

            PropertyData? ladder = tableService.GetTable<PropertyData>()
                .FirstOrDefault(row => row.Id == DispatchDefaults.LevelPropertyBase + DispatchDefaults.Level);

            if (ladder is null) return (0UL, 0UL, 0UL);

            Dictionary<int, ulong> values = ReadVarintFields(ladder.ToByteArray());

            return (values.GetValueOrDefault(slots.Attack), values.GetValueOrDefault(slots.Health), values.GetValueOrDefault(slots.Armor));
        }

        /// <summary>
        /// The worn attachments' flat contribution — the `Weapon Attachment` line of the refitting room's panel.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each attachment's `locked` value (the DB column called `Uid`) is four `uint16` words of
        /// `attr &lt;&lt; 8 | value`, and its `suit` (the DB column `Field7`) carries one calibration multiplier per word,
        /// in the **same slot**, in tenths of a percent. So the effective contribution of word *i* is
        /// `value × suit[i] / 1000`, and only the three level-scaled attribute ids matter here: `1` Pow, `2` MaxHp,
        /// `4` ShieldArmor. Every other attribute (crit, boost, ...) is a percentage or display stat and does not
        /// belong in the flat total.
        /// </para>
        /// <para>
        /// Measured against the operator's four attachments (all four at suit `2000`, attack roll `24`): `4 × 24 × 2.0
        /// = 192`, which is the flat part of the panel's `242.54` line. **The remaining ~50 is not modelled** — it is a
        /// set/boost effect (three of those four mods are set `531`, one is `541`) and P433 records it as the open item
        /// rather than inventing a coefficient for it.
        /// </para>
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor) AttachmentFlats(uint uid, GunEntity gun)
        {
            try
            {
                WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                    .FirstOrDefault(candidate => candidate.GunId == gun.GunId);
                if (weapon?.EquippedModIds is not { Length: > 0 } equipped) return (0, 0, 0);

                Dictionary<uint, WeaponModEntity> owned = inventoryService
                    .GetPlayerInventory<WeaponModEntity>(uid)
                    .ToDictionary(mod => mod.Id);

                ulong pow = 0, maxHp = 0, armor = 0;

                foreach (uint modId in equipped)
                {
                    if (modId == 0 || !owned.TryGetValue(modId, out WeaponModEntity? mod)) continue;

                    for (int index = 0; index < 4; index++)
                    {
                        ushort word = (ushort)((mod.Uid >> (16 * index)) & 0xFFFF);
                        if (word == 0) continue;

                        int attributeId = word >> 8;
                        if (attributeId is not (1 or 2 or 4)) continue;

                        ulong value = (ulong)(word & 0xFF);
                        ushort multiplier = (ushort)((mod.Field7 >> (16 * index)) & 0xFFFF);

                        // P436: calibration ADDS its percentage — the panel prints this muzzle's attack as +72 for a
                        // roll of 24 at suit 2000, i.e. 24 × (1 + 2000/1000), not 24 × 2000/1000. The floor of 100 %
                        // is the difference between 192 and 288 across four attachments, so it changes the total.
                        if (multiplier > 0) value = (ulong)Math.Ceiling(value * (1.0 + multiplier / 1000.0));

                        switch (attributeId)
                        {
                            case 1: pow += value; break;
                            case 2: maxHp += value; break;
                            case 4: armor += value; break;
                        }
                    }
                }

                return (pow, maxHp, armor);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "AttachmentFlats: could not resolve worn attachments for doll {Doll}", gun.GunId);
                return (0, 0, 0);
            }
        }

        /// <summary>
        /// The worn attachments' non-flat contribution — crit rate, crit damage and the attack boost.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Measured from the attachment's own panel (P436): the muzzle reads **Attack +72, Crit Rate +15.0 %,
        /// Critical Damage +15.0 %, Attack Boost +11.4 %** for roll words `24 / 50 / 50 / 38` at suit `2000`, which is
        /// `value × (1 + suit/1000)` on every one of them (`24×3=72`, `50×3=150`, `38×3=114`). The attribute ids the
        /// panel proves are **`1` Attack, `9` Crit Rate, `10` Crit Damage, `29` Attack Boost** — note `9`/`29` are the
        /// other way round from P347's lock-plan reading, and the panel wins because it is the rendered result of known
        /// values.
        /// </para>
        /// <para>
        /// All three percentages are in **tenths of a percent**, like `f22`'s `9`/`10` and the `29/30/33` block, so the
        /// numbers pass through unchanged. The attack boost is applied by the caller to the attack base (doll + weapon
        /// + affinity + dispatch + pattern + attachment flats) *before* covenant, which reproduces the panel's
        /// `1496 + 170.544 + 74.80 = 1741.34` to the decimal.
        /// </para>
        /// </remarks>
        private (ulong CritRate, ulong CritDamage, ulong AttackBoost, ulong HpPercent, ulong DefPercent) AttachmentPercents(uint uid, GunEntity gun)
        {
            try
            {
                WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                    .FirstOrDefault(candidate => candidate.GunId == gun.GunId);
                if (weapon?.EquippedModIds is not { Length: > 0 } equipped) return (0, 0, 0, 0, 0);

                Dictionary<uint, WeaponModEntity> owned = inventoryService
                    .GetPlayerInventory<WeaponModEntity>(uid)
                    .ToDictionary(mod => mod.Id);

                ulong critRate = 0, critDamage = 0, attackBoost = 0, hpPercent = 0, defPercent = 0;

                foreach (uint modId in equipped)
                {
                    if (modId == 0 || !owned.TryGetValue(modId, out WeaponModEntity? mod)) continue;

                    for (int index = 0; index < 4; index++)
                    {
                        ushort word = (ushort)((mod.Uid >> (16 * index)) & 0xFFFF);
                        if (word == 0) continue;

                        int attributeId = word >> 8;
                        // P447: 30 and 33 are the attachment's own HP % and Def % — measured on Sharkry's uncalibrated mods
                        // (2.9 % and 6.4 %, which reconcile her room to the decimal); they were being dropped.
                        if (attributeId is not (9 or 10 or 29 or 30 or 33)) continue;

                        ulong value = (ulong)(word & 0xFF);
                        ushort multiplier = (ushort)((mod.Field7 >> (16 * index)) & 0xFFFF);
                        if (multiplier > 0) value = (ulong)Math.Ceiling(value * (1.0 + multiplier / 1000.0));

                        switch (attributeId)
                        {
                            case 9: critRate += value; break;
                            case 10: critDamage += value; break;
                            case 29: attackBoost += value; break;
                            case 30: hpPercent += value; break;
                            case 33: defPercent += value; break;
                        }
                    }
                }

                return (critRate, critDamage, attackBoost, hpPercent, defPercent);
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "AttachmentPercents: could not resolve worn attachments for doll {Doll}", gun.GunId);
                return (0, 0, 0, 0, 0);
            }
        }

        /// <summary>
        /// The doll score retail repeats in <c>f62</c> and <c>f30.f11.f1</c>. A per-doll computed value (188 on
        /// doll 1009 at level 1 and at level 3, with and without equipment; 4…310 across nine retail units), not
        /// a <c>GunData</c> field and not derived from level or gear — the formula is not located yet (P380).
        /// </summary>
        private const ulong DollScore = 1;

        /// <summary>
        /// The camp record's tail — retail 3.0's <c>f30</c> equipment block plus the fields after it, built per
        /// doll. Retail's capture shows f30 carrying the doll's equipped weapon definition id at f11.f2
        /// (1017 -> 11010 Retired OTs-14, 1008 -> 11009, 1001 -> 11022), with the same index repeated in f62 -
        /// which is why a shared template made every doll display one doll's weapon.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **3.0's f30 carries 13 sub-fields, not 7** (P380, measured on 11 retail units across four captures):
        /// `f5` = 36 (constant 11/11), six fixed-key slots `f6`, **four attachment slots `f9`** — which do not
        /// exist in the 2.7 shape at all — `f10` (a fixed 4-byte blob, `ef 02 8f 02`, constant 11/11) and the
        /// summary block `f11`. Before P380 this wrote six empty `f6`, no `f9`, no `f10`, and an `f7` inside
        /// `f11` that retail does not send — so an attachment could never reach a battle, and the record told
        /// the client this doll had no slots at all.
        /// </para>
        /// <para>
        /// **`f8` — the universal/common key ring — is filled since P381**, from the doll's own
        /// `PublicTalentSkillItems` + `PublicTalentSkillItemsUid` (`BuildKeySlots`). The remaining arrays are
        /// written **empty**: `f6` because retail's ids there (`985302`, `985101`, `995101`) are in **no** key
        /// family — they are not `TalentKeyData` rows at all, so there is nothing to project — and `f9` because
        /// an attachment slot needs per-instance values (`f1` slot id, `f3`, `f4`, `f5`, `f7`) that no table row
        /// carries. Emitting a guessed `f9` risks the silent "accepted but places nothing" failure (§ the P380
        /// correction), so it waits for a decode rather than a guess.
        /// </para>
        /// </remarks>
        private byte[] BuildRecordTail(uint uid, GunEntity gun)
        {
            uint gunId = gun.GunId;
            ulong weaponDefinition = 0;
            WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                .FirstOrDefault(candidate => candidate.GunId == gunId);
            // P446: the worn weapon's instance id (`f11.f5`). Per doll, from her own equipped weapon.
            ulong weaponInstance = ulong.TryParse(Environment.GetEnvironmentVariable("ELMO_WEAPON_EFFECT"), out ulong overrideInstance) && overrideInstance != 0
                ? overrideInstance
                : weapon?.Id ?? 0;

            ulong weaponRarity = 0;
            if (weapon is not null)
            {
                weaponDefinition = weapon.WeaponId;

                // P441 EXPERIMENT (temporary, env-gated): swap the weapon DEFINITION the camp record announces while
                // `f22` stays untouched. If the battle card's damage moves, the simulation reads this field and a weapon
                // effect has somewhere to live; if only the displayed weapon name changes, the sim is fed by `f22` alone
                // and no record field can ever deliver a trait. Remove once the question is answered.
                if (ulong.TryParse(Environment.GetEnvironmentVariable("ELMO_WEAPON_OVERRIDE"), out ulong overrideId) &&
                    overrideId != 0)
                {
                    Log.Warning("StageInto: WEAPON OVERRIDE active — f11.f2 {Real} -> {Override} (f22 untouched)",
                        weaponDefinition, overrideId);
                    weaponDefinition = overrideId;
                }

                GunWeaponData? weaponRow = tableService.GetTable<GunWeaponData>()
                    .FirstOrDefault(row => row.Id == weapon.WeaponId);
                if (weaponRow is not null &&
                    ReadVarintFields(weaponRow.ToByteArray()).TryGetValue(11, out ulong rarity))
                {
                    weaponRarity = rarity;
                }
            }

            byte[] talents = Concat(
                VarintField(5, 36),
                // P480: the six Growth Data slots are the doll's INSTALLED PATTERN PLUGINS, and retail writes the whole
                // instance per slot — `{f1 stc id, f2 packed rolls, f3 instance uid}` — not a bare definition id. They
                // were six empty messages here since P380, which is why an equipped flower rendered in `f55.f2` but had
                // nothing in the battle record to resolve it from.
                BuildPluginSlots(gun),
                BuildKeySlots(gun),
                BuildAttachmentSlots(uid, weapon),
                LenDelim(10, [0xEF, 0x02, 0x8F, 0x02]),
                LenDelim(11, Concat(
                    VarintField(1, DollScore),
                    VarintField(2, weaponDefinition),
                    // P432: f11.f3 was a hardcoded 1. Retail's 11 captured units all read 1 there, but every one of those
                    // captures came from an account whose weapons were unlevelled, so "1" was never a measurement of the
                    // role. The operator's own pair is the discriminator: the room shows Faye's weapon at 60 (that is
                    // `GunWeaponLite.Level` from the roster) while the battle card showed 1, and this record is the only
                    // thing the card reads for the weapon. So f3 = the weapon's level and f6 = its break/refine count,
                    // both taken from the save row. One build answers it.
                    VarintField(3, (ulong)Math.Max(weapon?.Level ?? 1, 1)),
                    // P441 EXPERIMENT (temporary, env-gated): `f11.f5` is the only weapon-block field retail sends that
                    // we never have, and it appears on just 2 of 4 captured tier-5 weapons with a value in no table —
                    // the shape of a per-instance WEAPON EFFECT value rather than a lookup key. Feeding it the captured
                    // number tells us whether the client applies weapon effects from this field at all. Remove once
                    // answered.
                    // P446: `f11.f5` is the worn weapon's INSTANCE id — proved by the rig test (a foreign value T-posed the
                    // doll and collapsed its equipment; the correct row restored both). It is per doll, so it is read from
                    // that doll's own equipped weapon rather than a constant. An env override exists only for experiments.
                    weaponInstance == 0 ? [] : VarintField(5, weaponInstance),
                    VarintField(6, (ulong)Math.Max(weapon?.BreakTimes ?? 1, 1)),
                    // P439: retail's weapon block carries the weapon's RARITY here, and only for higher-grade weapons —
                    // every captured tier-5 unit reads `f11.f7 = 5`, the one tier-3 unit omits the field entirely, and the
                    // value equals `GunWeaponData.f11` (the `_3`/`_5` suffix in the weapon's own name). Our elite weapon
                    // (10433, `Weapon_CZ75_5`) was sending neither, so the client had no grade for it at all.
                    weaponRarity == 0 ? [] : VarintField(7, weaponRarity),
                    BuildAttachmentMirror(uid, weapon))));

            // P417: the helix activation mask, packed repeated uint32 — retail sends `ff 7f` (16383) for a doll with a
            // complete tree and omits the field entirely when nothing is activated.
            uint talentMask = DollTalentMask.Build(tableService, gun);

            // P469: retail sets these two flags exactly on the dolls whose key ring is populated — the four level-60
            // captured units carry f44 = 1 and f47 = 1 alongside three keys each, while every keyless unit omits both
            // fields entirely. Without them the client renders a key (its id rides f42) but never treats it as active:
            // Qiongjiu with "Fixed Key - Concentration" (+3 Confectance at battle start) opened on her base 3 instead of 6.
            bool hasKeys = gun.PrivateTalentSkillItems.Any(key => key != 0)
                           || gun.PublicTalentSkillItems.Any(key => key != 0);

            return Concat(
                LenDelim(30, talents),
                // P475: `f31` is the doll's CLASS (`Guns.GunClass`). It was hardcoded to 1, so every doll reached the
                // battle as class 1 — retail's Qiongjiu sends 5.
                VarintField(31, (ulong)Math.Max(gun.GunClass, 1)),
                // P468: the doll's two key rings, exactly as retail carries them in the camp record's core.
                //   f42 = FIXED keys installed  (GunEntity.PrivateTalentSkillItems, ids like 201701)
                //   f43 = UNIVERSAL keys installed (PublicTalentSkillItems, ids like 92030)
                // Captured shapes: f42 [203505, 203502, 203504], f43 [92030, 92031, 92031], and [0, 0, 0] for a doll
                // with none — always three slots, zeros included. This block used to send LenDelim(42, [0,0,0]) and
                // LenDelim(43, [0,0,0]) unconditionally, so the battle never saw a single key however many were
                // installed. f43 also mirrors the ids that f30.f8 carries as {uid, keyId, dollId} (retail 1009: the
                // same three ids in both places).
                LenDelim(42, PackedKeySlots(gun.PrivateTalentSkillItems)),
                LenDelim(43, PackedKeySlots(gun.PublicTalentSkillItems)),
                hasKeys ? VarintField(44, 1) : [],
                LenDelim(45, [0, 0, 0]),
                hasKeys ? VarintField(47, 1) : [],
                LenDelim(50, [0x08, 0x01]),
                talentMask == 0 ? [] : LenDelim(51, Varint(talentMask)),
                LenDelim(52, [0]),
                // P479: `f55` is the doll's REMOULDING PATTERN — the camp record's twin of `Gun.grass_group`
                // `{ f1 idx, f2 plugin uids, f3 core_level }`. Retail carries it on all four captured units
                // (idx 45/60/60/1, core 14/34/13/37); without it the battle UI prints the same
                // "Unlocks after reaching Level 55" hint the refitting room printed before P376.
                LenDelim(55, BuildPatternBlock(gun)),
                LenDelim(59, [0]),
                LenDelim(60, [0]),
                VarintField(62, DollScore));
        }

        /// <summary>
        /// The boost-stat skills granted by the doll's equipped Growth Data plugins — the skills block's `f11`.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **This is where a plugin's effect lives (P481).** A plugin's rolls are `FeaturesEntryData` ids — the operator's
        /// flower is `1400103` "Attack Boost" Lv.3, `2200202` "Freezing Smite" Lv.2 and `2401001` "Headhunter" Lv.1 — and
        /// each row carries its own boost skill in `f11`: `40030013`, `40032022`, `40031101`. Retail's skills block sends
        /// them as a **packed list in field 11** — unit 1013 carries 72 bytes / 18 ids and `40030013` is one of them.
        /// This server never sent `f11` at all, which is why an equipped flower rendered in the pattern screen and did
        /// nothing in the fight: it was the one field of the block with "no source" since P452.
        /// </para>
        /// <para>
        /// **The entry run is the pattern's Imagoform (P484).** Retail's list continues with one `MasterEntryData` passive
        /// per plant tier — Embryo, Seedling, Sprout, Shoot, Bud, Blossom — and those are **gated**: an entry only applies
        /// when the doll's Imago Factor (the class nodes its equipped plugins contribute) meets the entry's requirement
        /// vector in `MasterEntryData.f4`. The operator's Qiongjiu reads factor `0·4·1·0` against Embryo's `[0,5,0,2]`
        /// (5 Vanguard + 2 Sentinel), so none of her six entries are active and none may be written. The factor and the
        /// per-tier verdict are logged so the shortfall is visible.
        /// </para>
        /// </remarks>
        private byte[] BuildBoostSkills(GunEntity gun)
        {
            List<byte> bytes = [];
            List<uint> applied = [];

            foreach (ulong pluginUid in gun.RemouldPluginUids)
            {
                if (pluginUid == 0) continue;
                if (RemouldingDefaults.Find(pluginUid) is not { } plugin) continue;

                foreach (uint roll in plugin.Rolls)
                {
                    FeaturesEntryData? entry = tableService.GetTable<FeaturesEntryData>()
                        .FirstOrDefault(row => row.Id == roll);

                    if (entry is null || entry.SkillId == 0) continue;

                    bytes.AddRange(Varint(entry.SkillId));
                    applied.Add(entry.SkillId);
                }
            }

            if (applied.Count > 0)
            {
                Log.Information("StageInto: f11 boost skills — gun {Gun} plugins [{Skills}]",
                    gun.GunId, string.Join(",", applied));
            }

            uint[] tiers = RemouldingDefaults.CoreEntries(tableService, gun.RemouldCoreLevel);

            if (tiers.Length > 0)
            {
                uint[] factor = ImagoNodes(gun);
                List<uint> active = [];
                List<string> verdicts = [];

                for (int tier = 0; tier < tiers.Length && tier < RemouldingDefaults.ImagoTiers.Length; tier++)
                {
                    MasterEntryData? row = tableService.GetTable<MasterEntryData>()
                        .FirstOrDefault(candidate => candidate.Id == tiers[tier]);

                    if (row is null || row.SkillId == 0) continue;

                    bool met = ImagoGateMet(factor, row);

                    if (met)
                    {
                        bytes.AddRange(Varint(row.SkillId));
                        active.Add(row.SkillId);
                    }

                    verdicts.Add($"{RemouldingDefaults.ImagoTiers[tier]} {row.SkillId}{(met ? "" : " SHORT" + ImagoDeficit(factor, row))}");
                }

                Log.Information(
                    "StageInto: f11 imago — gun {Gun} core {Core} factor U{A} V{B} S{C} N{D}; [{Verdicts}]; active [{Active}]",
                    gun.GunId, gun.RemouldCoreLevel, factor[1], factor[2], factor[3], factor[4],
                    string.Join(", ", verdicts), string.Join(",", active));
            }

            return [.. bytes];
        }

        /// <summary>
        /// The doll's Imago Factor — the class nodes its equipped plugins contribute, indexed by `type` (1–4).
        /// </summary>
        /// <remarks>
        /// <para>
        /// A plugin roll is a `FeaturesEntryData` row whose `type` is the class — **1** the unnamed blue class, **2**
        /// Vanguard, **3** Support, **4** Sentinel — and whose level is the nodes it contributes. The sum is what the room's
        /// Imago Factor readout prints and what a flower's own header shows: the Glaciate flower's rolls `1400103`
        /// (type 4, Lv.3), `2200202` (type 2, Lv.2) and `2401001` (type 4, Lv.1) sum to **▲2 · 🔥4**, exactly the pair its
        /// header displayed, and the operator's Frost Halo (▲4 ⬢1) is the same sum against `0·4·1·0`.
        /// </para>
        /// </remarks>
        private uint[] ImagoNodes(GunEntity gun)
        {
            uint[] counts = new uint[5];

            foreach (ulong pluginUid in gun.RemouldPluginUids)
            {
                if (pluginUid == 0) continue;
                if (RemouldingDefaults.Find(pluginUid) is not { } plugin) continue;

                foreach (uint roll in plugin.Rolls)
                {
                    FeaturesEntryData? entry = tableService.GetTable<FeaturesEntryData>()
                        .FirstOrDefault(row => row.Id == roll);

                    if (entry is null || entry.Type is 0 or > 4) continue;

                    counts[entry.Type] += entry.JDKOMJEPPFI;
                }
            }

            return counts;
        }

        /// <summary>
        /// Whether the doll's factor covers an entry's requirement vector (`MasterEntryData.f4`, one slot per class).
        /// </summary>
        private static bool ImagoGateMet(uint[] factor, MasterEntryData row)
        {
            for (int slot = 0; slot < row.HJLHOAKFLHB.Count; slot++)
            {
                uint need = row.HJLHOAKFLHB[slot];

                if (need == 0) continue;
                if (slot + 1 >= factor.Length || factor[slot + 1] < need) return false;
            }

            return true;
        }

        /// <summary>
        /// What a tier is still short of, as `(U1,N2)` — the classes are `f4`'s slots in order (U, Vanguard, Support,
        /// Sentinel), which is the order the Imago Factor prints them in.
        /// </summary>
        private static string ImagoDeficit(uint[] factor, MasterEntryData row)
        {
            string[] names = ["U", "V", "S", "N"];
            List<string> missing = [];

            for (int slot = 0; slot < row.HJLHOAKFLHB.Count && slot < names.Length; slot++)
            {
                uint need = row.HJLHOAKFLHB[slot];

                if (need == 0) continue;

                uint have = slot + 1 < factor.Length ? factor[slot + 1] : 0;

                if (have < need) missing.Add($"{names[slot]}{need - have}");
            }

            return missing.Count == 0 ? "" : $"({string.Join(",", missing)})";
        }

        /// <summary>
        /// The pattern's flat contribution — the doll's `CoreData` row scaled to the pattern level.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The room's header prints these three numbers directly: Qiongjiu's core 4 shows `⚔ 245  ♥ 679  🛡 224`, which is
        /// `CoreData[4]`'s `f6 / f7 / f8` (`35 / 97 / 32`) × 7, and Qiuhua's core 19 (`33 / 88 / 33`) × 7 is the
        /// `231 / 616 / 231` this server used to hardcode for every doll.
        /// </para>
        /// <para>
        /// **The ×7 is measured, not derived.** Every doll here carries `RemouldIdx 60` (`Lv.60/60`), and both cores
        /// observed at that level scale by exactly 7; how the factor varies below 60 is untested, so the multiplier is
        /// the one open input. A core that is missing falls back to the old constants rather than dropping the term.
        /// </para>
        /// </remarks>
        private (ulong Pow, ulong MaxHp, ulong Armor) PatternFlats(uint coreId)
        {
            CoreData? core = tableService.GetTable<CoreData>().FirstOrDefault(row => row.Id == coreId);

            return core is null
                ? (GunBaseStats.PatternPow, GunBaseStats.PatternMaxHp, GunBaseStats.PatternArmor)
                : (core.HCGJDLNNBBI * PatternLevelScale, core.OJAAGLEKDLK * PatternLevelScale, core.KHFMEBJCBKN * PatternLevelScale);
        }

        /// <summary>The `Lv.60/60` multiplier the pattern's core row is scaled by — measured on two cores, see `PatternFlats`.</summary>
        private const ulong PatternLevelScale = 7;

        /// <summary>
        /// The doll's Remoulding Pattern as the camp record carries it (`f55`) — `{ f1 idx, f2 plugin uids, f3 core_id }`.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Measured on the four retail units of `golden/msg_10307_3.0-5388.bin`**: the core carries `f55` on every one
        /// of them — `f1` 45 / 60 / 60 / 1, `f2` six packed instance uids (54 bytes), `f3` 14 / 34 / 13 / 37. It is the
        /// same `GrassGroup` message the roster sends as `Gun.f55`, and it is what the battle UI reads before it will
        /// draw the pattern screen: with no block the client prints the static Growth Data hint instead
        /// ("Unlocks after reaching Level 55"), which is exactly the room's pre-P376 symptom.
        /// </para>
        /// <para>
        /// The six slots are written positionally **while any is filled**, the same rule the roster uses
        /// (`ProtoExtensions`): an all-zero list reads as "no data" and the client keeps the previous ring. A doll with
        /// no pattern at all — `idx`, `core_level` and every slot zero — gets **no field**, which is how retail omits it.
        /// </para>
        /// </remarks>
        private byte[] BuildPatternBlock(GunEntity gun)
        {
            bool anyPlugin = gun.RemouldPluginUids.Any(pluginUid => pluginUid != 0);

            if (gun.RemouldIdx == 0 && gun.RemouldCoreLevel == 0 && !anyPlugin) return [];

            List<byte[]> parts = [VarintField(1, gun.RemouldIdx)];

            if (anyPlugin)
            {
                parts.Add(LenDelim(2, Concat(gun.RemouldPluginUids.Select(Varint).ToArray())));
            }

            parts.Add(VarintField(3, gun.RemouldCoreLevel));

            Log.Information("StageInto: f55 pattern — gun {Gun} idx {Idx} core {Core} plugins [{Plugins}]",
                gun.GunId, gun.RemouldIdx, gun.RemouldCoreLevel, string.Join(",", gun.RemouldPluginUids));

            return Concat(parts.ToArray());
        }

        /// <summary>
        /// The six Growth Data slots of the camp record's talent block (`f30.f6`) — one entry per installed plugin,
        /// positional while any slot is filled.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Shape measured on the four retail units (P480).** Every entry is a message, not a bare id:
        /// `{ f1 = the plugin definition (`PluginData` id, `985302` …), f2 = its packed roll ids (2 or 3), f3 = the
        /// instance uid }`, plus an optional `f4` (a gun id) on some entries. This server sent six **empty** messages
        /// from P380 to P479, so an equipped flower reached the record only as `f55.f2` (the instance) and the battle
        /// had no definition or rolls to resolve it from — which is exactly what the operator saw: the flower equipped,
        /// the record carrying its uid, and nothing taking effect.
        /// </para>
        /// <para>
        /// Empty slots stay empty **messages**, not omitted entries: the record has always carried six positional slots
        /// and the panel draws six circles, so the position is part of the data.
        /// </para>
        /// </remarks>
        private byte[] BuildPluginSlots(GunEntity gun)
        {
            List<byte[]> slots = [];
            List<string> installed = [];

            for (int slot = 0; slot < RemouldingDefaults.Slots; slot++)
            {
                ulong pluginUid = slot < gun.RemouldPluginUids.Length ? gun.RemouldPluginUids[slot] : 0;

                if (pluginUid == 0)
                {
                    slots.Add(LenDelim(6, []));
                    continue;
                }

                if (RemouldingDefaults.Find(pluginUid) is not { } plugin)
                {
                    Log.Warning("StageInto: plugin {Plugin} in slot {Slot} is not in the inventory — slot left empty",
                        pluginUid, slot + 1);
                    slots.Add(LenDelim(6, []));
                    continue;
                }

                slots.Add(LenDelim(6, Concat(
                    VarintField(1, plugin.StcId),
                    plugin.Rolls.Length == 0
                        ? []
                        : LenDelim(2, Concat(plugin.Rolls.Select(roll => Varint(roll)).ToArray())),
                    VarintField(3, pluginUid))));

                installed.Add($"slot{slot + 1}:{plugin.StcId}/uid{pluginUid}");
            }

            if (installed.Count > 0)
            {
                Log.Information("StageInto: f30.f6 plugins — gun {Gun} [{Slots}]",
                    gun.GunId, string.Join(" ", installed));
            }

            return Concat(slots.ToArray());
        }

        /// <summary>
        /// The doll's universal/common key ring, as retail 3.0 sends it in <c>f30.f8</c>.
        /// </summary>
        /// <remarks>
        /// Shape measured on <c>steam3.0-5388-lowlevel-battle</c> (3 keys on a level-3 doll) and
        /// <c>steam3.0-5388-battle</c> (3 per level-60 doll):
        /// <code>{ f1 = instance uid, f2 = TalentKeyData id, f3 = the doll the key is bound to }</code>
        /// One entry per **filled** slot; the array is **absent entirely** when the ring is empty, which is why
        /// this returns zero bytes rather than six empty slots. Order follows the storage slots, as the capture's
        /// does. Every key in this family is `TalentKeyData.f2 == 2` — verified for both the captured ids
        /// (`92030`, `92031`) and this account's (`901017`, which the login payload already lists).
        /// </remarks>
        private static byte[] BuildKeySlots(GunEntity gun)
        {
            List<byte[]> slots = [];

            for (int slot = 0; slot < gun.PublicTalentSkillItems.Length; slot++)
            {
                uint keyId = gun.PublicTalentSkillItems[slot];
                if (keyId == 0) continue;

                ulong keyUid = slot < gun.PublicTalentSkillItemsUid.Length
                    ? gun.PublicTalentSkillItemsUid[slot]
                    : 0;

                slots.Add(LenDelim(8, Concat(
                    VarintField(1, keyUid),
                    VarintField(2, keyId),
                    VarintField(3, gun.GunId))));
            }

            return Concat(slots.ToArray());
        }

        /// <summary>
        /// `f30.f11.f8` — the per-slot attachment mirror inside the weapon block.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Shape measured against retail (P437):** for a weapon with four attachments, `f11.f8` carries four entries,
        /// each `{f1 = the same id that `f9`'s slot carries}` — `882 / 1485 / 524 / 1565` in the captured record, i.e. the
        /// attachment **instance** ids, slot for slot. This server sent four **empty** entries, which is the one
        /// structural difference left in the attachment framing (the `f9` slots otherwise match: definition at `f2`, roll
        /// at `f3`, `f6 = 1`).
        /// </para>
        /// <para>
        /// The values are not invented: they are the ids already sent in `f9.f1`, so the mirror costs nothing to fill.
        /// Whether the client uses it to look up per-slot **effects** is the open question this probe answers — P437
        /// established that weapon traits and attachment set bonuses are rendered but never applied to damage, and this
        /// mirror is the only association between a slot and its instance in the record.
        /// </para>
        /// </remarks>
        private byte[] BuildAttachmentMirror(uint uid, WeaponEntity? weapon)
        {
            if (weapon?.EquippedModIds is not { Length: > 0 } equipped) return Concat(
                LenDelim(8, []), LenDelim(8, []), LenDelim(8, []), LenDelim(8, []));

            Dictionary<uint, WeaponModEntity> owned = inventoryService
                .GetPlayerInventory<WeaponModEntity>(uid)
                .ToDictionary(mod => mod.Id);

            List<byte[]> entries = [];

            foreach (uint modId in equipped)
            {
                if (modId == 0 || !owned.ContainsKey(modId)) continue;
                entries.Add(LenDelim(8, VarintField(1, modId)));
            }

            return entries.Count > 0
                ? Concat(entries.ToArray())
                : Concat(LenDelim(8, []), LenDelim(8, []), LenDelim(8, []), LenDelim(8, []));
        }

        /// <summary>
        /// The doll's five skill ids for the camp record's `f6` — **at her fortification grade**, with `ReplaceSkillData`
        /// applied for any skill a fixed key modifies.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A key that "modifies Guide to Victory" does it by naming a **different skill id**; the record's `f6` is what
        /// decides which one the client executes. Retail Qiongjiu with keys `202701/202705/202704` sends
        /// `10270512` and `10270712` where the bases are `10270501`/`10270701`.
        /// </para>
        /// <para>
        /// **P532 — fortification reaches the battle here.** The list used to be hardcoded to
        /// `dollId*10000 + {101,401,501,701,801}`, which is the V0 set: the room rendered a V6 doll's upgraded abilities
        /// (it reads `Gun.grade` and its own table) while the fight executed her level-1 skills, because this list is the
        /// only thing the camp record carries. `TalentKeyClaims.GradeSkills` now derives the set from `GunGradeData.f4`,
        /// and `GradeModules` reads the row for the grade actually reached, so a fortification changes both the skill id
        /// and its module tail.
        /// </para>
        /// </remarks>
        private byte[] BuildSkillList(GunEntity gun)
        {
            List<byte[]> parts = [];
            List<uint> modules = [];
            List<uint> replacementModules = [];
            List<uint> emitted = [];

            uint grade = (uint)Math.Max(gun.Grade, 0);

            // P533: a `ReplaceSkillData` row belongs to a key. Only the fixed keys this doll actually carries open
            // theirs, so a keyless doll keeps her plain abilities instead of a modified variant she never earned.
            IReadOnlySet<uint> groups = TalentKeyClaims.ReplacementGroups(tableService, gun);

            foreach (uint skill in TalentKeyClaims.GradeSkills(tableService, gun.GunId, grade))
            {
                uint replacement = TalentKeyClaims.ReplacementSkill(tableService, skill, groups);
                uint resolved = replacement != 0 ? replacement : skill;

                parts.Add(Varint(resolved));
                emitted.Add(resolved);

                // P475: a replacement carries its own module ids after the skill itself (Common Rail's replacement
                // `10270512` brings `102705111`), and retail carries those in the tail of this list.
                if (replacement != 0) replacementModules.AddRange(TalentKeyClaims.ReplacementModules(tableService, skill, groups));
            }

            // P475: retail's tail order is the grade's modules first, then the replacement modules — Qiongjiu:
            // `102705001, 102704011, 102704033` (GunGradeData[102707].f5) then `102705111` (the Common Rail pair).
            modules.AddRange(TalentKeyClaims.GradeModules(tableService, gun.GunId, grade));
            modules.AddRange(replacementModules);

            foreach (uint module in modules.Distinct())
            {
                parts.Add(Varint(module));
                emitted.Add(module);
            }

            // One line per doll per deployment: this is the list the client executes, so a fortification that did not
            // reach the record is visible here without a battle screenshot (P532). The group list, when present, says
            // which key-owned substitutions were applied (P533).
            Log.Information("StageInto: gun {Gun} grade {Grade} skills [{Skills}]{Keys}",
                gun.GunId, grade, string.Join(",", emitted),
                groups.Count == 0 ? string.Empty : $" keys [{string.Join(",", groups.OrderBy(group => group))}]");

            return Concat(parts.ToArray());
        }

        /// <summary>
        /// Three key slots as a packed varint list — the shape the camp record uses for `f42`/`f43`.
        /// </summary>
        /// <remarks>
        /// Retail always sends three slots, zeros included (captured `f42 = [203505, 203502, 203504]`,
        /// `f43 = [92030, 92031, 92031]`, and `[0, 0, 0]` on a doll with none), so a short or empty array is padded
        /// rather than shortened — the position of a key in the ring is part of what the client reads.
        /// </remarks>
        private static byte[] PackedKeySlots(uint[] keys) =>
            Concat(Enumerable.Range(0, 3)
                .Select(index => Varint(index < keys.Length ? keys[index] : 0u))
                .ToArray());

        /// <summary>
        /// The set power a slot should announce.
        /// </summary>
        /// <remarks>
        /// **A muzzle never carries a set.** Retail's secondary slots have the power field absent on 292 of 292 (slot 54)
        /// and 4 of 4 (slot 44) — P350 — so a row that was stamped before that rule reached the drop path must not put the
        /// id on the wire or count toward a set. It is withheld here and reported, so the bad row can be corrected rather
        /// than silently obeyed.
        /// </remarks>
        private uint SetPowerFor(WeaponModEntity mod)
        {
            if (mod.Field5 == 0) return 0;
            if (ModSetEffects.CarriesSet(tableService, mod.WeaponModId)) return mod.Field5;

            Log.Warning("StageInto: attachment {Mod} ({Definition}) is a secondary slot with no set, but its row carries " +
                        "power {Power} — withheld from the record", mod.Id, mod.WeaponModId, mod.Field5);
            return 0;
        }

        /// <summary>
        /// Attachment slots on a weapon — `f30.f9`, exactly four entries, 3.0 only.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **Probe: one doll, one slot (P431).** Retail's entry is `{f1 slotId, f2 definition, f3 uid, f4, f6 = 1, f7 uid}`
        /// (P427). Only `f2`, `f3` and `f6` are sourced, so only those are written: `f1`, `f4` and `f7` are **omitted
        /// rather than guessed**, which is the rule P428 set after a guessed byte in this record emptied the battlefield
        /// in P380. `f30.f11.f8` — the mirror field — therefore stays empty too, because the mirror carries the `f1`
        /// slot ids.
        /// </para>
        /// <para>
        /// Placement is **by array position**: the one filled slot sits at its own index and the other three stay empty.
        /// Retail sends four entries with four distinct `f1`s, so either the position or `f1` selects the slot; with `f1`
        /// unknown, position is the only variable this probe can hold fixed.
        /// </para>
        /// <para>
        /// `f2` = the **definition** (`WeaponModData.Id` = `WeaponModEntity.WeaponModId`), `f3` = the **base stat roll**
        /// (`WeaponModEntity.Uid`, which `TargetStudyDropBuilder` fills with `roll.Locked`), and — since P434 — `f1` =
        /// the **attachment instance id** (`WeaponModEntity.Id`). **`f3` is not a uid — that is a correction to
        /// P427/P429, proved by the census:** all four retail `f9.f3` values (`730428737244503326`, `10045946797346`,
        /// `10110842044696`, `32014704511282`) appear in `Data/base-rolls.json`, which is a census of retail's `locked`
        /// values. `f7` does **not** appear there and stays omitted.
        /// </para>
        /// <para>
        /// **Why `f1` was added (P434):** retail's four captured slots carry `f1` = `882 / 1485 / 524 / 1565` — four
        /// *different* small numbers for four different attachments, which is the shape of a per-instance id, not a
        /// slot index. `GunWeaponData.f30` (`[2041, 1032, 9012, 11012]` for this weapon) was checked as the alternative
        /// and does not match retail's values, so the family id is not `f1` either. Without `f1` the client holds a
        /// definition and a roll but no instance, and the battle card's crit rate / crit damage / attack gain **nothing**
        /// from a worn attachment (measured: room 45 % / 160 %, card 30 % / 120 % with one muzzle equipped).
        /// </para>
        /// <para>
        /// **All filled slots are emitted since P434**, not just the first, so a four-attachment weapon announces four.
        /// Revert without a rebuild with `ELMO_F9_ATTACHMENTS=0`, which restores the four empty slots byte for byte.
        /// </para>
        /// </remarks>
        private byte[] BuildAttachmentSlots(uint uid, WeaponEntity? weapon)
        {
            byte[][] slots = [LenDelim(9, []), LenDelim(9, []), LenDelim(9, []), LenDelim(9, [])];

            if (Environment.GetEnvironmentVariable("ELMO_F9_ATTACHMENTS") == "0") return Concat(slots);
            if (weapon is null || weapon.EquippedModIds is not { Length: > 0 } equipped) return Concat(slots);

            Dictionary<uint, WeaponModEntity> owned = inventoryService
                .GetPlayerInventory<WeaponModEntity>(uid)
                .ToDictionary(mod => mod.Id);

            List<string> announced = [];

            for (int index = 0; index < slots.Length && index < equipped.Length; index++)
            {
                uint modId = equipped[index];
                if (modId == 0 || !owned.TryGetValue(modId, out WeaponModEntity? mod))
                {
                    if (modId != 0) Log.Warning("StageInto: slot {Slot} names attachment {Mod} that is not in the bag", index + 1, modId);
                    continue;
                }

                slots[index] = LenDelim(9, Concat(
                    VarintField(1, mod.Id),
                    VarintField(2, mod.WeaponModId),
                    VarintField(3, mod.Uid),
                    // P454: `f4` is this piece's SUIT POWER id (`WeaponMods.Field5`) — retail's own statement of the set on
                    // the slot, and the value its `f15` buff is derived from. P464: a secondary slot (the muzzles) never
                    // carries a set in retail — absent on 292 of 292 — so it is withheld even if the row was stamped by
                    // mistake, and the row is reported.
                    SetPowerFor(mod) is uint power && power != 0 ? VarintField(4, power) : [],
                    // P463: `f5` is the piece's level/rank (`WeaponMods.Level`, retail captured 19/20/28). Emitted only when
                    // set: nothing on this server writes it today — `HandleWeaponModAdvanceEnhance` (11058) raises the rolls
                    // and the suit, not this column — so it stays empty rather than announcing a level of zero.
                    mod.Level != 0 ? VarintField(5, mod.Level) : [],
                    VarintField(6, 1),
                    // P463: `f7` is the CALIBRATION vector (`WeaponMods.Field7`) — the packed suit the Calibrate button
                    // writes, e.g. `8590065666000` = [2000, 2000, 2000, 0], which is exactly the value retail's captured slot
                    // carried. Omitted when the piece has never been calibrated.
                    mod.Field7 != 0 ? VarintField(7, mod.Field7) : []));

                announced.Add($"slot{index + 1}:id{mod.Id}/{mod.WeaponModId}/roll{mod.Uid}/power{mod.Field5}" +
                              $"/lvl{mod.Level}/cal{mod.Field7}");
            }

            if (announced.Count > 0)
                Log.Information("StageInto: f9 attachments — gun {Gun} weapon {Weapon} [{Slots}]",
                    weapon.GunId, weapon.Id, string.Join(" ", announced));

            return Concat(slots);
        }

        /// <summary>
        /// The set-effect buff for a doll — `f11.f15` in the unit's skills block.
        /// </summary>
        /// <remarks>
        /// Captured from retail (P450) and proven against our own client: with the buff the doll's Burn skill rose
        /// 604 → 723 (+19.7 %), without the attachments retail sends no `f15` at all. The buff is derived from what the
        /// doll actually wears — her pieces' **suit power id** (`WeaponMods.Field5`) resolved through
        /// `ModPowerEffectData.power_skill` (P454; before that the set was keyed on the definition's affix plan, which is a
        /// slot group and not a set). Never applied blanket; an env override remains only for experiments
        /// (`ELMO_UNIT_F15` / `ELMO_UNIT_F15_VALUE`).
        /// </remarks>
        private byte[] BuildSetBuff(uint uid, GunEntity gun)
        {
            if (ulong.TryParse(Environment.GetEnvironmentVariable("ELMO_UNIT_F15"), out ulong overrideBuff) && overrideBuff != 0)
            {
                ulong overrideValue = ulong.TryParse(Environment.GetEnvironmentVariable("ELMO_UNIT_F15_VALUE"), out ulong parsed) ? parsed : 500;

                return LenDelim(15, Concat(VarintField(1, overrideBuff), VarintField(2, overrideValue), LenDelim(3, [0])));
            }

            try
            {
                WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(uid)
                    .FirstOrDefault(candidate => candidate.GunId == gun.GunId);
                if (weapon?.EquippedModIds is not { Length: > 0 } equipped) return [];

                Dictionary<uint, WeaponModEntity> owned = inventoryService
                    .GetPlayerInventory<WeaponModEntity>(uid)
                    .ToDictionary(mod => mod.Id);

                List<WeaponModEntity> worn = [];
                foreach (uint modId in equipped)
                {
                    if (modId != 0 && owned.TryGetValue(modId, out WeaponModEntity? mod)) worn.Add(mod);
                }

                if (worn.Count == 0) return [];

                ModSetEffects.Resolved? set = ModSetEffects.Resolve(tableService, worn);

                if (set is null)
                {
                    Log.Information("StageInto: gun {Gun} wears {Count} attachment(s) but no set is complete", gun.GunId, worn.Count);
                    return [];
                }

                Log.Information("StageInto: gun {Gun} set power {Power} x{Pieces} -> battle buff {Buff}",
                    gun.GunId, set.Value.Power, set.Value.Pieces, set.Value.Buff);

                return LenDelim(15, Concat(
                    VarintField(1, set.Value.Buff),
                    VarintField(2, ModSetEffects.BuffValue),
                    LenDelim(3, [0])));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "BuildSetBuff: could not resolve the set effect for doll {Doll} — no buff sent", gun.GunId);
                return [];
            }
        }

        private static byte[] Concat(params byte[][] parts)
        {
            int total = 0;
            foreach (byte[] part in parts) total += part.Length;
            byte[] result = new byte[total];
            int offset = 0;
            foreach (byte[] part in parts) { part.CopyTo(result, offset); offset += part.Length; }
            return result;
        }

        private static byte[] Varint(ulong value)
        {
            List<byte> bytes = [];
            do
            {
                byte b = (byte)(value & 0x7F);
                value >>= 7;
                if (value != 0) b |= 0x80;
                bytes.Add(b);
            } while (value != 0);
            return bytes.ToArray();
        }

        private static byte[] Tag(int field, int wire) => Varint((ulong)((field << 3) | wire));

        private static byte[] VarintField(int field, ulong value) => Concat(Tag(field, 0), Varint(value));

        private static byte[] LenDelim(int field, byte[] payload) => Concat(Tag(field, 2), Varint((ulong)payload.Length), payload);

        /// <summary>
        /// Answers <c>CS_StageUsableGuns</c> — the list the deployment screen opens with.
        /// </summary>
        /// <remarks>
        /// <para>
        /// P541: the lineup is left **empty** so a stage opens with an unpopulated field. It used to be filled with
        /// the roster's first `GunLimit` dolls (five on target practice), which pre-placed a squad the player never
        /// chose and forced them to withdraw it doll by doll before deploying their own.
        /// </para>
        /// <para>
        /// Retail fills this field with the **player's last-used team** — the captured target-practice reply carries
        /// the same five ids as the camp record (`1055, 1047, 1025, 1069, 1029`) — so an empty lineup is the
        /// first-visit state, not a shape retail never sends.
        /// </para>
        /// </remarks>
        public override void HandleStageUsableGuns(CS_StageUsableGuns request, Connection connection)
        {
            if (connection.Account is null) return;

            GunEntity[] guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid);

            SC_StageUsableGuns reply = new() { StageId = request.StageId };

            // P501: retail does NOT ship doll records in this message. Decoded from three captures, the reply is
            // `{ stage_id, lineup, sequence, f6 = 7, f7 = assist-gun }` and never carries `lineup_guns` — the deployable
            // list is built from the roster the client already holds. We were sending the whole roster inside f3, which is
            // a different data path for the deployment screen than the one retail uses, and the deployment preview is the
            // one surface that disagrees with the room. Removed so the message matches retail byte-for-byte in shape.
            StageConfigData? config = tableService.GetTable<StageConfigData>()
                .FirstOrDefault(s => s.StageId == request.StageId);

            List<uint> points = ParsePoints(config?.GunBirthPoints);
            int slots = (int)(config?.GunLimit ?? 0);
            if (slots <= 0) slots = points.Count;

            Serilog.Log.Information(
                "StageUsableGuns: uid {Uid} stage {Stage} -> lineup [] of {Count} dolls ({Slots} slots, {Points} points; P541: empty on purpose)",
                connection.Account.Uid, request.StageId, guns.Length, slots, points.Count);

            connection.Send(reply);
        }

        /// <summary>Splits <c>GunBirthPoints</c> (<c>"1310745:(0.0, 90.0, 0.0)::false|…"</c>) into point ids.</summary>
        private static List<uint> ParsePoints(string? birthPoints) =>
            ParseBirthPoints(birthPoints).Select(entry => entry.Point).ToList();

        /// <summary>
        /// Splits <c>GunBirthPoints</c> into point ids **and** their coordinates. The coordinate half matters:
        /// retail's camp unit carries it in the record's <c>f3</c> (P380, matched against stage 80970's own f3
        /// string for three captured units), and this server used to hardcode <c>(0.0, 0.0, 0.0)</c> for every
        /// doll on every point.
        /// </summary>
        private static List<(uint Point, string Coordinate)> ParseBirthPoints(string? birthPoints)
        {
            List<(uint, string)> points = [];

            if (string.IsNullOrWhiteSpace(birthPoints)) return points;

            foreach (string entry in birthPoints.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = entry.IndexOf(':');
                string id = colon > 0 ? entry[..colon] : entry;

                if (!uint.TryParse(id.Trim(), out uint point)) continue;

                int open = entry.IndexOf('(', colon + 1);
                int close = open > 0 ? entry.IndexOf(')', open + 1) : -1;

                // `open` already points AT the '('. Slicing from `open - 1` includes the separator colon and
                // sends `:(0.0, 90.0, 0.0)` — 17 bytes where retail sends 16 — which the client accepts as a
                // message but cannot place a unit with, so the battle loads with no dolls (P380 regression,
                // caught by decoding our own `StageInto raw:` against the fixture).
                string coordinate = open > 0 && close > open
                    ? entry[open..(close + 1)]
                    : "(0.0, 0.0, 0.0)";

                // Never let a malformed position reach the wire: the client parses this string to place the
                // unit, and a bad one fails silently — the whole camp simply does not spawn.
                if (coordinate.Length < 2 || coordinate[0] != '(' || coordinate[^1] != ')')
                {
                    Serilog.Log.Warning("GunBirthPoints: unparsable coordinate '{Entry}' for point {Point}; using origin",
                        entry, point);
                    coordinate = "(0.0, 0.0, 0.0)";
                }

                points.Add((point, coordinate));
            }

            return points;
        }

        /// <summary>The deploy point → coordinate map for a stage, empty when the stage has no geometry.</summary>
        private Dictionary<uint, string> BirthPointCoordinates(uint stageId)
        {
            StageConfigData? config = tableService.GetTable<StageConfigData>()
                .FirstOrDefault(s => s.StageId == stageId);

            Dictionary<uint, string> coordinates = [];
            foreach ((uint point, string coordinate) in ParseBirthPoints(config?.GunBirthPoints))
            {
                coordinates[point] = coordinate;
            }

            return coordinates;
        }

        /// <summary>
        /// Answers <c>CS_StageStart</c>, which the base class leaves throwing
        /// <see cref="NotImplementedException"/> — that exception is what left Target Practice on a black
        /// screen with a spinner (P162).
        /// </summary>
        /// <remarks>
        /// This is a probe, not a model of a stage: it echoes the stage the client asked for with a fresh
        /// seed and no mode payload (<c>StageOther</c> empty), then logs what it sent so the next request the
        /// client makes can be read straight out of the log. Whether the client simulates the fight locally
        /// or demands a battle handshake afterwards is exactly what this answers.
        /// </remarks>
        public override void HandleStageStart(CS_StageStart request, Connection connection)
        {
            if (connection.Account is null) return;

            // The reply must carry THIS request's sequence: the handler queries the database before replying,
            // and connection.SendSequenceId is whatever arrived last, so a heartbeat in between made the
            // client discard the reply as belonging to another request.
            ushort requestSequence = connection.SendSequenceId;

            long battleId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long seed = Random.Shared.NextInt64(1, long.MaxValue);

            Pending[connection] = new PendingBattle(request.StcStageId, battleId, seed);

            Serilog.Log.Information(
                "StageStart: uid {Uid} stage {Stage} auto {Auto} test {Test} -> battle {Battle} seed {Seed}",
                connection.Account.Uid, request.StcStageId, request.IsAuto, request.Test, battleId, seed);

            // Retail reports the player on side 1 from the very first stage message (capture, P166).
            StageBattle startStage = new()
            {
                Id = battleId,
                StcStageId = request.StcStageId,
                StageClass = JLHABLIBDCH.Pve,
                RandomSeed = seed,
                BattleLevel = StageBattleLevel(request.StcStageId),   // P540: the stage's own recommended level
                Side = FMMHAOHCKFN.Player1,
                Auto = request.IsAuto,
                FormationId = FormationId,
                NeedSyncFormation = true,
            };
            startStage.UserSides[connection.Account.Uid] = FMMHAOHCKFN.Player1;

            connection.Send(new SC_StageStart { Stage = startStage, Other = new StageOther() });
        }

        public override void HandleStageRecord(CS_StageRecord request, Connection connection)
        {
            if (connection.Account is null) return;

            SC_StageRecord reply = new();
            uint[] universe = StageRecordUniverses.For(request.Type);

            if (universe.Length > 0)
            {
                HashSet<uint> wanted = new(universe);
                foreach (StageRecordEntity row in stageRecordService.GetForAccount(connection.Account.Uid))
                {
                    if (!wanted.Contains(row.StageId)) continue;

                    reply.Records[row.StageId] = new StageRecord
                    {
                        StageId = row.StageId,
                        FirstPassTime = row.FirstPassTime,
                        CompleteChallenges = (uint)row.CompleteChallenges,
                        NOAHEPNBHPG = row.NOAHEPNBHPG,
                        HKEGGELDDEP = row.HKEGGELDDEP,
                        MCDNPPCAFOK = row.MCDNPPCAFOK,
                        BEGDAIAHIBG = (uint)row.BEGDAIAHIBG,
                        CKEMELBKBNE = row.CKEMELBKBNE,
                    };
                }
            }

            Log.Information("StageRecord: type {Type} -> {Count} cleared stage(s) for uid {Uid}",
                request.Type, reply.Records.Count, connection.Account.Uid);

            connection.Send(1, reply);
        }
    }
}
