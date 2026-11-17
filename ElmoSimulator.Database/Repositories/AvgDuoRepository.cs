using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.Database.Repositories
{
    public sealed class AvgDuoRepository(ElmoSimulatorDbContext db) : Repository<AvgDuoEntity>(db), IAvgDuoRepository
    {
        public AvgDuoEntity? GetByUid(uint uid)
        {
            return Db.AvgDuos.SingleOrDefault(a => a.Account.Uid == uid);
        }
    }

    public interface IAvgDuoRepository : IRepository<AvgDuoEntity>
    {
        AvgDuoEntity? GetByUid(uint uid);
    }
}
