using ElmoSimulator.Common.Networking;
using System.Collections.Concurrent;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// The battle a connection most recently committed. <c>CS_StageResult</c> carries no stage id of its own,
    /// and it is handled by a different base class than the rest of the stage messages, so the battle is kept
    /// here where both sides can see it.
    /// </summary>
    internal static class StageSession
    {
        internal readonly record struct Battle(uint StageId, long Id);

        internal static readonly ConcurrentDictionary<Connection, Battle> Last = new();
    }
}
