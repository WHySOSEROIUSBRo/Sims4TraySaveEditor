using System;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private void FillSimSkillsSchool(SimSkillsEntry entry, SimStateSnapshot saved, SimStateChange pending, bool tuningReady)
        {
            var view = entry.View;
            var school = new SimSkillsSchool();
            view.School = school;
            bool originalTeen = entry.Sim.AgeFlags == SimLifeStageCatalog.Teen;
            bool originalChild = entry.Sim.AgeFlags == 4;
            bool fromTray = entry.Addition != null || entry.Sim.HouseholdId == 0;
            bool hasDropoutTrait = entry.Sim.Traits.Contains(SimSchoolCatalog.DropoutTrait);
            bool otherExit = SimSchoolCatalog.HasOtherExitTrait(entry.Sim.Traits);
            school.OriginalGrade = saved == null ? null : saved.SchoolGrade;
            school.GradeLevel = pending != null && pending.SchoolGrade.HasValue ? pending.SchoolGrade : school.OriginalGrade;
            if (originalChild)
                school.Original = school.OriginalGrade.HasValue ? (bool?)false : null;
            else if (originalTeen)
                school.Original = saved == null ? (hasDropoutTrait ? (bool?)true : null) : saved.SchoolDroppedOut;
            else
                school.Original = hasDropoutTrait ? (bool?)true : otherExit ? null : (bool?)false;
            school.Value = pending != null && pending.SchoolDroppedOut.HasValue ? pending.SchoolDroppedOut : school.Original;
            var currentSchool = view.Careers.FirstOrDefault(job => job.CareerId == SimLifeStageCatalog.TeenSchoolCareer ||
                job.CareerId == SimSchoolCatalog.ElementarySchoolCareer);
            if (currentSchool != null && currentSchool.OriginalLevel.HasValue) {
                CareerChoice grade;
                if (CareerCatalog.TryGet(currentSchool.CareerId, currentSchool.TrackId, currentSchool.OriginalLevel.Value, out grade))
                    school.Grade = L(grade.KoreanRank, grade.EnglishRank);
            }
            view.RefreshSchoolOptions = () => {
                ulong stage = TraitEditingAge(entry);
                school.IsElementary = stage == 4;
                school.Visible = SimSchoolCatalog.IsStudentAge(stage);
                bool human = CompatibleSave && !entry.Sim.IsDeceased && (entry.Sim.SpeciesCode ?? 1) <= 1;
                school.BlockReason = !human ? L("청소년 인간형 심의 학교 상태를 편집할 수 있습니다.",
                    "School enrollment can be edited for a living human-bodied teen.") :
                    !SimSchoolCatalog.IsInstalled ? L("하이스쿨 라이프 확장팩이 필요합니다.", "High School Years is required.") :
                    !tuningReady ? L("학교 튜닝과 모드 설정을 확인하지 못했습니다.", "School tuning and mod overrides could not be checked.") :
                    !fromTray && saved == null ? L("현재 학교 상태를 읽지 못했습니다.", "The saved school state could not be read.") :
                    otherExit ? L("졸업·퇴학 또는 별도의 학력 기록이 있는 심은 자퇴·재입학을 변경할 수 없습니다.",
                        "Graduation, expulsion or another educational status prevents changing enrollment.") :
                    TraitCatalog.HasOverride(SimSchoolCatalog.DropoutTrait) ||
                    TraitCatalog.HasCareerOverride(SimLifeStageCatalog.TeenSchoolCareer, SimLifeStageCatalog.TeenSchoolTrack) ?
                    L("모드가 학교나 자퇴 특성을 변경하고 있습니다.", "A mod overrides the school career or dropout trait.") :
                    originalTeen && saved != null ? saved.SchoolEnrollmentBlockedReason : null;
                school.OtherExitLabel = otherExit ? L("별도 학력 상태", "Other school completion status") : null;
                school.CanEdit = school.Visible && !school.IsElementary && String.IsNullOrWhiteSpace(school.BlockReason);
                if (school.IsElementary) school.BlockReason = null;
                school.AvailableGrades = school.Visible && tuningReady ? Enumerable.Range(1, 5)
                    .Where(grade => SimSchoolCatalog.CanSetGrade(stage, grade)).ToArray() : new int[0];
                school.GradeBlockedReason = !human ? L("생존한 어린이와 청소년 심의 성적을 설정할 수 있습니다.",
                    "School grades can be set for living child and teen Sims.") :
                    !tuningReady ? L("학교 튜닝과 모드 설정을 확인하지 못했습니다.", "School tuning and mod overrides could not be checked.") :
                    !fromTray && saved == null ? L("현재 학교 상태를 읽지 못했습니다.", "The saved school state could not be read.") :
                    stage == SimLifeStageCatalog.Teen && otherExit ?
                    L("다른 학력 상태가 적용된 심의 성적을 설정할 수 없습니다.", "Another school completion status prevents changing grades.") :
                    school.AvailableGrades.Length == 0 ?
                    L("설치된 학교 성적 튜닝을 확인할 수 없습니다.", "Verified school grade tuning is unavailable.") :
                    saved != null && stage == entry.Sim.AgeFlags.GetValueOrDefault() ? saved.SchoolGradeBlockedReason : null;
                school.GradeCanEdit = school.Visible && String.IsNullOrWhiteSpace(school.GradeBlockedReason);
                view.ProjectSchoolTrait();
            };
            view.RefreshSchoolOptions();
        }

        private static bool? SimSkillsSchoolEdit(SimSkillsMember member)
        {
            return member.School != null && member.School.Changed ? member.School.Value : null;
        }

        private static int? SimSkillsSchoolGradeEdit(SimSkillsMember member)
        {
            return member.School != null && member.School.GradeChanged ? member.School.GradeLevel : null;
        }
    }
}
