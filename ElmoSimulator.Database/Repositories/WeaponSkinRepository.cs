using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.Database.Repositories
{
    public sealed class WeaponSkinRepository(ElmoSimulatorDbContext db) : Repository<WeaponSkinEntity>(db), IWeaponSkinRepository
    {
        public WeaponSkinEntity[] GetWeaponSkinsByUid(uint uid)
        {
            return Db.WeaponSkins.Where(s => s.Account.Uid == uid).ToArray();
        }

        public WeaponSkinEntity? GetById(uint id) => Db.WeaponSkins.SingleOrDefault(s => s.Id == id);
    }

    public interface IWeaponSkinRepository : IRepository<WeaponSkinEntity>
    {
        WeaponSkinEntity? GetById(uint id);
        WeaponSkinEntity[] GetWeaponSkinsByUid(uint uid);
    }
}
