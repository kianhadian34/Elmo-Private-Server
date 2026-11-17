using ElmoSimulator.Common.Networking;
using ElmoSimulator.Common.Proto;
using Serilog;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// Bulk-lock owned attachments under a plan row — `CS_LockGunWeaponModLockPlan` (11152, P347).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This one message gets a handler class of its own because the client's generated base for it is
    /// <c>LockGunWeaponHandlerBase</c> (`LockGunWeaponService`), not `GunWeaponHandlerBase` — the sibling plan messages
    /// 11144/11148/11150/11154 all live on `GunWeaponHandlerBase`, so putting this method there is a compile error
    /// (`CS0115: no suitable method found to override`), not a style choice.
    /// </para>
    /// <para>
    /// The request names **mod instance ids** plus the plan row; the reply states the ids with `locked = true`. The
    /// per-attachment state itself lives in the client — there is no lock field on the wire for a `GunWeaponMod` (P346
    /// proved `locked` is the stat roll), so echoing the ids is the whole contract. No 11065 push here: that would raise a
    /// one-per-attachment banner.
    /// </para>
    /// </remarks>
    public sealed class LockGunWeaponHandler : LockGunWeaponHandlerBase
    {
        public override void HandleLockGunWeaponModLockPlan(CS_LockGunWeaponModLockPlan request, Connection connection)
        {
            if (connection.Account == null) return;

            Log.Information("LockGunWeaponModLockPlan: uid {Uid} row {Row} locks {Count} attachment(s)",
                connection.Account.Uid, request.BEFHELAINLN, request.Ids.Count);

            connection.Send(new SC_LockGunWeaponModLockPlan { Ids = { request.Ids }, Locked = true });
        }
    }
}
