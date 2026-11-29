using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Utils;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class PlanHandler : PlanHandlerBase
    {
        public override void HandlePlan(CS_Plan req, Connection connection)
        {
            switch (req.Type)
            {
                case 1:
                    connection.Send(new SC_Plan
                    {
                        Type = 1,
                        Id = 10004,
                        Plans =
                        {
                            new Plan
                            {
                                Id = 10004,
                                Type = 1,
                                OpenTime = 1727038800,
                                CloseTime = 4070897999,
                                Args = { 4 },
                            },
                        },
                    });
                    break;
                case 2:
                    connection.Send(new SC_Plan
                    {
                        Type = 2,
                        Id = 20138,
                        Plans =
                        {
                            new Plan
                            {
                                Id = 20138,
                                Type = 2,
                                OpenTime = 1779051600,
                                CloseTime = 1779652800,
                                Args = { 30034 },
                            },
                        },
                    });
                    break;
                case 3:
                    connection.Send(new SC_Plan
                    {
                        Type = 3,
                        Id = 30034,
                        Plans =
                        {
                            new Plan
                            {
                                Id = 30034,
                                Type = 3,
                                OpenTime = 1779148800,
                                CloseTime = 1780865999,
                                Args = { 30034 },
                            },
                        },
                    });
                    break;
                case 22:
                    // Gunsmoke Frontline's season window. The client asks for plan type 22 once per login and
                    // draws the event banner's "opens in <date>" from it; the default branch answered it empty,
                    // which is why the banner read "opens in" with nothing after it (P507). Season ids in this
                    // event are 10000 + the season number (retail's mission reply carries 10033 for season 33),
                    // and the window is anchored on the server clock so it follows ELMO_SERVER_TIME.
                    // Retail's own type-22 plan, from the growth-data capture: id 220002, no args, window
                    // 2026-10-29 09:00 UTC -> 2026-11-18 18:59 UTC — a three-week Gunsmoke season, which is the
                    // Season 33 window (Nov 1-8). The id is NOT derived from the season number; the mission
                    // record's season id is 10033 while the plan that opens it is 220002.
                    //
                    // We keep our own window rather than retail's, anchored on the server clock, so the event is
                    // live at whatever ELMO_SERVER_TIME is pinned to.
                    long seasonNow = StaticConfig.ServerTimeUnix;
                    connection.Send(new SC_Plan
                    {
                        Type = 22,
                        Id = 220002,
                        Plans =
                        {
                            new Plan
                            {
                                Id = 220002,
                                Type = 22,
                                OpenTime = seasonNow - 86400,
                                CloseTime = seasonNow + 6 * 86400,
                            },
                        },
                    });
                    Log.Information("MsgCsPlan type 22: served Gunsmoke plan 220002, open {Open} -> {Close}", seasonNow - 86400, seasonNow + 6 * 86400);
                    break;
                case 12:
                    connection.Send(new SC_Plan
                    {
                        Type = 12,
                        Id = 0,
                        Plans = { },
                    });
                    break;
                case 93:
                    connection.Send(new SC_Plan
                    {
                        Type = 93,
                        Id = 0,
                        Plans = { },
                    });
                    break;
                default:
                    // P324: silence here is what leaves the client spinning. Retail answers a plan with no content as
                    // just the type (2 B, e.g. `080c`), which is exactly what cases 12 and 93 above send, so any type
                    // we do not model gets that same empty reply instead of no reply at all.
                    Log.Information("MsgCsPlan type {Field1}: no plan data, replying empty", req.Type);
                    connection.Send(new SC_Plan
                    {
                        Type = req.Type,
                        Id = 0,
                        Plans = { },
                    });
                    break;
            }
        }
    }
}
