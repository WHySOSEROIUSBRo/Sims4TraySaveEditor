using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static bool IsStudentSchoolCareer(ulong careerId)
        {
            return careerId == SimSchoolCatalog.ElementarySchoolCareer || careerId == SimLifeStageCatalog.TeenSchoolCareer;
        }

        private static string CheckSchoolGrade(EditorSaveMessage sim, EditorSaveMessage careers, IList<ulong> traits)
        {
            ulong age = sim.Number(8, 0);
            if (!SimSchoolCatalog.IsStudentAge(age) || !CanEditRelationshipOf(sim))
                return EditorLocale.Text("어린이와 청소년 심의 학교 성적만 설정할 수 있습니다.",
                    "Only living child and teen Sims can receive school grades.");
            if (SimSchoolCatalog.HasOtherExitTrait(traits))
                return EditorLocale.Text("조기 졸업, 퇴학 또는 별도의 학력 기록이 있어 성적을 변경할 수 없습니다.",
                    "Early graduation, expulsion or another educational status prevents grade changes.");
            ulong career = SimSchoolCatalog.SchoolCareerId(age), track = SimSchoolCatalog.SchoolTrackId(age);
            if (TraitCatalog.HasCareerOverride(career, track))
                return EditorLocale.Text("모드가 해당 학교 진로를 변경하고 있어 성적을 확인할 수 없습니다.",
                    "A mod overrides this school career or its track.");
            if (careers == null) return null;
            var schools = careers.Messages(1).Where(row => IsStudentSchoolCareer(row.Number(1, 0))).ToArray();
            if (schools.Length > 1 || (schools.Length == 1 && schools[0].Number(1, 0) != career))
                return EditorLocale.Text("학교 등록 기록이 중복되거나 나이 단계와 일치하지 않습니다.",
                    "The school enrollment is duplicated or does not match the Sim's age.");
            CareerChoice current;
            if (schools.Length == 1 && !TryReadIdleSchoolCareer(schools[0], out current))
                return EditorLocale.Text("진행 중인 학교 수업 또는 확인되지 않은 성적 기록을 먼저 정리해 주세요.",
                    "Finish the active school session or resolve the unverified grade record before editing.");
            if (careers.Messages(2).Count(row => row.Number(1, 0) == career && row.Number(2, 0) == track) > 1)
                return EditorLocale.Text("같은 학교 진로의 이력 기록이 중복됩니다.", "Duplicate histories were found for this school career.");
            return null;
        }

        private static void ReadSchoolGrade(EditorSaveMessage sim, SimStateSnapshot state)
        {
            ulong age = sim.Number(8, 0);
            if (!SimSchoolCatalog.IsStudentAge(age)) return;
            try {
                var attributes = sim.Message(30);
                var careers = OptionalChild(attributes, 12);
                var traits = OptionalChild(attributes, 10);
                if (careers != null) {
                    var rows = careers.Messages(1).Where(row => row.Number(1, 0) == SimSchoolCatalog.SchoolCareerId(age)).Take(2).ToArray();
                    if (rows.Length == 1) {
                        var row = rows[0];
                        ulong rank = row.Number(4, 0);
                        CareerChoice choice;
                        if (rank >= 1 && rank <= 5 && SimSchoolCatalog.TryGetGrade(age, (int)rank, out choice) &&
                            row.Number(2, 0) == choice.TrackId && row.Number(3, 0) == (ulong)choice.CareerLevel)
                            state.SchoolGrade = (int)rank;
                    }
                }
                state.SchoolGradeBlockedReason = CheckSchoolGrade(sim, careers, traits == null ? new List<ulong>() : traits.VarintList(1));
            }
            catch (InvalidDataException) {
                state.SchoolGradeBlockedReason = EditorLocale.Text("학교 성적 기록을 읽을 수 없습니다.",
                    "The saved school grades could not be decoded.");
            }
        }

        private static void ApplySchoolGrade(SaveRecords records, EditorSaveMessage sim, int? grade, AppliedSimState expected)
        {
            if (!grade.HasValue) return;
            ulong age = sim.Number(8, 0);
            var attributes = EnsureChild(sim, 30);
            var careers = attributes.Message(12);
            var traitTracker = attributes.Message(10);
            var traits = traitTracker == null ? new List<ulong>() : traitTracker.VarintList(1);
            string problem = CheckSchoolGrade(sim, careers, traits);
            if (problem != null) throw new InvalidDataException(problem);
            if (traits.Contains(SimSchoolCatalog.DropoutTrait))
                throw CareerProblem("성적을 변경하려면 자퇴한 심을 먼저 재입학시켜 주세요.",
                    "Re-enroll a dropout before setting a school grade.");
            CareerChoice choice;
            if (!SimSchoolCatalog.CanSetGrade(age, grade.Value) || !SimSchoolCatalog.TryGetGrade(age, grade.Value, out choice))
                throw CareerProblem("현재 게임에서 확인된 학교 성적 단계를 선택해 주세요.",
                    "Select a verified grade from the installed game.");

            if (careers == null) careers = EnsureChild(attributes, 12);
            var school = careers.Messages(1).SingleOrDefault(row => row.Number(1, 0) == choice.CareerId);
            var gameplay = OptionalChild(records.Root.Message(2), 8);
            ulong now = gameplay == null ? 0 : gameplay.Number(1, 0);
            if (school == null) {
                // An unschooled child/teen (including a newly imported Tray Sim) may be
                // explicitly enrolled by selecting an actual grade.
                school = EditorSaveMessage.Parse(new byte[0]);
                school.SetNumber(1, 0, choice.CareerId);
                SetCareerRank(school, choice, true);
                school.SetNumber(5, 0, 0);
                if (now != 0) school.SetNumber(17, 0, now);
                careers.AppendMessage(1, school);
            }
            else if (school.Number(4, 0) != (ulong)choice.UserLevel) {
                SetCareerRank(school, choice, false);
            }
            else return;

            UpdateCareerHistory(careers, school, choice, now, false);
            expected.LifeStageCareers = careers.Serialize();
        }
    }
}
