using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Services;
using ElmoSimulator.GameServer.Services;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// **Auto Mode** for the Target Study ladder — `CS_Raid` (10337) / `SC_Raid` (10338).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client's "Auto Mode Preparation" dialog (set effect + number of auto battles, 1–8) sends `CS_Raid
    /// { stc_stage_id, raid_times }` on Confirm. It is not a battle: no combat is played and none is simulated — the
    /// server answers with **one `StageTotalDrop` covering every clear**, which is why the reply carries `raid_times`
    /// back. The handler is unimplemented in the generated base (`throw new NotImplementedException`), so before this
    /// the Confirm button left the client on a loading spinner forever.
    /// </para>
    /// <para>
    /// Drops are built by <see cref="TargetStudyDropBuilder"/> with `raid_times` clears, so a raid yields
    /// `raid_times x 16` attachment rolls in a single package — the same shape a single clear uses.
    /// </para>
    /// </remarks>
    public sealed class RaidHandler(IStageRecordService stageRecords, IWeaponModService weaponModService) : RaidHandlerBase
    {
        /// <summary>Objectives credited for a win; bits are OR-ed, never incremented.</summary>
        private const uint ObjectivesAwardedOnWin = 7;

        /// <summary>Retail's dialog offers 1–8 auto battles; anything outside that is clamped, not trusted.</summary>
        private const uint MaxRaidTimes = 8;

        public override void HandleRaid(CS_Raid request, Connection connection)
        {
            if (connection.Account is null) return;

            uint uid = connection.Account.Uid;
            uint stageId = request.StcStageId;
            uint times = Math.Clamp(request.RaidTimes, 1u, MaxRaidTimes);

            Log.Information("Raid: uid {Uid} stage {Stage} x{Times} (requested {Requested})",
                uid, stageId, times, request.RaidTimes);

            // Drops first, so the SC_NewGunWeaponMod grants precede the reply that references them by id.
            StageTotalDrop drops;
            try
            {
                drops = TargetStudyDropBuilder.Build(connection, weaponModService, stageId, (int)times);
            }
            catch (Exception ex)
            {
                // A throw here must never suppress the reply: an unanswered CS_Raid is the spinner this phase fixes.
                Log.Error(ex, "Raid: drop package for stage {Stage} failed; replying with an empty package", stageId);
                drops = new StageTotalDrop { Drop = new StageDrop() };
            }

            // A raid does clear the stage — record it once, the same way a won battle does.
            try
            {
                uint oldCcs = stageRecords.GetForStage(uid, stageId)?.CompleteChallenges ?? 0;
                uint newCcs = oldCcs | ObjectivesAwardedOnWin;

                if (newCcs != oldCcs)
                {
                    stageRecords.RecordClear(uid, stageId, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                        newCcs, false, 0, false, 0, false);
                    Log.Information("Raid: uid {Uid} stage {Stage} recorded as cleared (objectives {Old} -> {New})",
                        uid, stageId, oldCcs, newCcs);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Raid: recording the clear for stage {Stage} failed; replying anyway", stageId);
            }

            connection.Send(new SC_Raid
            {
                StcStageId = stageId,
                RaidTimes = times,
                Drops = drops,
            });
        }
    }
}
