using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Protocol;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Repositories;
using ElmoSimulator.GameServer.Extensions;
using ElmoSimulator.GameServer.Services;
using Serilog;
using static ElmoSimulator.Common.Proto.DarkZoneBuff.Types;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class GunWeaponHandler(
        IInventoryService inventoryService,
        IWeaponRepository weaponRepository,
        ITableService tableService,
        ElmoSimulatorDbContext db) : GunWeaponHandlerBase
    {
        /// <summary>
        /// Weapon level-up. Unimplemented in the base class, so the client's click threw
        /// NotImplementedException and nothing happened. The level is applied directly; the EXP / cash cost is not
        /// charged, which is intentional on a private server.
        /// </summary>
        public override void HandleGunWeaponLvUp(CS_GunWeaponLvUp request, Connection connection)
        {
            if (connection.Account is null) return;

            WeaponEntity? weapon = inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid)
                .FirstOrDefault(candidate => candidate.Id == request.Id);

            if (weapon is null)
            {
                Serilog.Log.Warning("GunWeaponLvUp: uid {Uid} has no weapon {Weapon}", connection.Account.Uid, request.Id);
                return;
            }

            uint maxLevel = MaxWeaponLevel(weapon.BreakTimes);
            uint target = request.Level == 0 ? (uint)weapon.Level + 1 : request.Level;

            if (target <= (uint)weapon.Level || target > maxLevel)
            {
                // Echo the current state so the client re-renders what it already has.
                Serilog.Log.Information("GunWeaponLvUp refused: weapon {Weapon} level {Level}, requested {Target} (max {Max})",
                    weapon.Id, weapon.Level, target, maxLevel);
                connection.Send(new SC_GunWeaponUp
                {
                    Id = weapon.Id,
                    Level = (uint)weapon.Level,
                    Exp = weapon.CurExp,
                    IsOverflow = false,
                });
                return;
            }

            weapon.Level = (int)target;
            weaponRepository.SaveChanges();

            Serilog.Log.Information("GunWeaponLvUp: weapon {Weapon} -> level {Level}", weapon.Id, weapon.Level);

            connection.Send(new SC_GunWeaponUp
            {
                Id = weapon.Id,
                Level = (uint)weapon.Level,
                Exp = weapon.CurExp,
                IsOverflow = false,
            });
        }

        /// <summary>Level cap for a weapon's current break rank, from the client's own GunWeaponExpData.</summary>
        private uint MaxWeaponLevel(int breakTimes)
        {
            try
            {
                uint max = 0;
                foreach (ElmoSimulator.Common.Table.GunWeaponExpData row in
                         tableService.GetTable<ElmoSimulator.Common.Table.GunWeaponExpData>())
                {
                    if (row.Rank != 0 && row.Rank != (uint)breakTimes) continue;
                    if (row.Level > max) max = row.Level;
                }

                return max == 0 ? 60u : max;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "GunWeaponLvUp: weapon level table unavailable, assuming 60");
                return 60;
            }
        }

        public override void HandleGunWeapons(CS_GunWeapons request, Connection connection)
        {
            if (connection.Account == null) return;

            SC_GunWeapons scGunWeapons = new SC_GunWeapons();

            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid))
            {
                scGunWeapons.Weapons.Add(weapon.ToProtoWeapon());

                if (weapon.GunId != 0)
                    scGunWeapons.FEDCFGGDNBN[weapon.Id] = weapon.GunId;
            }

            connection.SendAutoEncrypted(scGunWeapons);
        }

        /// <summary>
        /// `CS_GetGunWeaponModLockPlan` (11146) — the account's attachment **auto-lock plan**, answered as an empty
        /// plan, because this account has none (P343).
        /// </summary>
        /// <remarks>
        /// <para>
        /// This handler used to answer with a fabricated **17-row** table: slot lists `{1,2,9}` / `{1,2,4}` /
        /// `{1,2,10}`, kinds 2 and 3, entry indices 0-16, header flag `KJDFHNBFOMB = false`. It was invented when the
        /// route was first mapped, and the tell is the type: a `SimCombatMythicInfo` was reused as the plan-entry
        /// message, which is a copy-paste from the SimCombat work, not a decode. The effect on this client was that
        /// **every dropped attachment rendered as Locked** while the lock-plan screen itself reported no plan in
        /// action (operator, 2026-10-31) — the header said "no plan" while seventeen rows still described one.
        /// </para>
        /// <para>
        /// Retail's real reply is in **every** committed capture (`SC_GetGunWeaponModLockPlan`, 11147, **306 B**:
        /// `steam6`, `steam8`, `steam9`, `retail3`, `mica-pull`, `steam3.0-target-study`): `f1.KJDFHNBFOMB = true`,
        /// then five `f2` rows whose type lists run to 21/29/30/33 and whose kinds are 2/3/4, one row present with no
        /// list at all. So retail's account *has* a plan configured; ours has none, and the honest answer for an
        /// account with no plan is an empty plan — not an invented one.
        /// </para>
        /// <para>
        /// Per-attachment locking is a separate toggle (`CS_GunWeaponModLockUnlock`, 11064/11065, request
        /// `{ id }` and reply `{ id, locked }` — a toggle with no intent field), and it is still unimplemented. It
        /// writes no field we know of either: across all **1,097** retail `GunWeaponMod` records in
        /// `steam3.0-target-study.pcap`, `locked` (f3) is present and **non-zero on every one** (min 18,023,436, max
        /// 2.39e18), so f3 is the base stat roll and cannot be the per-item lock flag.
        /// </para>
        /// <para>
        /// **P344b — three plan shapes have now been eliminated, and this one is honest: no plan.**
        /// (1) empty `FJKJEJJPNLI` — every drop still locked; (2) retail's captured 306 B plan verbatim
        /// (`Data/`-served, `KJDFHNBFOMB = true` with type lists {1,2,9,10,21,29,30,33}, none of which our pool's
        /// types 3/4 or slots 53/54 match) — every drop still locked; (3) flag `true` with zero rules — same. So the
        /// lock is **not** the plan.
        /// </para>
        /// <para>
        /// What is also eliminated by measurement: the mod record (our grant is field-for-field the shape retail's six
        /// captured grants carry — id, stc, `locked`, power, exp; the only deltas are `exp` 1 vs 2 and retail omitting
        /// the power on 2 of 6, neither of which is a flag); `locked` (f3) as the flag (1,097 retail records, all
        /// non-zero, and it is the stat roll); and the `SC_GunWeaponMods` map `OKPBGHGHPCH`, which is now identified —
        /// **107 entries, 27 distinct values, never more than 4 per value** = `modId → weapon row id` for *installed*
        /// attachments, not a lock list.
        /// </para>
        /// <para>
        /// A grant-time push of 11065 was tried and reverted the same session: it does unlock the tile but the client
        /// raises a player-facing **“Unlocked”** banner before the rewards appear (operator's screenshot). Unlocking is
        /// the player's action; the server must not perform it on their behalf. The remaining question is what retail
        /// actually shows for a freshly acquired attachment — answered by looking at retail, not by another guess.
        /// </para>
        /// </remarks>
        public override void HandleGunWeaponModLockPlan(CS_GunWeaponModLockPlan request, Connection connection)
        {
            // The player flipping the auto-lock switch. Stored per account, because the rows only say which attachments
            // would be locked; this says whether the client locks any of them at all. Answered with the state actually
            // held, so the switch cannot drift from the server.
            if (connection.Account == null) return;

            ModLockPlans.SetAutoLock(connection.Account.Uid, request.KJDFHNBFOMB);
            connection.Send(new SC_GunWeaponModLockPlan { HKBKJOJOBOB = ModLockPlans.IsAutoLockOn(connection.Account.Uid) });

            // The client decides at grant time from the plan **it holds**, and it only ever fetches that on 11146 (once, at
            // login). Flipping the switch without re-serving the plan left the client's copy still saying "off", which is
            // exactly what the operator hit on 2026-10-31: switch on, a matching Burn attachment, no lock. Push the whole
            // plan after every change so the two cannot disagree.
            PushLockPlan(connection, connection.Account.Uid);
        }

        /// <summary>
        /// Serves the whole lock plan and the auto-lock switch — the two messages the client needs to evaluate a grant.
        /// </summary>
        /// <remarks>
        /// Sent on `11146` and again after anything that changes the plan or the switch (11144/11148/11150), because the
        /// client evaluates auto-lock with the copy it was last handed, not by re-asking.
        /// </remarks>
        private static void PushLockPlan(Connection connection, uint uid)
        {
            connection.Send(new SC_GetGunWeaponModLockPlan { DEOAAPJBIGP = ModLockPlans.Build(uid) });
            connection.Send(new SC_GunWeaponModLockPlan { HKBKJOJOBOB = ModLockPlans.IsAutoLockOn(uid) });
        }

        public override void HandleGetGunWeaponModLockPlan(CS_GetGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account == null) return;

            uint uid = connection.Account.Uid;
            PushLockPlan(connection, uid);

            Log.Information("GetGunWeaponModLockPlan: uid {Uid} -> 16 rows, {Rules} rule(s), auto-lock {State}",
                uid, ModLockPlans.RuleCount(uid), ModLockPlans.IsAutoLockOn(uid) ? "on" : "off");
        }

        /// <summary>
        /// Plan editing — **add or replace one rule** (P347).
        /// </summary>
        /// <remarks>
        /// Unimplemented until P347, which is why entering the dialog's settings froze the client: the generated base threw
        /// <c>NotImplementedException</c>, the dispatcher swallowed it and sent nothing, and the dialog waited forever.
        /// The reply echoes the **row** that changed, which is what the client redraws from.
        /// </remarks>
        public override void HandleSetGunWeaponModLockPlan(CS_SetGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account == null) return;

            connection.Send(new SC_SetGunWeaponModLockPlan
            {
                CLMMDIGBOJC = ModLockPlans.SetRule(
                    connection.Account.Uid, request.BEFHELAINLN, request.ODMAMCEEMBD, request.CEAEBKMHDCJ, request.IFKCJEAGCFH),
            });

            PushLockPlan(connection, connection.Account.Uid);
        }

        /// <summary>Plan editing — **remove one rule**; the reply echoes the row that changed (P347).</summary>
        public override void HandleDelGunWeaponModLockPlan(CS_DelGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account == null) return;

            connection.Send(new SC_DelGunWeaponModLockPlan
            {
                CLMMDIGBOJC = ModLockPlans.DeleteRule(
                    connection.Account.Uid, request.BEFHELAINLN, request.ODMAMCEEMBD),
            });

            PushLockPlan(connection, connection.Account.Uid);
        }

        /// <summary>Bulk unlock of owned attachments (P347); the reply states the ids and <c>locked = false</c>.</summary>
        public override void HandleUnlockGunWeaponModLockPlan(CS_UnlockGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account == null) return;

            Log.Information("UnlockGunWeaponModLockPlan: uid {Uid} unlocks {Count} attachment(s)",
                connection.Account.Uid, request.JNADCNCACDA.Count);

            connection.Send(new SC_UnlockGunWeaponModLockPlan { Ids = { request.JNADCNCACDA }, Locked = false });
        }

        public override void HandleGunWeaponMods(CS_GunWeaponMods request, Connection connection)
        {
            if (connection.Account == null) return;

            connection.SendAutoEncrypted(BuildWeaponMods(inventoryService, connection.Account.Uid));
        }

        /// <summary>
        /// The account's whole attachment list, built in one place so the request path and the login push cannot
        /// disagree about it.
        /// </summary>
        /// <remarks>
        /// Retail **pushes** `SC_GunWeaponMods` (11061): `steam3.0-target-study.pcap` holds 22 emissions of the
        /// 1,281-byte list against a single `CS_GunWeaponMods` request, the same shape as the roster and the
        /// player counters. Our server only ever answered the request, and the 3.0 client does not reliably send
        /// it — a login on 2026-10-30 20:37 asked nothing, so the attachment store (which reads the cached list)
        /// rendered "Own 0/1800" and "No Weapon Attachments" while `WeaponMods` held eight valid rows (P333).
        /// `SC_NewGunWeaponMod` (11062) is not a substitute: it feeds the grant, not the store's list.
        /// </remarks>
        internal static SC_GunWeaponMods BuildWeaponMods(IInventoryService inventoryService, uint uid)
        {
            SC_GunWeaponMods response = new();
            foreach (WeaponModEntity mod in inventoryService.GetPlayerInventory<WeaponModEntity>(uid))
                response.Mods.Add(mod.ToProtoWeaponMod());

            // `OKPBGHGHPCH` (f2) is the account's installed-attachment index: modId -> weapon row id. Retail sends it
            // with every `SC_GunWeaponMods` (107 entries on `steam6`, never more than four per weapon), and this server
            // never filled it — an empty map while the weapons carried attachments (P517). The refitting room's weapon
            // tile reads the map, which is why the pip survives a cleared weapon record: the client adds entries for
            // its own per-slot equips (Quick Equip works) and never removes them for a slot-less Remove All.
            foreach (WeaponEntity weapon in inventoryService.GetPlayerInventory<WeaponEntity>(uid))
            {
                if (weapon.EquippedModIds is not { Length: > 0 } slots) continue;

                foreach (uint modId in slots)
                {
                    if (modId != 0) response.OKPBGHGHPCH[modId] = weapon.Id;
                }
            }

            return response;
        }

        /// <summary>
        /// `CS_GunWeaponModLockUnlock` (11064) — the per-attachment lock toggle (P344).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Captured live from the operator's client on 2026-10-31: request payload `08 E5 02` =
        /// `{ id: 357 }` — **the mod row id and nothing else**, no intent field. The reply carries the resulting
        /// state: `SC_GunWeaponModLockUnlock { id, locked }`. Before this handler existed the base class threw
        /// `NotImplementedException`, the dispatcher swallowed it and sent nothing, and the store sat on its loading
        /// spinner (reported as "tried unlocking one, got a loading symbol").
        /// </para>
        /// <para>
        /// **Step 1 of two:** the reply always reports `locked = false`, because nothing on the wire carries a
        /// per-attachment lock flag to toggle — all 1,097 retail `GunWeaponMod` records carry `locked` (f3) non-zero
        /// and f3 is the base stat roll (a random value there destroys the stat block). What matters now is whether the
        /// client *keeps* the unlocked state across a relog: if it does, the state is client-local and the server has
        /// nothing to store; if it reverts, the client derives it from something we send and that is the next target.
        /// Do not add a `WeaponMods` column before that test answers it.
        /// </para>
        /// </remarks>
        public override void HandleGunWeaponModLockUnlock(CS_GunWeaponModLockUnlock request, Connection connection)
        {
            if (connection.Account is null) return;

            Log.Information("GunWeaponModLockUnlock: uid {Uid} mod {Mod} -> replying unlocked", connection.Account.Uid, request.Id);

            connection.Send(new SC_GunWeaponModLockUnlock { Id = request.Id, Locked = false });
        }

        /// <summary>
        /// Attachment slots on a weapon — retail 3.0's `f30.f9` carries exactly four (P427/P428).
        /// </summary>
        private const int AttachmentSlots = 4;

        /// <summary>
        /// `CS_GunWeaponModBelong` (11068) — equip / unequip an attachment on a weapon.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **This was the equip blocker.** The generated base threw `NotImplementedException`, the dispatcher
        /// swallowed it and sent nothing, and the button sat on its spinner for ever. It is also the only path that
        /// fills `Weapons.EquippedModIds`, so nothing downstream — a doll actually wearing an attachment, `f30.f9`,
        /// the attachment's contribution to the battle stat map — was reachable before it answered.
        /// </para>
        /// <para>
        /// Request measured 2026-11-03 14:59:24 from our own client (Faye, fourth slot), 8 B:
        /// `08 D8 10 10 04 18 C5 02` = `{ weaponId: 2136, slot: 4, weaponModId: 325 }`. Both ids are **row ids** and
        /// were resolved against the database rather than assumed: `Weapons.Id = 2136` is the weapon on gun `1043`
        /// (definition `10433`), `WeaponMods.Id = 325` is the instance with definition `110121353`. `slot` is
        /// **1-based** (this client sent `4` for the fourth slot) — the same convention as the Remoulding Pattern's
        /// six slots — and `weaponModId = 0` clears the slot.
        /// </para>
        /// <para>
        /// The reply is retail's echo shape and **nothing else**: the same three fields back. The state handlers in
        /// this family are echo-only (11164/11165, 11181/11182) and a state reply followed by a roster or list push
        /// re-renders from cached data and breaks the second action of the session (P376). A refusal echoes the
        /// slot's *current* contents rather than the request — silence is the spinner, and echoing the request would
        /// claim an equip that did not happen.
        /// </para>
        /// <para>
        /// **Remove All's reply is retail's, measured** (P519, `gf2-captures/20261129-141429-retail-remove-all`): ONE
        /// main message at the request's sequence id, holding four `SC_GunWeaponModBelong` packets — slot 1..4, each
        /// carrying the mod id that was **just removed** (the pre-clear value) and **no weapon id**. Nothing follows:
        /// no roster, no mod list, no remove/add. The client knows it asked for Remove All; the echoes tell it which
        /// instances were detached, and the slots clear from the request's own context. Four *separate* messages with
        /// the same sequence id are de-duplicated by this client (P509), which is why every earlier shape moved at
        /// most one tile.
        /// </para>
        /// </remarks>
        public override void HandleGunWeaponModBelong(CS_GunWeaponModBelong request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;

            WeaponEntity? weapon = db.Weapons.FirstOrDefault(candidate =>
                candidate.Id == request.WeaponId && candidate.Account.Uid == uid);

            if (weapon is null)
            {
                Log.Warning("GunWeaponModBelong: uid {Uid} owns no weapon {Weapon}", uid, request.WeaponId);

                connection.Send(new SC_GunWeaponModBelong { WeaponId = request.WeaponId, Slot = request.Slot });
                return;
            }

            // Slot-indexed, zero-filled to the full width so `0` means "empty slot" rather than "absent element".
            uint[] slots = (uint[])weapon.EquippedModIds.Clone();
            if (slots.Length < AttachmentSlots) Array.Resize(ref slots, AttachmentSlots);

            // "Remove All": the client sends `{ weaponId }` alone — no slot, no attachment. That is not slot 1;
            // treating it as such cleared `slots[0]` and left the other three attached, so the button appeared to
            // do nothing on a weapon with several attachments (P508). Clear every slot.
            if (request.Slot == 0 && request.WeaponModId == 0)
            {
                // P519 — the retail capture ends the guessing. A slot-less Remove All is answered with ONE main message
                // holding FOUR SC_GunWeaponModBelong packets, all at the request's sequence id, each naming the slot
                // and the mod id that was just REMOVED (the pre-clear value), with weapon_id omitted (0):
                //
                //   client seq 304  11068  { weaponId: 40 }
                //   server seq 304  11069  slot 1, mod 732 | slot 2, mod 1255 | slot 3, mod 598 | slot 4, mod 746
                //
                // Nothing else follows — no roster, no mod list, no remove/add. And it works: retail's open attachment
                // page cleared to "No attribute bonus" with that reply alone. The client knows it asked for Remove All;
                // the echoes tell it which instances were detached (so the mod store can free them), and the slots are
                // cleared by the request's context. Four separate messages with the same seq are de-duplicated (P509),
                // which is why our earlier attempts only ever moved one tile.
                uint[] removed = (uint[])slots.Clone();
                Array.Clear(slots);
                weapon.EquippedModIds = slots;
                db.SaveChanges();

                Log.Information(
                    "GunWeaponModBelong: uid {Uid} weapon {Weapon} remove-all -> cleared [{Removed}]",
                    uid, weapon.Id, string.Join(",", removed));

                connection.Send(removed
                    .Take(AttachmentSlots)
                    .Select((modId, index) => new SC_GunWeaponModBelong
                    {
                        Slot = (uint)(index + 1),
                        WeaponModId = modId,
                    })
                    .ToArray());

                return;
            }

            // 1-based on the wire; slot 0 is treated as the first slot, as the Remoulding Pattern's handler does.
            int slot = request.Slot == 0 ? 0 : (int)request.Slot - 1;

            if (slot < 0 || slot >= AttachmentSlots)
            {
                Log.Warning("GunWeaponModBelong refused: slot {Slot} is outside 1..{Count}", request.Slot, AttachmentSlots);

                connection.Send(new SC_GunWeaponModBelong
                {
                    WeaponId = weapon.Id,
                    Slot = request.Slot,
                    WeaponModId = slots[Math.Clamp(slot, 0, AttachmentSlots - 1)],
                });
                return;
            }

            if (request.WeaponModId != 0)
            {
                WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                    candidate.Id == request.WeaponModId && candidate.Account.Uid == uid);

                if (mod is null)
                {
                    Log.Warning("GunWeaponModBelong refused: uid {Uid} owns no attachment {Mod}", uid, request.WeaponModId);

                    connection.Send(new SC_GunWeaponModBelong
                    {
                        WeaponId = weapon.Id,
                        Slot = request.Slot,
                        WeaponModId = slots[slot],
                    });
                    return;
                }

                // One instance occupies one slot: clear it from every other element of every weapon first, including
                // this weapon's own other slots (so this clone must be cleared as well, not just the tracked rows).
                for (int index = 0; index < slots.Length; index++)
                    if (slots[index] == request.WeaponModId) slots[index] = 0;

                foreach (WeaponEntity other in db.Weapons.Where(candidate => candidate.Account.Uid == uid).ToList())
                {
                    if (other.Id == weapon.Id || !other.EquippedModIds.Contains(request.WeaponModId)) continue;

                    uint[] cleared = (uint[])other.EquippedModIds.Clone();
                    for (int index = 0; index < cleared.Length; index++)
                        if (cleared[index] == request.WeaponModId) cleared[index] = 0;

                    other.EquippedModIds = cleared;
                }

                slots[slot] = request.WeaponModId;
            }
            else
            {
                slots[slot] = 0;
            }

            weapon.EquippedModIds = slots;
            db.SaveChanges();

            Log.Information(
                "GunWeaponModBelong: uid {Uid} weapon {Weapon} slot {Slot} -> attachment {Mod} ([{Slots}])",
                uid, weapon.Id, request.Slot, slots[slot], string.Join(",", weapon.EquippedModIds));

            connection.Send(new SC_GunWeaponModBelong
            {
                WeaponId = weapon.Id,
                Slot = request.Slot,
                WeaponModId = slots[slot],
            });
        }

        /// <summary>
        /// `CS_GunWeaponModRedDotClear` (11056) — clear the "new" dot on attachments.
        /// </summary>
        /// <remarks>
        /// Fires right after an equip: 2026-11-03 15:04:43, six seconds after the first `11069`, the client sent
        /// `0A 02 C5 02` = `{ EIONDNAHHFF: [325] }` — the attachment it had just equipped. It was unimplemented, so
        /// every equip left a `NotImplementedException` in the log. Request and reply are the same shape
        /// (`repeated uint32`), the same echo contract as the weapon-level 11042 above, so this echoes the ids.
        /// </remarks>
        public override void HandleGunWeaponModRedDotClear(CS_GunWeaponModRedDotClear request, Connection connection)
        {
            connection.Send(new SC_GunWeaponModRedDotClear
            {
                EIONDNAHHFF = { request.EIONDNAHHFF },
            });
        }

        public override void HandleGunWeaponSkinItems(CS_GunWeaponSkinItems request, Connection connection)
        {
            if (connection.Account == null)
            {
                connection.Send(new SC_GunWeaponSkinItems { PGMKLGCFAOF = { } });
                return;
            }

            SC_GunWeaponSkinItems response = new SC_GunWeaponSkinItems();
            foreach (WeaponSkinEntity weaponSkin in inventoryService.GetPlayerInventory<WeaponSkinEntity>(connection.Account.Uid))
                response.PGMKLGCFAOF[weaponSkin.WeaponSkinId] = 1;

            connection.Send(response);
        }

        /// <summary>
        /// Attachment calibration — the **Calibrate** button on an attachment.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The client sends <c>CS_GunWeaponModPolarization</c> (11073) as `{ id, items: {8307: n} }` — the attachment
        /// instance and the materials it took out of the bag — and keeps a loading spinner up until
        /// <c>SC_GunWeaponModPolarization</c> (11074) arrives. Nothing answered it, so the screen spun for ever (P367).
        /// </para>
        /// <para>
        /// The reply is `{ id, mod }`: the mod record with its new **suit** vector (see <see cref="AttachmentCalibration"/>),
        /// re-rolled from the definition's own affix table. Every refusal path answers with the *current* record rather
        /// than staying silent — the client replaces its copy from this message, so an echo is the difference between
        /// "nothing happened" and a spinner.
        /// </para>
        /// </remarks>
        public override void HandleGunWeaponModPolarization(CS_GunWeaponModPolarization request, Connection connection)
        {
            if (connection.Account is null)
            {
                connection.Send(new SC_GunWeaponModPolarization { Id = request.Id, FKBCLPBCILC = request.FKBCLPBCILC });
                return;
            }

            uint uid = connection.Account.Uid;

            WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                candidate.Id == request.Id && candidate.Account.Uid == uid);

            if (mod is null)
            {
                Log.Warning("GunWeaponModPolarization: uid {Uid} owns no attachment {Mod}", uid, request.Id);
                connection.Send(new SC_GunWeaponModPolarization { Id = request.Id, FKBCLPBCILC = request.FKBCLPBCILC });
                return;
            }

            // Roll before charging: a definition with no affix table must not cost the player materials. The base
            // roll decides how many multipliers the vector needs — a four-stat muzzle gets four (P369).
            ulong? suit = AttachmentCalibration.Roll(tableService, mod.WeaponModId, mod.Uid);

            if (suit is null)
            {
                Log.Warning("GunWeaponModPolarization: no calibratable affix table for stc {Stc} (attachment {Mod})",
                    mod.WeaponModId, mod.Id);

                connection.Send(new SC_GunWeaponModPolarization
                {
                    Id = mod.Id,
                    Mod = mod.ToProtoWeaponMod(),
                    FKBCLPBCILC = request.FKBCLPBCILC,
                });

                return;
            }

            List<ItemEntity> stock = db.Items.Where(item => item.Account.Uid == uid).ToList();

            foreach (KeyValuePair<uint, uint> cost in request.Items)
            {
                ItemEntity? held = stock.FirstOrDefault(item => item.ItemId == cost.Key);

                if (held is null || held.Count < cost.Value)
                {
                    Log.Information(
                        "GunWeaponModPolarization refused: attachment {Mod} needs {Count} x item {Item}, held {Have}",
                        mod.Id, cost.Value, cost.Key, held?.Count ?? 0);

                    connection.Send(new SC_GunWeaponModPolarization
                    {
                        Id = mod.Id,
                        Mod = mod.ToProtoWeaponMod(),
                        FKBCLPBCILC = request.FKBCLPBCILC,
                    });

                    return;
                }
            }

            foreach (KeyValuePair<uint, uint> cost in request.Items)
            {
                ItemEntity held = stock.First(item => item.ItemId == cost.Key);
                held.Count -= (int)cost.Value;

                if (held.Count <= 0) db.Items.Remove(held);
            }

            // Only the calibration vector changes. `exp` (f6) is the attachment's lock state, not a calibration
            // marker: retail's calibrated sample happened to be a locked instance (`exp = 1`), and writing 1 here
            // would silently lock every calibrated attachment (P367).
            //
            // The old vector is kept because the success dialog offers **Restore** as well as Confirm, and Restore
            // (11077) carries no values of its own — the server is the only side that can undo the roll.
            mod.PreviousSuit = mod.Field7;
            mod.Field7 = suit.Value;
            db.SaveChanges();

            Log.Information("GunWeaponModPolarization: attachment {Mod} (stc {Stc}) calibrated -> suit {Suit}",
                mod.Id, mod.WeaponModId, suit.Value);

            connection.Send(new SC_GunWeaponModPolarization
            {
                Id = mod.Id,
                Mod = mod.ToProtoWeaponMod(),
                FKBCLPBCILC = request.FKBCLPBCILC,
            });
        }

        /// <summary>
        /// **Confirm** on the calibration-success dialog.
        /// </summary>
        /// <remarks>
        /// The client sends `CS_GunWeaponModContinuouslyPolarization` (12702) — `{ id, repeated costs, bool }`, one
        /// cost entry per calibration the dialog covers — and waits for
        /// `SC_GunWeaponModContinuouslyPolarization` (12703) `{ id, repeated uint64 }`. Our calibration applies its
        /// roll immediately, so accepting is a no-op on state: the reply confirms the vector the attachment now
        /// carries. Confirming also clears the restore point, because there is nothing left to undo.
        /// </remarks>
        public override void HandleGunWeaponModContinuouslyPolarization(
            CS_GunWeaponModContinuouslyPolarization request, Connection connection)
        {
            SC_GunWeaponModContinuouslyPolarization reply = new() { Id = request.Id };

            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;

                WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                    candidate.Id == request.Id && candidate.Account.Uid == uid);

                if (mod is null)
                {
                    Log.Warning("GunWeaponModContinuouslyPolarization: uid {Uid} owns no attachment {Mod}", uid, request.Id);
                }
                else
                {
                    reply.GENGCMEPHFM.Add(mod.Field7);

                    if (mod.PreviousSuit != 0)
                    {
                        mod.PreviousSuit = 0;
                        db.SaveChanges();
                    }

                    Log.Information("GunWeaponModContinuouslyPolarization: attachment {Mod} confirmed at suit {Suit}",
                        mod.Id, mod.Field7);
                }
            }

            connection.Send(reply);
        }

        /// <summary>
        /// **Extreme Calibration** — the player picked one of the candidates that 12702 offered.
        /// </summary>
        /// <remarks>
        /// <para>
        /// `CS_GunWeaponModContinuouslyPolarizationSelect` (12704) carries `{ id, index }` and is the only point at
        /// which the attachment changes: the server writes the chosen vector, clears the restore point, answers
        /// `SC_…Select` (12705) echoing the index, and pushes `SC_…Reset` (12706) so the client drops its candidate
        /// list.
        /// </para>
        /// <para>
        /// Because every candidate 12702 hands out is <see cref="AttachmentCalibration.MaxVector"/>, the pick is
        /// deterministic: the attachment ends fully calibrated whether the player takes the first entry or the last.
        /// Retail's model is "gradually maximize"; this server applies the maximum outright at the operator's request
        /// (P368).
        /// </para>
        /// </remarks>
        public override void HandleGunWeaponModContinuouslyPolarizationSelect(
            CS_GunWeaponModContinuouslyPolarizationSelect request, Connection connection)
        {
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;

                WeaponModEntity? mod = db.WeaponMods.FirstOrDefault(candidate =>
                    candidate.Id == request.Id && candidate.Account.Uid == uid);

                if (mod is null)
                {
                    Log.Warning("GunWeaponModContinuouslyPolarizationSelect: uid {Uid} owns no attachment {Mod}",
                        uid, request.Id);
                }
                else
                {
                    // Idempotent by design: 12702 already applied the chips' worth of progress, so a select that
                    // follows must not overwrite it with a maximum vector. Echo the record and log the index; if a
                    // capture ever shows the client relying on this message to commit, the change belongs here (P368).
                    Log.Information(
                        "GunWeaponModContinuouslyPolarizationSelect: attachment {Mod} keeps suit {Suit} (index {Index})",
                        mod.Id, mod.Field7, request.LMLFNAACPPN);
                }
            }

            connection.Send(new SC_GunWeaponModContinuouslyPolarizationSelect
            {
                Id = request.Id,
                LMLFNAACPPN = request.LMLFNAACPPN,
            });

            connection.Send(new SC_GunWeaponModContinuouslyPolarizationReset());
        }

        public override void HandleGunWeaponModGetContinuouslyPolarization(CS_GunWeaponModGetContinuouslyPolarization request, Connection connection)
        {
                connection.Send(new SC_GunWeaponModGetContinuouslyPolarization
                {
                    NHJFCEMIPEO = new GEDLLJGMIED
                    {
                        AMKICOIHKPD = 0,
                        DDGMKANMOLN = 0,
                        GENGCMEPHFM = { },
                    },
                });
        }

        public override void HandleReplaceGunWeaponSkin(CS_ReplaceGunWeaponSkin request, Connection connection)
        {
            connection.Send(new SC_ReplaceGunWeaponSkin
            {
                Id = request.Id,
                GunId = request.GunId,
            });
        }

        public override void HandleUseGunWeaponSkin(CS_UseGunWeaponSkin request, Connection connection)
        {
            connection.Send(new SC_UseGunWeaponSkin
            {
                Id = request.Id,
                PMKFBMGBDNP = request.PMKFBMGBDNP,
            });
        }

        public override void HandleUnlockGunWeaponModSkin(CS_UnlockGunWeaponModSkin request, Connection connection)
        {
            connection.Send(new SC_UnlockGunWeaponModSkin
            {
                GunId = request.GunId,
            });
        }

        public override void HandleGunWeaponRedDotClear(CS_GunWeaponRedDotClear request, Connection connection)
        {
            connection.Send(new SC_GunWeaponRedDotClear
            {
                KNGOGHKBHBE = { request.KNGOGHKBHBE },
            });
        }

        public override void HandleGunWeaponBelong(CS_GunWeaponBelong request, Connection connection)
        {
            if (connection.Account == null) return;

            WeaponEntity[] weapons = inventoryService.GetPlayerInventory<WeaponEntity>(connection.Account.Uid);
            GunEntity[] guns = inventoryService.GetPlayerInventory<GunEntity>(connection.Account.Uid);

            GunEntity gun = guns.First(g => g.GunId == request.GunId);
            WeaponEntity previous = weapons.First(w => w.Id == gun.WeaponId);
            WeaponEntity weapon = weapons.First(w => w.Id == request.Id);

            if (previous.Id == weapon.Id)
            {
                connection.Send(new SC_GunWeaponBelong
                {
                    Id = request.Id,
                    GunId = request.GunId,
                });
                return;
            }

            if (weapon.GunId != 0 && weapon.GunId != request.GunId)
            {
                GunEntity otherGun = guns.First(g => g.GunId == weapon.GunId);
                otherGun.WeaponId = previous.Id;
                previous.GunId = otherGun.GunId;
            }
            else
            {
                previous.GunId = 0;
            }

            weapon.GunId = request.GunId;
            gun.WeaponId = request.Id;
            weaponRepository.SaveChanges();

            connection.Send(
                new SC_GunWeaponBelong { Id = previous.Id, GunId = previous.GunId },
                new SC_GunWeaponBelong { Id = weapon.Id, GunId = weapon.GunId });
        }

    }
}
