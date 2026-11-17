using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Common.Table;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class DormHandler(IInventoryService inventoryService, ITableService tableService) : DormHandlerBase
    {
        /// <summary>
        /// Room scene id per costume. Only the five costumes the retail capture happened to cover are known;
        /// everything else falls back to <see cref="DefaultRoomSkin"/>, which is what four of the five use.
        /// </summary>
        private static readonly Dictionary<uint, uint> RoomSkinsByCostume = new()
        {
            [1103901] = 273,
            [1104201] = 273,
            [1104801] = 273,
            [1105203] = 545,
            [1105401] = 273,
        };

        private const uint DefaultRoomSkin = 273;

        /// <summary>
        /// The casual outfit (`ClothesData.Type == 2`) a doll owns, per doll, or 0 when she has none.
        /// </summary>
        /// <remarks>
        /// **`Type` is the dorm's own gate** (P371). The client refuses a combat suit in the dormitory — its own
        /// string says so ("Combat Suits cannot be worn in the Dormitory") — and a suit's model-specific idle
        /// timeline fails to resolve: the client logs `Timeline Model: , Clip: c__Bedroom_0N_Idle` and
        /// `LoadAsset Failed: …/Player///Animations/c__Bedroom_0N_Idle.anim`, and the doll stands in its bind pose.
        /// `ClothesData.Type` is `2` on every costume that rendered correctly in the 2026-11-01 session (and on all
        /// three costumes in retail's captured `SC_DormInfo`), `1` on every one that T-posed.
        /// </remarks>
        private static Dictionary<uint, uint> CasualCostumeByDoll(ITableService tableService)
        {
            Dictionary<uint, uint> casual = [];

            foreach (ClothesData row in tableService.GetTable<ClothesData>())
            {
                if (row.Type != 2) continue;

                uint doll = DollOfCostume(row.Id);
                if (doll == 0) continue;

                // Lowest id wins, so the choice is deterministic across restarts.
                if (!casual.TryGetValue(doll, out uint current) || row.Id < current)
                    casual[doll] = row.Id;
            }

            return casual;
        }

        /// <summary>`1102601` (11 + three-digit doll suffix + two-digit variant) → `1026`.</summary>
        private static uint DollOfCostume(uint costumeId) =>
            costumeId is >= 1_100_000 and < 1_200_000 ? 1000 + (costumeId / 100) % 1000 : 0;

        /// <summary>
        /// The costume to send for a doll in `SC_DormInfo`: her equipped outfit when it is a casual one, otherwise
        /// her casual outfit, otherwise the equipped one (never a hardcoded id).
        /// </summary>
        private static uint DormCostume(ITableService tableService, uint gunId, uint equipped,
            Dictionary<uint, uint> casualByDoll)
        {
            if (equipped != 0)
            {
                ClothesData? worn = tableService.GetTable<ClothesData>().FirstOrDefault(row => row.Id == equipped);
                if (worn is not null && worn.Type == 2) return equipped;
            }

            return casualByDoll.TryGetValue(gunId, out uint casual) ? casual : equipped;
        }

        /// <summary>
        /// Answers with the real dorm state: which costume each owned doll wears in the dorm, which doll is
        /// displayed, and the room scene per costume.
        /// </summary>
        /// <remarks>
        /// This handler previously answered <c>info {}</c> — an empty payload — on the strength of a retail
        /// capture (retail6) whose <c>SC_DormInfo</c> really was <c>0a 00</c>. That account had no dorm dolls, so
        /// the emptiness was account state, not protocol shape. A capture of a populated account (steam6,
        /// 2026-10-28, 215 bytes) shows the message is a per-doll map:
        ///
        ///   info.PIOFFPPPEPK : dollId -> { OFOAKMGLEPL = dollId, PPMIBJEJABD = costume id }
        ///                      e.g. 1048 -> { 1048, 1104802 }, 1009 -> { 1009, 1100901 }
        ///   info.KBCJNGDOGKJ : the displayed doll, e.g. 1039
        ///   GDJOKNOBNBM      : costume id -> room scene id, e.g. 1104402 -> 273, 1106901 -> 546
        ///
        /// Answering empty leaves the client with no dorm record for a doll at all, which is why the dorm
        /// screen contradicted the doll list.
        ///
        /// The costume sent here is the doll's **casual** outfit, not her battle suit (P371): the client cannot
        /// render a combat suit in the dormitory and leaves the doll in its bind pose.
        /// </remarks>
        public override void HandleDormInfo(CS_DormInfo request, Connection connection)
        {
            List<GunEntity> guns = inventoryService
                .GetPlayerInventory<GunEntity>(connection.Account.Uid)
                .OrderBy(gun => gun.GunId)
                .ToList();

            NOMHELOJFLJ info = new();

            if (guns.Count > 0)
            {
                info.KBCJNGDOGKJ = guns[0].GunId;
            }

            SC_DormInfo dormInfo = new() { Info = info };
            Dictionary<uint, uint> casualByDoll = CasualCostumeByDoll(tableService);

            foreach (GunEntity gun in guns)
            {
                // The dorm wears the doll's casual outfit, not her battle suit (P371) — a suit has no dorm
                // timeline and the client leaves the doll in its bind pose.
                uint worn = gun.CostumeId != 0 ? gun.CostumeId : gun.GunId;
                uint costume = DormCostume(tableService, gun.GunId, worn, casualByDoll);

                info.PIOFFPPPEPK[gun.GunId] = new IIAPLDFGPNF
                {
                    OFOAKMGLEPL = gun.GunId,
                    PPMIBJEJABD = costume,
                };

                if (!dormInfo.GDJOKNOBNBM.ContainsKey(costume))
                {
                    dormInfo.GDJOKNOBNBM[costume] = RoomSkinsByCostume.TryGetValue(costume, out uint skin)
                        ? skin
                        : DefaultRoomSkin;
                }
            }

            connection.Send(dormInfo);
        }

        public override void HandleGetDormFormationInfo(CS_GetDormFormationInfo request, Connection connection)
        {
            // Retail answers this with a zero-length payload (retail6 capture). The unlock state is client-side;
            // sending a populated map made our client unlock a different set of poses than retail does.
            connection.Send(new SC_GetDormFormationInfo());
        }

        public override void HandleEnterDorm(CS_EnterDorm request, Connection connection)
        {
            connection.Send(new SC_EnterDorm
            {
                GunId = request.GunId,
            });
        }

        public override void HandleDormSkinChange(CS_DormSkinChange request, Connection connection)
        {
            connection.Send(new SC_DormSkinChange()
            {
                GunId = request.GunId,
                CostumeId = request.CostumeId
            });
        }

    }
}
