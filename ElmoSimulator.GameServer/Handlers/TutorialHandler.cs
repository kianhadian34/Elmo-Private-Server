using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class TutorialHandler : TutorialHandlerBase
    {
        /// <summary>Tutorial groups reported as finished — the capture's list plus the Remoulding Pattern (9201).</summary>
        private static readonly HashSet<uint> FinishedGroups = BuildFinishedGroups();

        private static HashSet<uint> BuildFinishedGroups()
        {
            HashSet<uint> groups = [102, 201, 202, 203, 301, 302, 303, 599, 901, 902, 903, 1301, 1601, 1602, 2001, 2002, 5101];

            for (uint id = 501; id <= 506; id++) groups.Add(id);
            for (uint id = 1501; id <= 1504; id++) groups.Add(id);
            for (uint id = 1511; id <= 1520; id++) groups.Add(id);
            for (uint id = 1701; id <= 1703; id++) groups.Add(id);
            for (uint id = 1711; id <= 1720; id++) groups.Add(id);
            for (uint id = 1801; id <= 1803; id++) groups.Add(id);
            for (uint id = 1901; id <= 1903; id++) groups.Add(id);
            for (uint id = 1911; id <= 1920; id++) groups.Add(id);
            for (uint id = 5001; id <= 5004; id++) groups.Add(id);

            // P376: the Remoulding Pattern's system tutorial — the one that re-opened on every visit.
            groups.Add(9201);

            return groups;
        }

        /// <summary>
        /// Acknowledges the client's "this system's tutorial is finished" message.
        /// </summary>
        /// <remarks>
        /// This override used to be an EMPTY METHOD, so opening a system for the first time — the Remoulding Pattern is
        /// the case that surfaced it — ended in a spinner: the client sends `CS_TutorialFinish` (11402) and waits for
        /// `SC_TutorialFinish` (11403) before it lets the screen finish loading. Nothing else in that screen was
        /// missing: the panel had already asked for and received its plugin list.
        /// <para>
        /// The reply is singular while the request carries `repeated group_ids`, so one answer is sent per id; a request
        /// with no ids still gets one reply so the client is never left waiting. The group is also recorded in
        /// `Finished`, which is what `CS_TutorialInfo` replays on the next login — otherwise the tutorial is offered
        /// again every session.
        /// </para>
        /// </remarks>
        public override void HandleTutorialFinish(CS_TutorialFinish request, Connection connection)
        {
            foreach (uint groupId in request.GroupIds)
                FinishedGroups.Add(groupId);

            Serilog.Log.Information("TutorialFinish: type {Type} group(s) [{Groups}] (now {Total} known finished)",
                request.TutorialType, string.Join(",", request.GroupIds), FinishedGroups.Count);

            if (request.GroupIds.Count == 0)
            {
                connection.Send(new SC_TutorialFinish { GroupId = 0, TutorialType = request.TutorialType });
                return;
            }

            foreach (uint groupId in request.GroupIds)
            {
                connection.Send(new SC_TutorialFinish { GroupId = groupId, TutorialType = request.TutorialType });
            }
        }

        public override void HandleTutorialInfo(CS_TutorialInfo request, Connection connection)
        {
            connection.Send(2, new SC_TutorialInfo
            {
                TutorialInfo = new Tutorial
                {
                    Sends =
                    {
                        { 150301u, true },
                        { 150402u, true },
                        { 170104u, true },
                        { 190104u, true },
                        { 500202u, true },
                    },
                    Finished =
                    {
                        { 102u, true },
                        { 201u, true },
                        { 202u, true },
                        { 203u, true },
                        { 301u, true },
                        { 302u, true },
                        { 303u, true },
                        { 501u, true },
                        { 502u, true },
                        { 503u, true },
                        { 504u, true },
                        { 505u, true },
                        { 506u, true },
                        { 599u, true },
                        { 901u, true },
                        { 902u, true },
                        { 903u, true },
                        { 1301u, true },
                        { 1501u, true },
                        { 1502u, true },
                        { 1503u, true },
                        { 1504u, true },
                        { 1511u, true },
                        { 1512u, true },
                        { 1513u, true },
                        { 1514u, true },
                        { 1515u, true },
                        { 1516u, true },
                        { 1517u, true },
                        { 1518u, true },
                        { 1519u, true },
                        { 1520u, true },
                        { 1601u, true },
                        { 1602u, true },
                        { 1701u, true },
                        { 1702u, true },
                        { 1703u, true },
                        { 1711u, true },
                        { 1712u, true },
                        { 1713u, true },
                        { 1714u, true },
                        { 1715u, true },
                        { 1716u, true },
                        { 1717u, true },
                        { 1718u, true },
                        { 1719u, true },
                        { 1720u, true },
                        { 1801u, true },
                        { 1802u, true },
                        { 1803u, true },
                        { 1901u, true },
                        { 1902u, true },
                        { 1903u, true },
                        { 1911u, true },
                        { 1912u, true },
                        { 1913u, true },
                        { 1914u, true },
                        { 1915u, true },
                        { 1916u, true },
                        { 1917u, true },
                        { 1918u, true },
                        { 1919u, true },
                        { 1920u, true },
                        { 2001u, true },
                        { 2002u, true },
                        { 5001u, true },
                        { 5002u, true },
                        { 5003u, true },
                        { 5004u, true },
                        { 5101u, true },
                        // P376: the Remoulding Pattern's system tutorial. It was answered but never listed, so the
                        // client re-offered it on every visit to that page.
                        { 9201u, true },
                    },
                },
            });
        }
    }
}
