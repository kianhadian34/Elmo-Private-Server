using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;

namespace ElmoSimulator.GameServer.Services
{
    /// <summary>
    /// Reads and writes Universal Key evolution against the <b>account</b>, where an inventory item belongs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key is one owned instance with one evolution. It is installed in a doll's ring, uninstalled, and moved between
    /// dolls — the doll is a location, not an owner. Storing the word on <see cref="GunEntity.KeyStates"/> meant every
    /// move had to move the word too, and every failure to do so read back as "never evolved".
    /// </para>
    /// <para>
    /// <see cref="ImportFromGuns"/> carries an existing save across once, taking the richest word recorded for each key
    /// on any doll, so nothing a player already paid for is lost.
    /// </para>
    /// </remarks>
    internal static class PublicTalentKeyStore
    {
        /// <summary>The key id a wire instance id refers to.</summary>
        public static uint KeyIdOf(ulong instanceId) => (uint)(instanceId & 0xFFFFFUL);

        /// <summary>Every key evolution the account owns, keyed by key id.</summary>
        public static Dictionary<uint, ulong> Load(ElmoSimulatorDbContext db, uint accountUid) =>
            db.PublicTalentKeys
                .Where(row => EF.Property<uint>(row, "AccountUid") == accountUid)
                .ToDictionary(row => row.KeyId, row => row.State);

        /// <summary>One key's evolution, 0 when it has never been evolved.</summary>
        public static ulong Get(ElmoSimulatorDbContext db, uint accountUid, uint keyId)
        {
            if (keyId == 0) return 0;

            PublicTalentKeyEntity? row = db.PublicTalentKeys
                .FirstOrDefault(candidate => candidate.KeyId == keyId &&
                                             EF.Property<uint>(candidate, "AccountUid") == accountUid);

            return row?.State ?? 0;
        }

        /// <summary>Stores one key's evolution, creating the row the first time.</summary>
        public static void Set(ElmoSimulatorDbContext db, uint accountUid, uint keyId, ulong state)
        {
            if (keyId == 0) return;

            PublicTalentKeyEntity? row = db.PublicTalentKeys
                .FirstOrDefault(candidate => candidate.KeyId == keyId &&
                                             EF.Property<uint>(candidate, "AccountUid") == accountUid);

            if (row is null)
            {
                row = new PublicTalentKeyEntity { KeyId = keyId, State = state };
                db.Entry(row).Property("AccountUid").CurrentValue = accountUid;
                db.PublicTalentKeys.Add(row);
            }
            else
            {
                row.State = state;
            }

            db.SaveChanges();
        }

        /// <summary>
        /// Copies evolution left on the dolls into the account table, once.
        /// </summary>
        /// <remarks>
        /// Every doll-scoped id ends in the key id, so the low 20 bits are enough to attribute the word. Where several
        /// dolls hold one — the divergence the old storage allowed — the richest wins.
        /// </remarks>
        public static bool ImportFromGuns(ElmoSimulatorDbContext db, uint accountUid, IEnumerable<GunEntity> guns)
        {
            // Track the rows we hold in memory, not just what the database currently returns. A query does not see
            // entities that were Add()ed but not yet saved, so asking the database per key produced a SECOND row for
            // the same key and the unique index rejected the save — taking the whole key list down with it.
            Dictionary<uint, PublicTalentKeyEntity> rows = db.PublicTalentKeys
                .Where(row => EF.Property<uint>(row, "AccountUid") == accountUid)
                .ToDictionary(row => row.KeyId);

            bool changed = false;

            foreach (GunEntity gun in guns)
            {
                foreach (KeyValuePair<ulong, ulong> entry in gun.KeyStates)
                {
                    if (entry.Value == 0) continue;

                    uint keyId = KeyIdOf(entry.Key);
                    if (keyId == 0) continue;

                    if (rows.TryGetValue(keyId, out PublicTalentKeyEntity? row))
                    {
                        if (row.State >= entry.Value) continue;

                        row.State = entry.Value;
                    }
                    else
                    {
                        row = new PublicTalentKeyEntity { KeyId = keyId, State = entry.Value };
                        db.Entry(row).Property("AccountUid").CurrentValue = accountUid;
                        db.PublicTalentKeys.Add(row);

                        rows[keyId] = row;
                    }

                    changed = true;
                }
            }

            if (changed) db.SaveChanges();

            return changed;
        }
    }
}
