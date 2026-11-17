using ElmoSimulator.Database.Entities;
using ElmoSimulator.GameServer.Services;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// Adds to an item stack. <c>IItemService.AddItem</c> only inserts, so a second grant of the same item would
    /// otherwise create a duplicate row the client cannot render: the existing stack is removed and re-added with
    /// the combined count.
    /// </summary>
    /// <remarks>
    /// Shared because two reward paths now pay items — the Target Study clear (<c>SimCombatHandler</c>) and the
    /// first-clear reward on any stage (<c>StageResultHandler</c>). Both need the stack-aware behaviour; a copy in
    /// each handler is how the two drift apart.
    /// <para>
    /// The sum is accumulated in <c>long</c> and clamped to the column's range: <c>Items.Count</c> is a 32-bit
    /// <c>int</c>, and the starter account carries items <c>8307</c> (Focusing Crystal Cluster) and <c>131004</c>
    /// (Targeting Calibration Chip) at exactly <c>2,147,483,647</c>. A plain <c>int</c> add would wrap those
    /// negative the first time anything paid into them (P342).
    /// </para>
    /// </remarks>
    internal static class ItemGrant
    {
        public static void Add(IInventoryService inventoryService, IItemService itemService, uint uid, uint itemId, int count)
        {
            ItemEntity? existing = inventoryService.GetPlayerInventory<ItemEntity>(uid)
                .FirstOrDefault(item => item.ItemId == itemId);

            long sum = (long)count + (existing?.Count ?? 0);
            int total = sum >= int.MaxValue ? int.MaxValue : (int)Math.Max(0, sum);

            if (existing is not null)
                itemService.RemoveItem(uid, existing);

            itemService.AddItem(uid, new ItemEntity { ItemId = itemId, Count = total, Type = existing?.Type ?? 0 });
        }
    }
}
