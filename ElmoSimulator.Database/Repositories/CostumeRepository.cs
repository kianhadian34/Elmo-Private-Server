using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.Database.Repositories
{
    public sealed class CostumeRepository(ElmoSimulatorDbContext db) : Repository<CostumeEntity>(db), ICostumeRepository
    {
        public bool ContainsCostume(uint uid, uint costumeId)
        {
            return Db.Costumes.Any(c => c.Account.Uid == uid && c.CostumeId == costumeId);
        }

        public CostumeEntity[] GetCostumesByUid(uint uid)
        {
            return Db.Costumes.Where(c => c.Account.Uid == uid).ToArray();
        }
    }

    public interface ICostumeRepository : IRepository<CostumeEntity>
    {
        CostumeEntity[] GetCostumesByUid(uint uid);
        bool ContainsCostume(uint uid, uint costumeId);
    }
}
