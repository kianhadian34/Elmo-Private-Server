using NTRSimulator.Common.Networking;
using NTRSimulator.Common.Proto;
using NTRSimulator.Common.Table;
using NTRSimulator.Database.Entities;
using NTRSimulator.GameServer.Services;

namespace NTRSimulator.GameServer.Handlers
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

            foreach (GunEntity gun in guns)
            {
                uint costume = gun.CostumeId != 0 ? gun.CostumeId : gun.GunId;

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
