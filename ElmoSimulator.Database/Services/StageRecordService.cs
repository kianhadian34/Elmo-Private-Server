using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.Database.Services
{
    /// <summary>
    /// Read/write access to per-account stage progress, which `SC_StageRecord` should answer from.
    /// </summary>
    /// <remarks>
    /// Added in P294 so the handler switch-over has a seam that can be tested without a client: the write path
    /// (upsert on clear) and the read path (by type) both go through here. The handler still serves its canned
    /// per-type maps until both paths are wired; nothing calls this yet, so behaviour is unchanged.
    /// </remarks>
    public interface IStageRecordService
    {
        /// <summary>Rows for one account, ordered by stage id.</summary>
        StageRecordEntity[] GetForAccount(long accountUid);

        /// <summary>The row for one stage, or null when the account has not cleared it.</summary>
        StageRecordEntity? GetForStage(long accountUid, uint stageId);

        /// <summary>
        /// Record a clear. Creates the row on first clear, and updates only the fields supplied afterwards —
        /// re-entering a cleared stage must not reset its first-pass time.
        /// </summary>
        StageRecordEntity RecordClear(long accountUid, uint stageId, long firstPassTime,
                                      uint completeChallenges, bool nOAHEPNBHPG, long hKEGGELDDEP,
                                      bool mCDNPPCAFOK, uint bEGDAIAHIBG, bool cKEMELBKBNE);
    }

    public sealed class StageRecordService(ElmoSimulatorDbContext db) : IStageRecordService
    {
        public StageRecordEntity[] GetForAccount(long accountUid) =>
            db.StageRecords
              .Where(r => r.AccountUid == accountUid)
              .OrderBy(r => r.StageId)
              .ToArray();

        public StageRecordEntity? GetForStage(long accountUid, uint stageId) =>
            db.StageRecords.FirstOrDefault(r => r.AccountUid == accountUid && r.StageId == stageId);

        public StageRecordEntity RecordClear(long accountUid, uint stageId, long firstPassTime,
                                             uint completeChallenges, bool nOAHEPNBHPG, long hKEGGELDDEP,
                                             bool mCDNPPCAFOK, uint bEGDAIAHIBG, bool cKEMELBKBNE)
        {
            StageRecordEntity? row = GetForStage(accountUid, stageId);
            if (row is null)
            {
                row = new StageRecordEntity
                {
                    AccountUid = accountUid,
                    StageId = stageId,
                    FirstPassTime = firstPassTime,
                };
                db.StageRecords.Add(row);
            }

            // Challenges and flags are per-account state that can improve on a re-clear; first_pass_time is
            // history and is only written when the row is created.
            row.CompleteChallenges = Math.Max(row.CompleteChallenges, completeChallenges);
            row.NOAHEPNBHPG = row.NOAHEPNBHPG || nOAHEPNBHPG;
            row.MCDNPPCAFOK = row.MCDNPPCAFOK || mCDNPPCAFOK;
            row.CKEMELBKBNE = row.CKEMELBKBNE || cKEMELBKBNE;
            row.HKEGGELDDEP = hKEGGELDDEP != 0 ? hKEGGELDDEP : row.HKEGGELDDEP;
            row.BEGDAIAHIBG = bEGDAIAHIBG != 0 ? bEGDAIAHIBG : row.BEGDAIAHIBG;

            db.SaveChanges();
            return row;
        }
    }
}
