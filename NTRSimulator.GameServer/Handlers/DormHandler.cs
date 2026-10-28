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
        /// Retail sends this empty.
        /// </summary>
        /// <remarks>
        /// Captured from the live server (retail6, 2026-10-28): <c>SC_DormInfo</c> is exactly <c>0a 00</c> —
        /// <c>info {}</c> with no room map, no default doll — and <c>SC_GetDormFormationInfo</c> is a zero-length
        /// payload. The dorm room list and the pose unlock state are therefore computed entirely client-side from
        /// the doll records in <c>SC_Guns</c>.
        ///
        /// This handler used to answer with a hardcoded copy of the ten dolls the original capture's account
        /// owned, then with a roster-derived map of guessed room skins. Both were inventing state retail never
        /// sends, and the guessed <c>GDJOKNOBNBM</c> scene ids were the last thing making our client disagree with
        /// retail about pose unlocks. Answer exactly like retail does.
        /// </remarks>
        public override void HandleDormInfo(CS_DormInfo request, Connection connection)
        {
            connection.Send(new SC_DormInfo { Info = new NOMHELOJFLJ() });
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
