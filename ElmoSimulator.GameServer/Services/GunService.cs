using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Repositories;
using ElmoSimulator.Database.Services;
using Serilog;
using static ElmoSimulator.Common.Proto.GunWeaponLite.Types;

namespace ElmoSimulator.GameServer.Services
{
    public sealed class GunService(
        IGunRepository gunRepository,
        IAccountService accountService,
        ITableService tableService) : IGunService
    {
        public void AddAllGuns(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            List<GunData> gunData = tableService.GetTable<GunData>();

            var existingGunIds = new HashSet<uint>(account.Guns.Select(g => g.GunId));
            foreach (GunData gData in gunData.Where(d => d.Id != 0 && !existingGunIds.Contains(d.Id)))
            {
                GunEntity gun = CreateDefault(gData, level: 60, tableService);
                account.Guns.Add(gun);

                uint? defaultWeaponId = GetDefaultWeaponId(gData);
                if (defaultWeaponId is uint weaponId)
                {
                    WeaponEntity weapon = CreateDefaultWeapon(weaponId, gData.Id);
                    account.Weapons.Add(weapon);
                    gunRepository.SaveChanges();
                    gun.WeaponId = weapon.Id;

                    Log.Information("AddAllGuns: added gun {GunId} with weapon {WeaponId} (uid {WeaponUid}) for account {AccountUid}",
                        gData.Id, weapon.WeaponId, weapon.Id, accountUid);
                }
                else
                {
                    Log.Information("AddAllGuns: added gun {GunId} without default weapon for account {AccountUid}",
                        gData.Id, accountUid);
                }
            }

            gunRepository.SaveChanges();
        }

        public GunEntity[] GetPlayerGuns(uint accountUid)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            return account.Guns.ToArray();
        }

        public void AddGun(uint accountUid, GunEntity gun)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            GunData? data = tableService.GetTable<GunData>().FirstOrDefault(d => d.Id == gun.GunId);

            account.Guns.Add(gun);

            uint defaultWeaponId = GetDefaultWeaponId(data);
            WeaponEntity weapon = CreateDefaultWeapon(defaultWeaponId, gun.GunId);
            
            account.Weapons.Add(weapon);

            gunRepository.SaveChanges();

            gun.WeaponId = weapon.Id;
            gunRepository.SaveChanges();
        }

        public bool RemoveGun(uint accountUid, GunEntity gun)
        {
            var account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
            if (!account.Guns.Remove(gun))
                return false;

            gunRepository.SaveChanges();
            return true;
        }

        public static GunEntity CreateDefault(GunData data, int level, ITableService tables)
        {
            GunEntity gun = new()
            {
                GunId = data.Id,
                Level = level,
                // Exp is progress *within* the current level, and a freshly obtained doll has none: retail's own
                // level-1 dolls carry no `Gun.exp` field at all (proto3 omits zero), and neither do its level-60
                // dolls. This was 120 — the same literal as Energy, almost certainly a copy — which is not cosmetic:
                // `SC_GunLevelUp` charges `required - gun.Exp`, and GunLevelExpData prices level 2 at 2, so 120 exp
                // made the first ~12 levels free (P312).
                Exp = 0,
                Energy = 120,
                GunClass = level >= 60 ? 5u : 1u,
                CostumeId = data.GLMMIEHDLEG,
                CostumeParts = 0,
                // Neural Fortification starts at V0. A duplicate copy grants 30 Neural Archives
                // instead of raising this, and each 30 archives raise it by one level (max V6).
                Grade = 0,
                AuthLevel = 0,
                WeaponId = 0,
                IsGetPublicTalentSkillItem = false,
                IsAllTalentUnlock = false,
                Preset = 0,
                PresetId = 0,
                TalentResetNum = 0,
                PrivateTalentSkillItems = [0, 0, 0],
                PublicTalentSkillItems = [0, 0, 0],
                PublicTalentSkillItemsUid = [0, 0, 0],
                TalentTree = [],
                GunTalentConsume = [],
                // NTR override: retail starts a doll at affinity 1 / 0 exp. This server caps every doll at level 9
                // (stored at its floor, 41 500) — see `Services/AffinityDefaults`, which also grants the doll's
                // Affinity Key. Do not "restore retail parity" here without reading that class.
                LoveLevel = AffinityDefaults.Level,
                LoveExp = AffinityDefaults.FloorExp,
                TimeCreated = DateTime.UtcNow,
            };

            // NTR override part two: the Covenant is formed up front as well, so the 5 % endowment and the hand ring
            // are present from the moment the doll exists (see `AffinityDefaults.ApplyCovenant`).
            AffinityDefaults.ApplyCovenant(gun);

            // ...and part three: the Remoulding Pattern is capped, because the client gates the whole slot on
            // `grass_group` existing (`RemouldingDefaults`).
            RemouldingDefaults.Apply(gun, tables);

            return gun;
        }

        public static uint GetDefaultWeaponId(GunData data)
        {
            if (data.ILMACLKBCFF.Count > 0 && data.ILMACLKBCFF[0] != 0)
                return data.ILMACLKBCFF[0];
            if (data.WeaponPrivate.Count > 0 && data.WeaponPrivate[0] != 0)
                return data.WeaponPrivate[0];
            return 0;
        }

        public static WeaponEntity CreateDefaultWeapon(uint weaponId, uint gunId)
        {
            return new WeaponEntity
            {
                WeaponId = weaponId,
                Level = 1,
                CurExp = 0,
                BreakTimes = 1,
                GunId = gunId,
                Flags = 0,
                EquippedSkinId = 0,
                EquippedModIds = [],
                TimeCreated = DateTime.UtcNow,
            };
        }
    }

    public interface IGunService : IGameService
    {
        GunEntity[] GetPlayerGuns(uint accountUid);
        void AddGun(uint accountUid, GunEntity gun);
        bool RemoveGun(uint accountUid, GunEntity gun);
        void AddAllGuns(uint accountUid);
    }
}
