using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.Database.Repositories
{
    public sealed class WeaponRepository(ElmoSimulatorDbContext db) : Repository<WeaponEntity>(db), IWeaponRepository
    {
        public WeaponEntity[] GetWeaponsByUid(uint uid)
        {
            return Db.Weapons.Where(w => w.Account.Uid == uid).ToArray();
        }

        public WeaponEntity? GetById(uint id) => Db.Weapons.SingleOrDefault(w => w.Id == id);
    }

    public interface IWeaponRepository : IRepository<WeaponEntity>
    {
        WeaponEntity? GetById(uint id);
        WeaponEntity[] GetWeaponsByUid(uint uid);
    }
}
