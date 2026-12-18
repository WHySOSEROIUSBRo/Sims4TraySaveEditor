using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static class SimSchoolCatalog
    {
        internal const ulong DropoutTrait = 277741;
        internal const ulong ElementarySchoolCareer = 12895, ElementarySchoolTrack = 12900;
        internal static ulong QuitGradeTrait(int displayedGrade) { return (ulong)(98702 + displayedGrade); }
        private static readonly HashSet<ulong> OtherExitTraits = new HashSet<ulong> {
            277740, 277742, 291086, 378502
        };
        private static readonly HashSet<ulong> SchoolClubs = new HashSet<ulong> {
            276602, 276603, 276604, 276605
        };
        private static readonly Lazy<string> GameRoot = new Lazy<string>(WorldMapData.FindInstallation);

        internal static bool IsInstalled
        {
            get {
                return GameRoot.Value != null && File.Exists(Path.Combine(GameRoot.Value, "EP12", "SimulationFullBuild0.package"));
            }
        }

        internal static bool IsSchoolClub(ulong careerId) { return SchoolClubs.Contains(careerId); }
        internal static bool IsStudentAge(ulong age) { return age == 4 || age == SimLifeStageCatalog.Teen; }
        internal static ulong SchoolCareerId(ulong age)
        {
            return age == 4 ? ElementarySchoolCareer : SimLifeStageCatalog.TeenSchoolCareer;
        }
        internal static ulong SchoolTrackId(ulong age)
        {
            return age == 4 ? ElementarySchoolTrack : SimLifeStageCatalog.TeenSchoolTrack;
        }
        internal static bool TryGetGrade(ulong age, int grade, out CareerChoice choice)
        {
            choice = null;
            if (!IsStudentAge(age) || grade < 1 || grade > 5) return false;
            return CareerCatalog.TryGet(SchoolCareerId(age), SchoolTrackId(age), grade, out choice);
        }
        internal static bool CanSetGrade(ulong age, int grade)
        {
            CareerChoice choice;
            return TryGetGrade(age, grade, out choice) && CareerCatalog.IsInstalled(choice) &&
                !TraitCatalog.HasCareerOverride(choice.CareerId, choice.TrackId, choice.LevelId);
        }
        internal static bool HasOtherExitTrait(IEnumerable<ulong> traits) { return traits.Any(OtherExitTraits.Contains); }
        internal static bool EligibleForEnrollment(IEnumerable<ulong> traits) { return !HasOtherExitTrait(traits); }
        internal static bool EligibleForAutomaticEnrollment(IEnumerable<ulong> traits)
        {
            return EligibleForEnrollment(traits) && !traits.Contains(DropoutTrait);
        }
    }

    internal static partial class EditorSaveWriter
    {
        private static bool IsSchoolCareer(ulong careerId)
        {
            return careerId == SimLifeStageCatalog.TeenSchoolCareer || SimSchoolCatalog.IsSchoolClub(careerId);
        }

        private static bool TryReadIdleSchoolCareer(EditorSaveMessage row, out CareerChoice choice)
        {
            ulong career = row.Number(1, 0), track = row.Number(2, 0), level = row.Number(4, 0);
            choice = null;
            if ((!IsSchoolCareer(career) && career != SimSchoolCatalog.ElementarySchoolCareer) || level < 1 || level > Int32.MaxValue ||
                !CareerCatalog.TryGet(career, track, (int)level, out choice) || !CareerCatalog.IsInstalled(choice) ||
                row.Number(3, 0) != (ulong)choice.CareerLevel || TraitCatalog.HasCareerOverride(career, track, choice.LevelId))
                return false;
            return row.Number(5, 0) == 0 && row.Number(13, 1) == 0 && row.Number(14, 1) == 0 &&
                row.Number(23, 0) == 0 && row.Number(27, 0) == 0 && row.Number(37, 0) == 0 &&
                row.SelectFields(20, 22, 29, 32, 38, 39, 44).IsEmpty;
        }

        private static string CheckSchoolEnrollment(EditorSaveMessage sim, EditorSaveMessage careerTracker, IList<ulong> traits)
        {
            if (sim.Number(8, 0) != SimLifeStageCatalog.Teen || !CanEditRelationshipOf(sim))
                return EditorLocale.Text("고등학교 재학 상태는 생존한 청소년 심만 변경할 수 있습니다.",
                    "Only living teen Sims can change high school enrollment.");
            if (!SimSchoolCatalog.IsInstalled)
                return EditorLocale.Text("하이 스쿨 라이프 확장팩(EP12)이 필요합니다.", "High School Years (EP12) is required.");
            if (!SimSchoolCatalog.EligibleForEnrollment(traits))
                return EditorLocale.Text("조기 졸업, 퇴학 또는 학력 인정 기록이 있어 재학 상태를 변경할 수 없습니다.",
                    "Early graduation, expulsion or education qualification records prevent changing school enrollment.");
            if (TraitCatalog.HasOverride(SimSchoolCatalog.DropoutTrait) ||
                TraitCatalog.HasCareerOverride(SimLifeStageCatalog.TeenSchoolCareer, SimLifeStageCatalog.TeenSchoolTrack))
                return EditorLocale.Text("모드가 학교 또는 자퇴 특성을 변경하여 확인할 수 없습니다.",
                    "A mod overrides the school or dropout trait.");
            if (careerTracker == null) return null;
            var schoolRows = careerTracker.Messages(1).Where(row => IsSchoolCareer(row.Number(1, 0))).ToArray();
            if (schoolRows.GroupBy(row => row.Number(1, 0)).Any(group => group.Count() != 1))
                return EditorLocale.Text("고등학교 또는 학교 동아리 기록을 중복 확인했습니다.",
                    "Duplicate high school or school club enrollment records were found.");
            if (schoolRows.Any(row => {
                CareerChoice choice;
                return !TryReadIdleSchoolCareer(row, out choice);
            }))
                return EditorLocale.Text("진행 중인 학교 수업·동아리 일정 또는 확인되지 않은 학교 기록을 먼저 마쳐 주세요.",
                    "Finish active school or club sessions before changing enrollment. An unverified school record may also block the edit.");
            var schoolHistory = careerTracker.Messages(2).Where(row => IsSchoolCareer(row.Number(1, 0)));
            if (schoolHistory.GroupBy(row => Tuple.Create(row.Number(1, 0), row.Number(2, 0))).Any(group => group.Count() != 1))
                return EditorLocale.Text("고등학교 또는 학교 동아리의 이력 기록이 중복됩니다.",
                    "Duplicate high school or school club histories were found.");
            return null;
        }

        private static void ReadSchoolEnrollment(EditorSaveMessage sim, SimStateSnapshot state)
        {
            if (sim.Number(8, 0) != SimLifeStageCatalog.Teen) return;
            try {
                var attributes = sim.Message(30);
                var tracker = OptionalChild(attributes, 10);
                var traits = tracker == null ? new List<ulong>() : tracker.VarintList(1);
                var careers = OptionalChild(attributes, 12);
                bool enrolled = careers != null && careers.Messages(1).Any(row => row.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer);
                state.SchoolDroppedOut = traits.Contains(SimSchoolCatalog.DropoutTrait) ? (bool?)true :
                    enrolled ? (bool?)false : null;
                state.SchoolEnrollmentBlockedReason = CheckSchoolEnrollment(sim, careers, traits);
            }
            catch (InvalidDataException) {
                state.SchoolEnrollmentBlockedReason = EditorLocale.Text("현재 학교 등록 기록을 읽을 수 없습니다.",
                    "The saved school enrollment records could not be decoded.");
            }
        }

        private static void ApplySchoolEnrollment(SaveRecords records, EditorSaveMessage sim, bool? droppedOut, AppliedSimState expected)
        {
            if (!droppedOut.HasValue) return;
            var attributes = EnsureChild(sim, 30);
            var tracker = EnsureChild(attributes, 10);
            var traits = tracker.VarintList(1);
            var careers = attributes.Message(12);
            var problem = CheckSchoolEnrollment(sim, careers, traits);
            if (problem != null) throw new InvalidDataException(problem);
            var gameplay = OptionalChild(records.Root.Message(2), 8);
            ulong now = gameplay == null ? 0 : gameplay.Number(1, 0);
            if (droppedOut.Value) {
                if (traits.Count(id => id == SimSchoolCatalog.DropoutTrait) != 1)
                    tracker.EditVarintMembers(1, new HashSet<ulong> { SimSchoolCatalog.DropoutTrait }, new[] { SimSchoolCatalog.DropoutTrait });
                if (careers != null) {
                    foreach (var row in careers.Messages(1).Where(item => IsSchoolCareer(item.Number(1, 0))).ToArray()) {
                        CareerChoice choice;
                        if (!TryReadIdleSchoolCareer(row, out choice))
                            throw CareerProblem("학교 또는 학교 동아리 기록을 종료할 수 없습니다.", "The school or school club could not be safely ended.");
                        if (choice.CareerId == SimLifeStageCatalog.TeenSchoolCareer) {
                            // Native high school levels award the corresponding quit-grade trait.
                            ulong gradeTrait = SimSchoolCatalog.QuitGradeTrait(choice.UserLevel);
                            if (!traits.Contains(gradeTrait)) {
                                if (TraitCatalog.HasOverride(gradeTrait))
                                    throw CareerProblem("모드가 학교 성적 기록 특성을 변경했습니다.", "A mod overrides the school grade-history trait.");
                                tracker.EditVarintMembers(1, null, new[] { gradeTrait });
                            }
                        }
                        UpdateCareerHistory(careers, row, choice, now, true);
                        careers.RemoveMessage(1, row);
                    }
                }
            }
            else {
                if (traits.Contains(SimSchoolCatalog.DropoutTrait)) {
                    var removed = new HashSet<ulong> { SimSchoolCatalog.DropoutTrait };
                    tracker.EditVarintMembers(1, removed, null);
                    MergeTraitKnowledge(expected, RemoveSavedTraitKnowledge(records, expected.Id, removed));
                }
                if (careers == null) careers = EnsureChild(attributes, 12);
                if (!careers.Messages(1).Any(row => row.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer)) {
                    var school = NewHighSchoolEnrollment(now, traits);
                    var history = careers.Messages(2).SingleOrDefault(item =>
                        item.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer && item.Number(2, 0) == SimLifeStageCatalog.TeenSchoolTrack);
                    if (history != null && history.Number(4, 0) >= 1 && history.Number(4, 0) <= 5 &&
                        history.Number(3, 0) + 1 == history.Number(4, 0)) {
                        // School re-enrollment is an editor action; restore the previously saved grade when available.
                        school.SetNumber(3, 0, history.Number(3, 0));
                        school.SetNumber(4, 0, history.Number(4, 0));
                    }
                    CareerChoice verifiedSchool;
                    if (!TryReadIdleSchoolCareer(school, out verifiedSchool))
                        throw CareerProblem("재등록할 학교의 성적 단계 또는 모드 설정을 확인할 수 없습니다.",
                            "The selected re-enrollment grade or its mod tuning could not be verified.");
                    careers.AppendMessage(1, school);
                    if (history == null || history.Number(3, 0) != school.Number(3, 0) ||
                        history.Number(4, 0) != school.Number(4, 0) || history.Number(6, 0) < school.Number(4, 0))
                        UpdateCareerHistory(careers, school, verifiedSchool, now, false);
                }
            }
            expected.Traits = tracker.Serialize();
            expected.LifeStageCareers = careers == null ? null : careers.Serialize();
        }

        private static void MergeTraitKnowledge(AppliedSimState expected, List<TraitKnowledgeEdit> updates)
        {
            if (updates.Count == 0) return;
            if (expected.TraitKnowledge == null) expected.TraitKnowledge = new List<TraitKnowledgeEdit>();
            foreach (var update in updates) {
                expected.TraitKnowledge.RemoveAll(prior => prior.Owner == update.Owner &&
                    prior.Observer == update.Observer && prior.Legacy == update.Legacy);
                expected.TraitKnowledge.Add(update);
            }
        }
    }
}
