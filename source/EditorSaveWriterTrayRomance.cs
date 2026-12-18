using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        internal static void AppendImportedRomance(EditorSaveMessage root, Dictionary<ulong, EditorSaveMessage> sims)
        {
            foreach (var actor in sims)
            {
                ulong first = actor.Key;
                ulong fiance = actor.Value.Number(68, 1);
                var steadies = SteadyIds(actor.Value);
                foreach (ulong second in steadies.Concat(fiance == 0 ? Enumerable.Empty<ulong>() : new[] { fiance }).Distinct())
                {
                    if (first >= second) continue;
                    bool engaged = fiance == second, dating = steadies.Contains(second);
                    var gameplay = EnsureChild(root.Message(2, true), 8);
                    var service = EnsureChild(gameplay, 13);
                    var pair = EditorSaveMessage.Parse(new byte[0]);
                    pair.SetNumber(1, 0, first);
                    pair.SetNumber(2, 0, second);
                    var shared = EnsureChild(pair, 3);
                    shared.SetFloat(5, 0);
                    // Household Tray files can contain the relationship status but no points.
                    // Initialize to the relationship scores observed in native stock save pairs;
                    // these are new starting scores, not historical values extracted from Tray.
                    int friendship = engaged ? 71 : 50;
                    int romance = engaged ? 46 : 50;
                    SetSocialTrack(shared, FriendshipTrack, friendship);
                    SetSocialTrack(shared, RomanceTrack, romance);
                    ChangeRelationBit(pair, 3, FriendshipLabel(friendship, false), true);
                    ChangeRelationBit(pair, 3, RomanceLabel(friendship, romance), true);
                    ChangeRelationBit(pair, 3, HasMetBit, true);
                    ChangeRelationBit(pair, 3, HaveBeenRomanticBit, true);
                    if (engaged) ChangeRelationBit(pair, 3, EngagedBit, true);
                    if (dating) ChangeRelationBit(pair, 3, SteadyBit, true);
                    pair.SetNumber(6, 0, gameplay.Number(1, 0));
                    pair.SetNumber(12, 0, 0);
                    service.AppendMessage(1, pair);
                }
            }
        }

        private static List<ulong> SteadyIds(EditorSaveMessage sim)
        {
            var list = sim.Message(72);
            return list == null ? new List<ulong>() : list.FixedIds(1);
        }

        internal static void VerifyImportedRomance(EditorSaveMessage root, Dictionary<ulong, EditorSaveMessage> expected,
            Dictionary<ulong, EditorSaveMessage> actual)
        {
            var service = OptionalChild(OptionalChild(root.Message(2), 8), 13);
            foreach (var actor in expected)
            {
                ulong first = actor.Key, fiance = actor.Value.Number(68, 1);
                var steadies = SteadyIds(actor.Value);
                foreach (ulong second in steadies.Concat(fiance == 0 ? Enumerable.Empty<ulong>() : new[] { fiance }).Distinct())
                {
                    EditorSaveMessage other;
                    if (!actual.TryGetValue(second, out other))
                        throw new InvalidDataException("등록된 약혼 또는 연인 대상 심을 다시 확인할 수 없습니다.");
                    bool engaged = fiance == second, dating = steadies.Contains(second);
                    var pair = service == null ? null : SingleRelationship(service.Messages(1).Where(row =>
                        (row.Number(1, 0) == first && row.Number(2, 0) == second) ||
                        (row.Number(1, 0) == second && row.Number(2, 0) == first)));
                    if (pair == null || (engaged && (other.Number(68, 1) != first || !HasRelationBit(pair, 3, EngagedBit))) ||
                        (dating && (!SteadyIds(other).Contains(first) || !HasRelationBit(pair, 3, SteadyBit))))
                        throw new InvalidDataException("저장된 약혼 또는 연인 관계를 다시 확인할 수 없습니다.");
                }
            }
        }
    }
}
