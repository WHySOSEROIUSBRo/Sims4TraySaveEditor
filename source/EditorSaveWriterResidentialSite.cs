using System;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static bool IsSupportedResidentialSite(SaveRecords records, EditorSaveMessage zone, EditorSaveMessage lot)
        {
            ulong world = zone.Number(3, 0), physical = zone.Number(4, 0);
            ulong description = zone.Number(12, 1);
            if (lot.Number(7, 1) != StandardResidentialVenue || world == 0 || world > UInt32.MaxValue ||
                physical == 0 || physical > UInt32.MaxValue || description == 0 || description != lot.Number(1, 0))
                return false;

            var site = records.Zones.Values.Where(row =>
                row.Number(3, 0) == world && row.Number(4, 0) == physical).ToArray();
            ulong unit = zone.Number(18, 0), master = zone.Number(19, 1);
            if (unit == 0 && master == 0) return site.Length == 1;
            if (unit == 0 || master == 0 || site.Length == 0) return false;

            // Native apartment and penthouse ownership is per zone. Reject mixed venues or
            // ambiguous unit identifiers before touching any ownership links.
            ulong neighborhood = zone.Number(10, 1);
            if (neighborhood == 0 ||
                site.Any(row => row.Number(12, 1) != description || row.Number(10, 1) != neighborhood ||
                    row.Number(19, 1) != master || row.Number(18, 0) == 0) ||
                site.Select(row => row.Number(18, 0)).Distinct().Count() != site.Length)
                return false;
            foreach (EditorSaveMessage row in site)
            {
                var linked = records.GetLot(row.Number(1, 1, true), row).Lot;
                if (linked.Number(7, 1) != StandardResidentialVenue || linked.Number(1, 0) != description ||
                    linked.Messages(12).Any())
                    return false;
            }
            return true;
        }

        private static bool IsResidentialZoneReady(EditorSaveMessage zone, EditorSaveMessage lot)
        {
            var gameplay = zone.Message(11);
            var university = zone.Message(22);
            return zone.Number(21, 0) == 0 && zone.Number(23, 0) == 0 &&
                IsOrdinaryRoommateConfiguration(university) &&
                !lot.Messages(12).Any() && (gameplay == null || gameplay.IsEmptyOrDefaultCurfew());
        }

        private static bool IsOrdinaryRoommateConfiguration(EditorSaveMessage configuration)
        {
            if (configuration == null || configuration.IsEmpty) return true;
            // UniversityHousingConfiguration is also saved on ordinary homes.
            // Its roommate bed count may be nonzero; assigning a household leaves that setting intact.
            return configuration.Number(1, 0) == 0 && configuration.Number(3, 0) == 0 &&
                configuration.Number(6, 0) == 0 &&
                (configuration.Number(2, 0) & ~12288UL) == 0 &&
                configuration.Number(4, 0) <= UInt32.MaxValue &&
                configuration.WithoutFields(1, 2, 3, 4, 6).IsEmpty;
        }
    }
}
