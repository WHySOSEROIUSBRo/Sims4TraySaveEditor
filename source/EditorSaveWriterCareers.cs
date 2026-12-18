using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SimCareerChange
    {
        internal ulong CareerId, TrackId;
        internal int Level;
        internal bool Remove;
    }

    internal sealed class SimCareerSnapshot
    {
        internal ulong CareerId, TrackId;
        internal int Level;
        internal bool CanEdit, IsOccupation;
    }

    internal static partial class EditorSaveWriter
    {
        private static string CareerTrackerProblem(EditorSaveMessage tracker)
        {
            if (tracker == null) return null;
            if (tracker.Number(3, 0) != 0 || tracker.Number(8, 0) != 0)
                return EditorLocale.Text("은퇴 기록이 있는 심은 현재 직업 전환을 지원하지 않습니다.",
                    "Changing a retired Sim's employment is not supported yet.");
            if (!String.IsNullOrEmpty(tracker.Text(4)) || !String.IsNullOrEmpty(tracker.Text(5)))
                return EditorLocale.Text("직접 등록한 자영업 정보가 있는 심의 직업을 전환할 수 없습니다.",
                    "This Sim has a custom registered career.");
            var rows = tracker.Messages(1).ToArray();
            if (rows.Select(row => row.Number(1, 0)).Distinct().Count() != rows.Length)
                return EditorLocale.Text("중복 직업 기록을 확인할 수 없습니다.", "Duplicate career records could not be resolved.");
            if (tracker.Messages(2).GroupBy(row => Tuple.Create(row.Number(1, 0), row.Number(2, 0))).Any(group => group.Count() != 1))
                return EditorLocale.Text("중복 직업 이력 기록을 확인할 수 없습니다.", "Duplicate career histories could not be resolved.");
            return null;
        }

        private static bool IsProtectedCareer(ulong careerId)
        {
            return CareerCatalog.IsProtectedCareer(careerId);
        }

        private static bool TryReadEditableCareer(EditorSaveMessage career, out CareerChoice choice)
        {
            ulong id = career.Number(1, 0), track = career.Number(2, 0), level = career.Number(4, 0);
            choice = null;
            if (level > Int32.MaxValue || !CareerCatalog.TryGet(id, track, (int)level, out choice) ||
                !choice.CanEdit || !choice.IsOccupation || !CareerCatalog.IsInstalled(choice) ||
                career.Number(3, 0) != (ulong)choice.CareerLevel ||
                TraitCatalog.HasCareerOverride(id, track, choice.LevelId)) return false;
            // Idle regular career records may be edited; leave running events,
            // gig ownership, rabbit holes and work assignments under game control.
            return career.Number(5, 0) == 0 && career.Number(13, 1) == 0 && career.Number(14, 1) == 0 &&
                career.Number(23, 0) == 0 && career.Number(27, 0) == 0 && career.Number(37, 0) == 0 &&
                career.SelectFields(20, 22, 29, 32, 38, 39, 44).IsEmpty;
        }

        private static void ReadCareers(EditorSaveMessage sim, SimStateSnapshot state)
        {
            try {
                var tracker = OptionalChild(sim.Message(30), 12);
                string trackerProblem = CareerTrackerProblem(tracker);
                state.CareerAdditionBlockedReason = trackerProblem;
                if (tracker == null) return;
                foreach (var row in tracker.Messages(1)) {
                    ulong careerId = row.Number(1, 0);
                    ulong level = row.Number(4, 0);
                    CareerChoice ignored;
                    bool isOccupation = !IsProtectedCareer(careerId);
                    bool editable = TryReadEditableCareer(row, out ignored);
                    state.Careers.Add(new SimCareerSnapshot {
                        CareerId = careerId, TrackId = row.Number(2, 0),
                        Level = level <= Int32.MaxValue ? (int)level : 0, IsOccupation = isOccupation,
                        CanEdit = editable && trackerProblem == null
                    });
                    if (isOccupation && !editable && state.CareerAdditionBlockedReason == null)
                        state.CareerAdditionBlockedReason = EditorLocale.Text(
                            "모드 직업 또는 근무 중인 직업이 있어 새 직업을 등록할 수 없습니다.",
                            "An unverified or currently active occupation prevents assigning a new job.");
                }
            }
            catch (InvalidDataException) {
                state.Careers.Clear();
                state.CareerAdditionBlockedReason = EditorLocale.Text(
                    "현재 직업 기록을 확인할 수 없습니다.", "The active career records could not be decoded.");
            }
        }

        private static void ValidateCareerRequests(SimCareerChange[] changes)
        {
            if (changes == null || changes.Length == 0) return;
            if (changes.Length > DraftRecoveryState.MaximumCareerEdits || changes.Any(change => change == null ||
                change.CareerId == 0 || change.TrackId == 0 || change.Level < 1) ||
                changes.Select(change => change.CareerId).Distinct().Count() != changes.Length)
                throw CareerProblem("직업별로 한 개의 직급 변경 또는 제거를 지정하세요.",
                    "Specify one job change or removal per career.");
            foreach (var change in changes) {
                CareerChoice choice;
                if (!CareerCatalog.TryGet(change.CareerId, change.TrackId, change.Level, out choice) ||
                    !choice.CanEdit || !choice.IsOccupation || !CareerCatalog.IsInstalled(choice) ||
                    TraitCatalog.HasCareerOverride(change.CareerId, change.TrackId, choice.LevelId))
                    throw CareerProblem("설치된 게임에서 확인된 직업과 직급을 선택해 주세요.",
                        "Select a verified job and rank from the installed game.");
            }
        }

        private static void ApplyCareers(SaveRecords records, EditorSaveMessage sim, SimCareerChange[] changes,
            AppliedSimState expected)
        {
            if (changes == null || changes.Length == 0) return;
            ulong age = sim.Number(8, 0);
            if (!SimLifeStageCatalog.IsKnownStage(age) || sim.Number(60, 0) > 1)
                throw CareerProblem("청소년 이상 사람형 심의 직업을 선택하세요.",
                    "Choose an occupation for a human-bodied Sim aged teen or older.");
            var attributes = EnsureChild(sim, 30);
            var tracker = OptionalChild(attributes, 12);
            string problem = CareerTrackerProblem(tracker);
            if (problem != null) throw new InvalidDataException(problem);
            if (tracker == null) tracker = EnsureChild(attributes, 12);
            var active = tracker.Messages(1).ToDictionary(row => row.Number(1, 0));
            var gameplay = OptionalChild(records.Root.Message(2), 8);
            ulong now = gameplay == null ? 0 : gameplay.Number(1, 0);
            foreach (var change in changes.Where(item => item.Remove)) {
                EditorSaveMessage row;
                CareerChoice original;
                if (!active.TryGetValue(change.CareerId, out row) ||
                    row.Number(2, 0) != change.TrackId || row.Number(4, 0) != (ulong)change.Level ||
                    !TryReadEditableCareer(row, out original))
                    throw CareerProblem("이미 바뀌었거나 근무 중인 직업을 제거할 수 없습니다.",
                        "The current job has changed or cannot be removed during active work.");
                UpdateCareerHistory(tracker, row, original, now, true);
                tracker.RemoveMessage(1, row);
                active.Remove(change.CareerId);
            }
            foreach (var change in changes.Where(item => !item.Remove)) {
                CareerChoice choice;
                if (!CareerCatalog.TryGet(change.CareerId, change.TrackId, change.Level, out choice) ||
                    !choice.CanEdit || !choice.IsOccupation || !CareerCatalog.IsInstalled(choice) ||
                    ((ulong)choice.AgeMask & age) == 0)
                    throw CareerProblem("이 나이의 심은 선택한 직업에 등록할 수 없습니다.",
                        "The selected occupation is unavailable for this Sim's age.");
                EditorSaveMessage row;
                if (active.TryGetValue(change.CareerId, out row)) {
                    CareerChoice original;
                    if (!TryReadEditableCareer(row, out original))
                        throw CareerProblem("근무 중이거나 확인되지 않은 직업을 편집할 수 없습니다.",
                            "An active or unverified career cannot be edited.");
                    if (row.Number(2, 0) == change.TrackId && row.Number(4, 0) == (ulong)change.Level) continue;
                    if (row.Number(2, 0) != change.TrackId)
                        UpdateCareerHistory(tracker, row, original, now, true);
                    SetCareerRank(row, choice, false);
                } else {
                    if (active.Keys.Any(id => !IsProtectedCareer(id)))
                        throw CareerProblem("기존 직업을 그만두도록 설정한 뒤 새 직업을 선택하세요.",
                            "Remove the existing occupation before assigning another one.");
                    row = EditorSaveMessage.Parse(new byte[0]);
                    row.SetNumber(1, 0, choice.CareerId);
                    SetCareerRank(row, choice, true);
                    row.SetNumber(5, 0, 0);
                    if (now != 0) row.SetNumber(17, 0, now);
                    tracker.AppendMessage(1, row);
                    row = tracker.Messages(1).Single(item => item.Number(1, 0) == change.CareerId);
                    active.Add(change.CareerId, row);
                }
                UpdateCareerHistory(tracker, row, choice, now, false);
            }
            expected.LifeStageCareers = tracker.Serialize();
        }

        private static void SetCareerRank(EditorSaveMessage row, CareerChoice choice, bool newEnrollment)
        {
            row.SetNumber(2, 0, choice.TrackId);
            row.SetNumber(3, 0, (ulong)choice.CareerLevel);
            row.SetNumber(4, 0, (ulong)choice.UserLevel);
            row.SetNumber(16, 0, 0);
            row.SetNumber(21, 0, 0);
            if (newEnrollment)
            {
                row.SetNumber(9, 0, choice.CompanyNameHash);
                row.SetNumber(33, 0, choice.ShiftType);
                if (choice.CanFollow) row.SetNumber(40, 0, 1);
            }
        }

        private static void UpdateCareerHistory(EditorSaveMessage tracker, EditorSaveMessage row, CareerChoice choice,
            ulong now, bool leaving)
        {
            var history = tracker.Messages(2).SingleOrDefault(item => item.Number(1, 0) == choice.CareerId &&
                item.Number(2, 0) == choice.TrackId);
            bool create = history == null;
            if (create) {
                history = EditorSaveMessage.Parse(new byte[0]);
                history.SetNumber(1, 0, choice.CareerId);
                history.SetNumber(2, 0, choice.TrackId);
            }
            history.SetNumber(3, 0, row.Number(3, 0));
            ulong level = row.Number(4, 0);
            history.SetNumber(4, 0, level);
            if (leaving) history.SetNumber(5, 0, now);
            history.SetNumber(6, 0, Math.Max(history.Number(6, 0), level));
            history.SetNumber(7, 0, row.Number(21, 0));
            ulong pay = Convert.ToUInt64(choice.DailyPay);
            if (pay != 0 || create) history.SetNumber(8, 0, pay);
            history.SetNumber(12, 0, row.Number(33, 0));
            if (create) tracker.AppendMessage(2, history);
        }

        private static InvalidDataException CareerProblem(string korean, string english)
        {
            return new InvalidDataException(EditorLocale.Text(korean, english));
        }
    }
}
