using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.GameServer.Services;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class ControlRoomHandler : ControlRoomHandlerBase
    {
        /// <summary>
        /// Answers the room record — the only thing this handler does, after two failed experiments.
        /// </summary>
        /// <remarks>
        /// <para>
        /// **P497** re-sent the roster from here, on the theory that the deployment preview snapshots each doll while
        /// building the roster and would pick the level up if the roster arrived second. **P499** went further and held
        /// the roster back 2500 ms so the client's own `CS_ControlRoomInfo` reply landed first (it does — the log shows
        /// `Received 22000` before `Sending 11101`). Neither moved the preview: 2068 / 4045 / 1114 on Qiongjiu and
        /// 1158 / 2552 / 912 on Faye, unchanged.
        /// </para>
        /// <para>
        /// So the preview is not a level-0 snapshot and not an ordering artifact. It computes the doll from roster data
        /// and adds no Dispatch Room term at all; the room dialog (which reads this record on open) and the battle
        /// record both include it. See P496/P497/P499 for every channel ruled out.
        /// </para>
        /// </remarks>
        public override void HandleControlRoomInfo(CS_ControlRoomInfo request, Connection connection) =>
            connection.Send(BuildInfo());

        /// <summary>
        /// The room's state record — answered on request and pushed at login (P495).
        /// </summary>
        /// <remarks>
        /// <para>
        /// **The level is the only part this server owns.** Retail's record also carries staffed places
        /// (`f4` map, `f2 = 47`, `f6 = 15`, `f7 = {1001,1002,1003}`, `f9 = 2590`); filling those was tried as a probe in
        /// P496 — a room staffed exactly like retail's — and the deployment preview still omitted the Dispatch term, so
        /// the block was reverted rather than left as invented state. The assignment side stays unimplemented.
        /// </para>
        /// <para>
        /// The deployment preview's card computes the doll from **roster** data (it picks up a newly equipped
        /// attachment immediately) and omits the Dispatch Room term in this client build; the room dialog and the
        /// battle record both include it. See P496 for the four inputs that were ruled out.
        /// </para>
        /// </remarks>
        internal static SC_ControlRoomInfo BuildInfo() => new()
        {
            LIGIJKFNABP = new FOFHJPHAJBB
            {
                // P495: retail's maxed account reads 36. This was hardcoded to 1, which is why the room offered only
                // the Lv.1 ladder and only Vanguards had any dispatch stats.
                Level = DispatchDefaults.Level,
                DFABABLCGHH = new KOEDCHCBJNJ
                {
                    JEELHBDIIHI = 0,
                    RefreshTime = 1762675047,
                },
                OIMEBMHAFPE = { },
                BCFPLLOKLOJ = { },
                OCKDMJGKKAP = { },
                GANJJEKKNMJ = 0,
                MFNMINHPEJF = { },
                NOMKAFOLOIO = 0,
                BBBLPEMJMJN = 0,
            },
            AHGJPJEKGJH = { },
        };

        public override void HandleControlRoomScheme(CS_ControlRoomScheme request, Connection connection)
        {
            connection.Send(new SC_ControlRoomScheme
            {
                FIBHCMPGDIK = new OneUnit
                {
                    OBMLMKKHBIA =
                    {
                        1647247360, 1645478144, 1638859520, 1640563712, 1645678848, 1645744386, 1649742336, 1646723584, 1646724352, 1645413888, 1645545216, 1645611008, 1645807872, 1645873664, 1646136064, 1646201856, 1647447296, 1647513088, 1647578880, 1647710208, 1647841282, 1647907330, 1648300800, 1648366592
                    },
                    OAADPGBJAFC = { 1704003614 },
                    FJFCNNNPACN = 1335002,
                    ELANFNLJCFM = 1335101,
                    GMHAPPNLCPG =
                    {
                        61, 501, 980, 594, 699, 1210, 152, 0, 0
                    },
                    AHGJPJEKGJH = { },
                    CDJLGOLKEBG = { },
                },
                HAOEIOLJDNP = 0,
                KKABLJJJBHM = { },
            });
        }

    }
}
