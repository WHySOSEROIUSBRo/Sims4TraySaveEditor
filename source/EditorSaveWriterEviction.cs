using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static readonly int[] SimLocationFields = { 2, 3, 25, 31, 32, 37, 47 };
        // Ordinary Slot19 homes serialize an inactive university configuration too.
        private static readonly byte[] DefaultUniversityHousing = { 0x08, 0x00, 0x10, 0x80, 0x60, 0x18, 0x00, 0x20, 0x00 };

        internal static HashSet<ulong> FindEvictableZones(string source, string expectedSourceSha256)
        {
            CheckFingerprint(expectedSourceSha256);
            var eligible = new HashSet<ulong>();
            SlotCopy.Read(source, expectedSourceSha256, raw => {
                var records = new SaveRecords(raw);
                if (records.Account.Text(10) != SupportedBuild) return;
                foreach (var entry in records.Zones)
                {
                    ulong household = entry.Value.Number(6, 1);
                    if (household == 0) continue;
                    try
                    {
                        PlanEviction(records, household, entry.Key);
                        eligible.Add(entry.Key);
                    }
                    catch (InvalidDataException) { }
                }
            });
            return eligible;
        }

        private sealed class EvictionPlan
        {
            public EditorSaveMessage Family, Zone, Lot;
            public List<ulong> Members;
            public List<ulong> AtFormerHome;
        }

        private sealed class EvictionRecord
        {
            public ulong Household, Zone;
            public List<ulong> Members;
            public string LotName;
            public Dictionary<ulong, byte[]> ExpectedSimLocations;
        }

        private static EvictionPlan PlanEviction(SaveRecords records, ulong household, ulong zoneId)
        {
            EditorSaveMessage family = Find(records.Families, household, "가구");
            EditorSaveMessage zone = Find(records.Zones, zoneId, "부지");
            EditorSaveMessage lot = records.GetLot(zoneId, zone).Lot;
            var slot = records.Root.Message(2, true);
            if (slot.Number(11, 0) == household || slot.Number(5, 1) == zoneId ||
                records.Root.Messages(8).Any(street => street.Number(6, 1) == household || street.Number(7, 1) == zoneId))
                throw new InvalidDataException("세이브에서 플레이 중인 가구나 마지막 플레이 부지는 퇴거할 수 없습니다.");

            ulong world = zone.Number(3, 0, true), physical = zone.Number(4, 0, true), description = zone.Number(12, 1);
            EditorSaveMessage gameplay = zone.Message(11);
            EditorSaveMessage university = zone.Message(22);
            if (lot.Number(7, 1) != StandardResidentialVenue || world == 0 || world > UInt32.MaxValue || physical == 0 ||
                description == 0 || description != lot.Number(1, 0, true) || zone.Number(18, 0) != 0 || zone.Number(19, 1) != 0 ||
                zone.Number(21, 0) != 0 || zone.Number(23, 0) != 0 ||
                (university != null && !university.IsEmpty && !university.Serialize().SequenceEqual(DefaultUniversityHousing)) ||
                lot.Messages(12).Any() || (gameplay != null && !gameplay.IsEmptyOrDefaultCurfew()) ||
                records.Zones.Values.Count(row => row.Number(3, 0) == world && row.Number(4, 0) == physical) != 1)
                throw new InvalidDataException("검증된 일반 주거 부지만 퇴거할 수 있습니다. 세대·임대·진행 중인 부지는 지원하지 않습니다.");

            var scenario = family.Message(33);
            if (family.Number(26, 0) != 0 || family.Number(35, 0) != 0 || (scenario != null && !scenario.IsEmpty))
                throw new InvalidDataException("숨김·종속 또는 시나리오 가구는 퇴거할 수 없습니다.");

            var owners = lot.Messages(4).ToList();
            var owned = family.Message(12);
            if (family.Number(4, 1) != zoneId || zone.Number(6, 1) != household || owners.Count != 1 ||
                owners[0].Number(3, 0) != household || (owned != null && owned.FixedIds(1).Count != 0) ||
                records.Families.Values.Count(row => row.Number(4, 1) == zoneId) != 1 ||
                records.Zones.Values.Count(row => row.Number(6, 1) == household) != 1 ||
                records.Lots.SelectMany(link => link.Lot.Messages(4)).Count(owner => owner.Number(3, 0) == household) != 1)
                throw new InvalidDataException("가구 주소·점유·부지 소유자 기록이 일치하는 한 가구만 퇴거할 수 있습니다.");

            ulong account = records.Account.Number(1, 1, true);
            byte[] persona = records.Account.Bytes(2, true);
            byte[] ownerPersona = owners[0].Bytes(2, true);
            if (account == 0 || persona.Length == 0 || !ownerPersona.SequenceEqual(persona) ||
                family.Number(1, 1) != account || zone.Number(7, 1) != account || owners[0].Number(1, 1, true) != account)
                throw new InvalidDataException("가구와 부지의 계정 소유 기록이 기준 세이브와 일치하지 않습니다.");

            List<ulong> members = VerifiedHouseholdMembers(records, family, household);
            if (records.HasTravelConflict(household, zoneId, members) || records.Root.Messages(12).Any(entry =>
                entry.Number(1, 1) == household || entry.Messages(3).Any(item => item.Number(1, 1) == zoneId)))
                throw new InvalidDataException("여행 또는 목적지 정리 기록에 연결된 가구와 부지는 퇴거할 수 없습니다.");

            var atHome = new List<ulong>();
            foreach (ulong id in members)
            {
                EditorSaveMessage sim = records.Sims[id];
                if (sim.Number(8, 0) == 1)
                    throw new InvalidDataException("부지의 아기 오브젝트와 연결될 수 있는 신생아 가구는 퇴거할 수 없습니다.");
                if (sim.Number(2, 1) != zoneId) continue;
                ulong actualWorld = sim.Number(3, 0);
                var simGameplay = sim.Message(47);
                var activity = sim.Message(37);
                var activityGameplay = simGameplay == null ? null : simGameplay.Message(6);
                if ((actualWorld != 0 && actualWorld != world) || sim.Number(31, 0) >= UInt32.MaxValue ||
                    (activity != null && !activity.IsEmpty) || (activityGameplay != null && !activityGameplay.IsEmpty) ||
                    (simGameplay != null && (simGameplay.Number(33, 1) != 0 || simGameplay.Number(34, 0) != 0)))
                    throw new InvalidDataException("퇴거 부지에 남은 심의 위치 또는 진행 중인 상호작용을 안전하게 분리할 수 없습니다.");
                atHome.Add(id);
            }
            return new EvictionPlan { Family = family, Zone = zone, Lot = lot, Members = members, AtFormerHome = atHome };
        }

        private static List<ulong> VerifiedHouseholdMembers(SaveRecords records, EditorSaveMessage family, ulong household)
        {
            List<ulong> members = family.Message(11, true).FixedIds(1);
            if (members.Count == 0 || members.Contains(0) || members.Distinct().Count() != members.Count ||
                !members.OrderBy(id => id).SequenceEqual(records.Sims.Where(pair => pair.Value.Number(4, 1) == household)
                    .Select(pair => pair.Key).OrderBy(id => id)))
                throw new InvalidDataException("가구 명단과 심의 소속 기록이 일치하지 않습니다.");
            return members;
        }

        private static EvictionRecord EvictFamily(SaveRecords records, ulong household, ulong zoneId)
        {
            EvictionPlan plan = PlanEviction(records, household, zoneId);
            plan.Family.SetNumber(4, 1, 0);
            plan.Zone.SetNumber(6, 1, 0);
            plan.Lot.RemoveMessage(4);
            // The title, building, household inventory and neighborhood household roster are independent of lot ownership.
            foreach (ulong id in plan.AtFormerHome)
            {
                EditorSaveMessage sim = records.Sims[id];
                sim.SetNumber(2, 1, 0);
                sim.SetNumber(3, 0, 0);
                sim.SetNumber(31, 0, sim.Number(31, 0) + 1);
                sim.RemoveMessage(25);
                sim.RemoveMessage(32);
                EditorSaveMessage gameplay = sim.Message(47);
                if (gameplay == null) continue;
                gameplay.RemoveMessage(1);
                if (gameplay.Number(8, 1) != 0) gameplay.RemoveNumber(8, 1);
                if (gameplay.Number(32, 0) != 0) gameplay.RemoveNumber(32, 0);
            }
            return new EvictionRecord {
                Household = household, Zone = zoneId, Members = plan.Members, LotName = plan.Lot.Text(3),
                ExpectedSimLocations = plan.Members.ToDictionary(id => id, id => records.Sims[id].SelectFields(SimLocationFields).Serialize())
            };
        }

        private static void VerifyEviction(SaveRecords records, EvictionRecord eviction, bool replaced)
        {
            EditorSaveMessage family = records.Families[eviction.Household];
            EditorSaveMessage zone = records.Zones[eviction.Zone];
            EditorSaveMessage lot = records.GetLot(eviction.Zone, zone).Lot;
            if (family.Number(4, 1, true) != 0 || !family.Message(11, true).FixedIds(1).SequenceEqual(eviction.Members) ||
                records.Zones.Values.Any(row => row.Number(6, 1) == eviction.Household) ||
                records.Lots.SelectMany(link => link.Lot.Messages(4)).Any(owner => owner.Number(3, 0) == eviction.Household) ||
                ((!replaced || !String.IsNullOrEmpty(eviction.LotName)) && lot.Text(3) != eviction.LotName))
                throw new InvalidDataException("퇴거한 가구의 명단 또는 부지의 소유 기록을 다시 읽은 결과가 일치하지 않습니다.");
            if (!replaced && (zone.Number(6, 1, true) != 0 || lot.Messages(4).Any() ||
                records.Families.Values.Any(row => row.Number(4, 1) == eviction.Zone)))
                throw new InvalidDataException("퇴거한 부지의 점유 기록이 비워지지 않았습니다.");

            foreach (ulong id in eviction.Members)
            {
                EditorSaveMessage sim = records.Sims[id];
                if (sim.Number(4, 1, true) != eviction.Household || sim.Number(2, 1) == eviction.Zone ||
                    !sim.SelectFields(SimLocationFields).Serialize().SequenceEqual(eviction.ExpectedSimLocations[id]))
                    throw new InvalidDataException("퇴거한 가구의 심 위치 또는 소속을 다시 읽은 결과가 일치하지 않습니다.");
            }
        }
    }
}
