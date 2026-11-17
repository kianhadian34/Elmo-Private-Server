using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class SimCombatWeekHandler : SimCombatWeekHandlerBase
    {
        /// <summary>
        /// The weekly SimCombat ladder behind the Supply screen (P323).
        /// </summary>
        /// <remarks>
        /// This used to answer with an all-zero stub (`plan_id 10004`, `storey 1`, thirteen zeroed week entries) while
        /// retail sends 1,005 B of real ladder data — plan 10016, storey 109, per-week lineups and scores. The screen
        /// rendered black against the stub, so the reply is now retail's own captured payload, replayed verbatim.
        /// <para>
        /// The seed is retail data, not invented: `Data/simcombat-week.bin` is the `SC_SimCombatWeekInfo` body taken
        /// from `tools/captures/steam3.0-target-study.pcap` (1,005 B, tool-extracted after P323 taught `gf2cap dump`
        /// to descend into map values). It is a snapshot of one cycle, so `cycle_id` and `plan_id` are retail's, not
        /// derived from our server clock — regenerating it per cycle from the `SimCombat*Data` tables is the proper
        /// fix and is recorded as such in the audit.
        /// </para>
        /// </remarks>
        public override void HandleSimCombatWeekInfo(CS_SimCombatWeekInfo request, Connection connection)
        {
            string seedPath = Path.Combine(AppContext.BaseDirectory, "Data", "simcombat-week.bin");
            if (File.Exists(seedPath))
            {
                try
                {
                    SC_SimCombatWeekInfo seeded = SC_SimCombatWeekInfo.Parser.ParseFrom(File.ReadAllBytes(seedPath));
                    connection.Send(seeded);
                    return;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "SimCombatWeekInfo: seed {Path} failed to parse; falling back to the stub", seedPath);
                }
            }
            else
            {
                Log.Warning("SimCombatWeekInfo: {Path} missing; sending the zero stub (the Supply screen will be blank)",
                    seedPath);
            }

                    SC_SimCombatWeekInfo response = new SC_SimCombatWeekInfo
                    {
                        CycleId = 4,
                        HLJOFEGMBEA = false,
                        Info = new SimCombatWeekly
                        {
                            PlanId = 10004,
                            Storey = 1,
                            LastPlanId = 0,
                            GunPrivilege = { },
                            WeeklyQuest = { },
                            StepStatus = 0,
                            StepB = new SimCombatWeekStepB
                            {
                                FinishBid = 0,
                                MaxScore = 0,
                                Score = 0,
                                Finished = false,
                            },
                            StepBtimes = 0,
                            FinishedAstory = { },
                            InheritBuff = { },
                            HistoryScore = { },
                            OJBJFHAOEFC = false,
                            DKJDPJGKMNL = false,
                            BJKKBJDMKAC = 0,
                            NJGPJNKPFCM = false,
                            HLJOFEGMBEA = false,
                        },
                    };
                    foreach (uint weekId in new uint[] { 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25 })
                    {
                        response.Info.ODKPMJFEMIL[weekId] = new DLNCFFHEHIJ
                        {
                            Storey = weekId,
                            OIFIKKAAKJB = 0,
                            Score = 0,
                            MaxScore = 0,
                            InheritBuff = { },
                            KNPHEBDLFFP = weekId,
                            CEAKINDONJD = 0,
                            OFNIFIAHBGG = { },
                        };
                    }
                    connection.Send(response);
        }

    }
}
