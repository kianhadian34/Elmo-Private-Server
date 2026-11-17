using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;

namespace ElmoSimulator.GameServer.Handlers
{
    public sealed class ItemHandler(IInventoryService inventoryService) : ItemHandlerBase
    {
        private const int ItemsPerResponse = 7000;

        public override void HandleItems(CS_Items request, Connection connection)
        {
            if (connection.Account == null) return;

            ItemEntity[] items = inventoryService.GetPlayerInventory<ItemEntity>(connection.Account.Uid);

            if (items.Length == 0)
            {
                connection.SendAutoEncrypted(new SC_Items());
                return;
            }

            int offset = 0;
            while (offset < items.Length)
            {
                SC_Items response = new SC_Items();
                int end = Math.Min(offset + ItemsPerResponse, items.Length);

                for (int i = offset; i < end; i++)
                    response.Items[items[i].ItemId] = items[i].Count;

                connection.SendAutoEncrypted(response);
                offset += ItemsPerResponse;
            }
        }
    }
}
