using System;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class PlayStartChange
    {
        public bool Clear;
        public ulong ZoneId, HouseholdId;
        public string TrayFile, TraySha256;

        internal bool MatchesTray(ulong zone, string file, string sha256)
        {
            return !Clear && TrayFile != null && ZoneId == zone &&
                String.Equals(TrayFile, file, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(TraySha256, sha256, StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static partial class EditorSaveWriter
    {
        private sealed class AppliedPlayStart
        {
            public bool Cleared;
            public ulong Household, Zone, World, Sim;
            public byte[] Camera, SlotLocation;
        }

        private static void ValidatePlayStartRequest(EditorSaveChange edit)
        {
            var request = edit.PlayStart;
            if (edit.HouseholdId != 0 || edit.ZoneId.HasValue || edit.EvictZoneId.HasValue || edit.SimId.HasValue ||
                edit.Funds.HasValue || HasMemberChange(edit) || edit.HouseholdName != null || edit.Description != null ||
                edit.TrayPath != null || edit.TrayExpectedSha256 != null || edit.TrayMemberEdits != null ||
                edit.TrayExcludedSimIds != null || edit.TrayMember != null || edit.MemberRemoval != null ||
                edit.Social != null || edit.FamilyRelation != null || edit.SimState != null)
                throw PlayStartProblem("시작 가구 변경은 별도로 지정해 주세요.",
                    "Keep the starting household change separate from other edits.");
            if (request.Clear)
            {
                if (request.ZoneId != 0 || request.HouseholdId != 0 || request.TrayFile != null || request.TraySha256 != null)
                    throw PlayStartProblem("시작 가구 지정을 해제할 때는 대상 가구를 지정할 수 없습니다.",
                        "Clearing the starting household requires an empty target.");
                return;
            }
            if (request.ZoneId == 0 || (request.HouseholdId == 0) == (request.TrayFile == null))
                throw PlayStartProblem("시작 가구와 그 가구의 부지를 함께 지정해 주세요.",
                    "Choose the starting household and its home lot.");
            if (request.TrayFile != null) {
                if (!String.Equals(Path.GetFileName(request.TrayFile), request.TrayFile, StringComparison.Ordinal) ||
                    !String.Equals(Path.GetExtension(request.TrayFile), ".householdbinary", StringComparison.OrdinalIgnoreCase))
                    throw PlayStartProblem("입주 예약 원본의 이름을 확인할 수 없습니다.", "The planned household’s Tray file is invalid.");
                CheckFingerprint(request.TraySha256);
            }
            else if (request.TraySha256 != null)
                throw PlayStartProblem("기존 가구에 Tray 원본이 지정되었습니다.", "An existing household cannot specify a Tray fingerprint.");
        }

        private static AppliedPlayStart ApplyPlayStart(SaveRecords records, PlayStartChange request, TrayImport imported)
        {
            if (request == null) return null;
            var slot = records.Root.Message(2, true);
            if (request.Clear)
            {
                slot.RemoveNumber(11, 0);
                slot.RemoveNumber(3, 1);
                slot.SetNumber(5, 1, 0);
                var clearedGameplay = slot.Message(8);
                if (clearedGameplay != null) clearedGameplay.RemoveMessage(3);
                return new AppliedPlayStart { Cleared = true };
            }
            ulong household = imported == null ? request.HouseholdId : imported.HouseholdId;
            EditorSaveMessage family, zone;
            if (!records.Families.TryGetValue(household, out family) || !records.Zones.TryGetValue(request.ZoneId, out zone) ||
                family.Number(4, 1) != request.ZoneId || zone.Number(6, 1) != household ||
                family.Number(26, 0) != 0 || family.Number(35, 0) != 0 ||
                records.Families.Values.Count(row => row.Number(4, 1) == request.ZoneId) != 1)
                throw PlayStartProblem("선택한 가구가 이 부지에 거주하는지 확인할 수 없습니다. 시작 가구를 다시 선택해 주세요.",
                    "The selected household no longer has this home lot. Choose the starting household again.");
            var members = VerifiedHouseholdMembers(records, family, household);
            ulong world = zone.Number(3, 0);
            if (world == 0 || world > UInt32.MaxValue)
                throw PlayStartProblem("선택한 부지의 월드를 확인할 수 없습니다.", "The selected lot’s world could not be verified.");
            if (records.HasTravelConflict(household, request.ZoneId, members))
                throw PlayStartProblem("여행 중인 가구는 집으로 돌아온 뒤 시작 가구로 지정할 수 있습니다.",
                    "This household can be selected after it returns home from travel.");

            ulong previousSim = family.Number(9, 1);
            ulong sim = members.Where(id => IsPlayStartSim(records.Sims[id], request.ZoneId))
                .OrderByDescending(id => id == previousSim).FirstOrDefault();
            if (sim == 0)
                throw PlayStartProblem("이 부지에서 플레이를 시작할 수 있는 심을 찾을 수 없습니다.",
                    "The household has no selectable Sim at this home lot.");

            var start = new AppliedPlayStart { Household = household, Zone = request.ZoneId, World = world, Sim = sim };
            SetPlayStartHousehold(family, start);
            if (imported != null) {
                // Imported families have both the validation copy and a record appended to the save.
                var written = records.Root.Messages(5).Single(row => row.Number(2, 1) == household);
                if (!Object.ReferenceEquals(family, written)) SetPlayStartHousehold(written, start);
                if (!Object.ReferenceEquals(family, imported.Household)) SetPlayStartHousehold(imported.Household, start);
            }

            slot.SetNumber(11, 0, household);
            ulong previousZone = slot.Number(5, 1);
            if (previousZone != 0 && previousZone != request.ZoneId) slot.SetNumber(5, 1, 0);
            ulong previousDistrict = slot.Number(3, 1);
            if (previousDistrict != 0 && previousDistrict != zone.Number(10, 1)) slot.RemoveNumber(3, 1);

            // The game uses saved camera coordinates only for the matching household and lot.
            // Omit a stale camera so the game's normal first-entry focus can choose this Sim.
            var gameplay = slot.Message(8);
            var camera = OptionalChild(gameplay, 3);
            if (camera != null && (camera.Number(5, 1) != request.ZoneId || camera.Number(6, 1) != household ||
                (camera.Number(1, 1) != 0 && camera.Number(1, 1) != sim)))
                gameplay.RemoveMessage(3);
            start.Camera = gameplay == null ? null : gameplay.Bytes(3);
            start.SlotLocation = slot.SelectFields(3, 5).Serialize();
            return start;
        }

        private static bool IsPlayStartSim(EditorSaveMessage sim, ulong zone)
        {
            ulong position = sim.Number(2, 1), age = sim.Number(8, 0);
            // Choose a controllable human from the home roster. Ghost and occult states are preserved.
            return (position == 0 || position == zone) && sim.Number(60, 0) <= 1 &&
                (age == 2 || age == 4 || age == 8 || age == 16 || age == 32 || age == 64 || age == 128);
        }

        private static void SetPlayStartHousehold(EditorSaveMessage family, AppliedPlayStart start)
        {
            family.SetNumber(9, 1, start.Sim);
            family.SetNumber(14, 0, 0);
            family.SetNumber(31, 0, 1);
            var gameplay = EnsureChild(family, 16);
            gameplay.SetNumber(22, 0, start.World);
            gameplay.SetNumber(23, 1, start.Zone);
        }

        private static void VerifyPlayStart(SaveRecords records, AppliedPlayStart start)
        {
            if (start == null) return;
            var slot = records.Root.Message(2, true);
            var gameplay = slot.Message(8);
            byte[] camera = gameplay == null ? null : gameplay.Bytes(3);
            if (start.Cleared)
            {
                if (!slot.SelectFields(3, 11).IsEmpty || slot.Number(5, 1, true) != 0 || camera != null)
                    throw PlayStartProblem("새 슬롯에 시작 가구 또는 시작 위치 기록이 남아 있습니다.",
                        "The new slot still contains an active household or resume location.");
                return;
            }
            var family = records.Families[start.Household];
            var householdGameplay = family.Message(16, true);
            if (slot.Number(11, 0, true) != start.Household ||
                !slot.SelectFields(3, 5).Serialize().SequenceEqual(start.SlotLocation) ||
                (camera == null) != (start.Camera == null) || (camera != null && !camera.SequenceEqual(start.Camera)) ||
                family.Number(4, 1, true) != start.Zone || family.Number(9, 1, true) != start.Sim ||
                family.Number(14, 0, true) != 0 || family.Number(31, 0, true) != 1 ||
                householdGameplay.Number(22, 0, true) != start.World || householdGameplay.Number(23, 1, true) != start.Zone ||
                records.Zones[start.Zone].Number(6, 1, true) != start.Household ||
                records.Sims[start.Sim].Number(4, 1, true) != start.Household ||
                !VerifiedHouseholdMembers(records, family, start.Household).Contains(start.Sim))
                throw PlayStartProblem("새 슬롯에서 시작 가구와 심을 다시 확인하지 못했습니다.",
                    "The starting household and Sim could not be verified in the new slot.");
        }

        private static InvalidDataException PlayStartProblem(string korean, string english)
        {
            return new InvalidDataException(EditorLocale.Text(korean, english));
        }
    }
}
