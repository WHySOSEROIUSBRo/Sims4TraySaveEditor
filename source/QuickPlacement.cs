using System;
using System.Collections.Generic;

namespace SimsTrayPlanner
{
    internal static class QuickPlacement
    {
        // The caller supplies the selected world's lots. The current queue changes
        // only if the caller commits the returned placements after this succeeds.
        internal static List<Placement> Build(List<Placement> existing, IEnumerable<TrayFamily> library,
            IEnumerable<LotEntry> worldLots, int maxCount, Random random = null, ISet<ulong> slatedEvictions = null)
        {
            if (existing == null) throw new ArgumentNullException("existing");
            if (library == null) throw new ArgumentNullException("library");
            if (worldLots == null) throw new ArgumentNullException("worldLots");
            if (maxCount < 0) throw new ArgumentOutOfRangeException("maxCount");
            if (maxCount == 0) return new List<Placement>();

            var familyKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var zoneKeys = new HashSet<ulong>();
            var draft = new List<Placement>(existing);
            foreach (Placement record in draft)
            {
                if (record == null || String.IsNullOrWhiteSpace(record.TrayFile) || record.ZoneId == 0
                    || !familyKeys.Add(record.TrayFile) || !zoneKeys.Add(record.ZoneId))
                    throw new InvalidOperationException("기존 배치표에 비어 있거나 중복된 가족·부지 기록이 있습니다.");
            }

            var families = new List<TrayFamily>();
            foreach (TrayFamily family in library)
            {
                if (CanSelectFamily(family) && familyKeys.Add(family.FileName))
                    families.Add(family);
            }

            var lots = new List<LotEntry>();
            foreach (LotEntry lot in worldLots)
            {
                if ((PlacementRules.CanAssign(lot) || (PlacementRules.CanAssignAfterEviction(lot) && slatedEvictions != null && slatedEvictions.Contains(lot.ZoneId)))
                    && zoneKeys.Add(lot.ZoneId))
                    lots.Add(lot);
            }

            int count = Math.Min(maxCount, Math.Min(families.Count, lots.Count));
            var additions = new List<Placement>(count);
            if (count == 0) return additions;

            Random generator = random ?? new Random();
            for (int index = 0; index < count; index++)
            {
                TrayFamily family = Choose(families, index, generator);
                LotEntry lot = Choose(lots, index, generator);
                additions.Add(PlacementRules.Add(draft, family, lot, String.Empty, null, slatedEvictions != null && slatedEvictions.Contains(lot.ZoneId)));
            }
            return additions;
        }

        internal static bool CanSelectFamily(TrayFamily family)
        {
            return family != null && !String.IsNullOrWhiteSpace(family.FileName)
                && family.Members != null && family.Members.Count != 0
                && (family.Status == "Verified" || family.Status == "Unlisted");
        }

        // Partially shuffles the candidates without sharing or modifying the source collection.
        private static T Choose<T>(List<T> candidates, int index, Random random)
        {
            int picked = random.Next(index, candidates.Count);
            T candidate = candidates[picked];
            candidates[picked] = candidates[index];
            candidates[index] = candidate;
            return candidate;
        }
    }
}
