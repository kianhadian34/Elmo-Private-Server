using System;
using System.Collections.Generic;

namespace ElmoSimulator.GameServer.Handlers
{
    /// <summary>
    /// Which stage ids each <c>SC_StageRecord</c> request <c>type</c> covers, and the reverse lookup (P301).
    /// </summary>
    /// <remarks>
    /// The membership is the set the old hardcoded `SC_StageRecord` payloads used (P296 kept it deliberately when
    /// the values moved to the database): 11 → chapter 1, 12 → tutorial, 13 → prologue, 14 → challenge stages,
    /// 21/36/59 → side content. Everything the constants answered with zero entries stays zero.
    /// <para>
    /// `TypeFor` exists because the stage-result path has to tell the client <em>which</em> record list changed
    /// (`SC_StageRecordUpdate.type`); deriving it from the same table the read path uses keeps the two in step.
    /// A stage outside every range returns 0 and simply gets no push.
    /// </para>
    /// </remarks>
    internal static class StageRecordUniverses
    {
        private static readonly int[] Types = [11, 12, 13, 14, 21, 36, 41, 59];

        internal static uint[] For(int type) => type switch
        {
            11 => Range(10104, 10184),
            12 => Range(10101, 10103),
            13 => [10001],
            14 => Range(30101, 34186),
            21 => [26201],
            36 => Range(31691, 33295),
            // P326: Target Study / SimCombat missions. `CS_StageRecord { type: 41 }` is how the client asks for this
            // ladder, and without it the reply was empty — the next mission stayed locked after a clear even though
            // the clear itself was stored (StageRecords 27101 → CompleteChallenges 7).
            // P340: the ladder is **four categories × eight missions**, not one list. `us/StageData.bytes` holds exactly
            // 32 rows in 27xxx and nothing more — 271xx (AR & SG), 272xx, 273xx, 274xx, each gap-free 01–08. Retail's
            // own `type 41` reply for the same request carries 32 records, which is what exposed the narrow range: we
            // answered 8 and the client showed one category's progress.
            41 => [
                .. Range(27101, 27108),
                .. Range(27201, 27208),
                .. Range(27301, 27308),
                .. Range(27401, 27408),
            ],
            59 => [31987],
            _ => [],
        };

        /// <summary>The <c>type</c> whose list contains <paramref name="stageId"/>, or 0 when none does.</summary>
        internal static int TypeFor(uint stageId)
        {
            foreach (int type in Types)
            {
                if (Array.IndexOf(For(type), stageId) >= 0) return type;
            }

            return 0;
        }

        private static uint[] Range(uint first, uint last)
        {
            uint[] ids = new uint[last - first + 1];
            for (uint i = 0; i < ids.Length; i++) ids[i] = first + i;
            return ids;
        }
    }
}
