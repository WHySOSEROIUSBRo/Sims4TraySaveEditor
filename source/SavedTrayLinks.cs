using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SimsTrayPlanner
{
    internal sealed class SavedTrayLinks
    {
        private readonly List<SavedTrayHouseholdLink> households = new List<SavedTrayHouseholdLink>();
        private readonly List<SavedTraySimLink> members = new List<SavedTraySimLink>();

        internal ulong AccountId { get; set; }
        internal IReadOnlyList<SavedTrayHouseholdLink> Households { get { return households; } }
        internal IReadOnlyList<SavedTraySimLink> Members { get { return members; } }

        internal void AddHousehold(string trayPath, string traySha256, ulong householdId, IDictionary<ulong, ulong> simIds)
        {
            households.Add(new SavedTrayHouseholdLink(trayPath, traySha256, householdId, simIds));
        }

        internal void AddMember(TrayMemberAddition addition, ulong householdId, ulong simId)
        {
            members.Add(new SavedTraySimLink(addition.DonorPath, addition.DonorSha256, householdId, addition.DonorSimId, simId));
        }
    }

    internal sealed class SavedTrayHouseholdLink
    {
        internal readonly string TrayPath, TraySha256;
        internal readonly ulong HouseholdId;
        internal readonly IReadOnlyDictionary<ulong, ulong> SimIds;

        internal SavedTrayHouseholdLink(string trayPath, string traySha256, ulong householdId, IDictionary<ulong, ulong> simIds)
        {
            TrayPath = trayPath;
            TraySha256 = traySha256;
            HouseholdId = householdId;
            SimIds = new ReadOnlyDictionary<ulong, ulong>(new Dictionary<ulong, ulong>(simIds));
        }
    }

    internal sealed class SavedTraySimLink
    {
        internal readonly string TrayPath, TraySha256;
        internal readonly ulong HouseholdId, TraySimId, SimId;

        internal SavedTraySimLink(string trayPath, string traySha256, ulong householdId, ulong traySimId, ulong simId)
        {
            TrayPath = trayPath;
            TraySha256 = traySha256;
            HouseholdId = householdId;
            TraySimId = traySimId;
            SimId = simId;
        }
    }
}
