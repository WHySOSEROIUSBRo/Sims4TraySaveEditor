using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private void SetSchoolStatus(bool? value)
        {
            var member = selected;
            if (member == null || member.School == null || !member.School.Visible ||
                member.School.Value == value || (!member.School.CanEdit && value != member.School.Original)) return;
            member.School.Value = value;
            if (value == true || value == null)
                member.School.GradeLevel = member.School.OriginalGrade;
            member.ProjectSchoolTrait();
            RefreshCareers();
        }

        private void SetSchoolGrade(int? grade)
        {
            var school = selected == null ? null : selected.School;
            if (school == null || !school.Visible || school.Value == true || school.GradeLevel == grade) return;
            if (grade != school.OriginalGrade &&
                (!school.GradeCanEdit || !grade.HasValue || !school.AvailableGrades.Contains(grade.Value))) return;
            school.GradeLevel = grade;
            RefreshCareers();
        }

        private sealed class SchoolStatusRow : Panel
        {
            private readonly SimSkillsWorkspace owner;
            private readonly Label name, status, gradeStatus;
            private readonly RelationshipChip dropout, enroll, undo, gradeUndo;
            private readonly RelationshipChip[] gradeButtons;
            private readonly bool showDropout, showEnroll, showUndo;
            private readonly bool showGradeUndo;
            private static readonly string[] GradeLetters = { "F", "D", "C", "B", "A" };

            internal SchoolStatusRow(SimSkillsWorkspace owner, SimSkillsSchool school)
            {
                this.owner = owner;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                string current = school.Value == true ? L("자퇴", "Dropped out") :
                    school.Value == false ? L("재학", "Enrolled") :
                    school.GradeChanged ? L("입학 예정", "Enrollment planned") :
                    school.OtherExitLabel ?? L("미등록", "Not enrolled");
                name = Caption((school.IsElementary ? L("초등학교", "Grade school") :
                    L("고등학교", "High school")) + " · " + current);
                name.Name = "SchoolStatus";
                name.Font = MapStyle.Button;
                name.ForeColor = MapStyle.Ink;
                string description = school.Changed ?
                    (school.Value == true ? L("자퇴 예정 · 자퇴 특성 자동 추가", "Dropout planned · Dropout trait added") :
                        L("입학 예정 · 자퇴 특성 자동 해제", "Enrollment planned · Dropout trait cleared")) :
                    school.Value == true ? L("자퇴 특성 적용 중", "Dropout trait present") :
                    school.Value == false ? L("재학 상태", "Enrolled") :
                    school.GradeChanged ? L("성적 설정과 함께 학교 등록 예정", "Enroll with the selected grade") :
                    school.OtherExitLabel ?? L("학교 등록 기록 없음", "No school enrollment record");
                if (!school.IsElementary && !school.CanEdit && !school.GradeCanEdit && school.BlockReason != null)
                    description = school.BlockReason;
                status = Caption(description);
                dropout = new RelationshipChip(L("자퇴", "Drop out")) {
                    Name = "DropOutSchool", AccessibleName = L("고등학교 자퇴", "Drop out of high school")
                };
                enroll = new RelationshipChip(school.Original == true || school.Value == true ?
                    L("재입학", "Re-enroll") : L("입학", "Enroll")) {
                    Name = "EnrollSchool", AccessibleName = L("고등학교 입학 또는 재입학", "Enroll or re-enroll in high school")
                };
                undo = new RelationshipChip("↶") { Name = "RestoreSchool", AccessibleName = L("학교 설정 되돌리기", "Undo school change") };
                bool canChooseAlternative = !school.Changed || !school.Original.HasValue;
                dropout.Visible = showDropout = !school.IsElementary && school.CanEdit && canChooseAlternative && school.Value != true;
                enroll.Visible = showEnroll = !school.IsElementary && school.CanEdit && canChooseAlternative && school.Value != false;
                undo.Visible = showUndo = !school.IsElementary && school.Changed;
                dropout.Click += (sender, args) => owner.SetSchoolStatus(true);
                enroll.Click += (sender, args) => owner.SetSchoolStatus(false);
                undo.Click += (sender, args) => owner.SetSchoolStatus(school.Original);
                string gradeText = L("성적", "Grade") + "  " + GradeName(school.GradeLevel);
                if (school.GradeChanged)
                    gradeText = L("성적", "Grade") + "  " + GradeName(school.OriginalGrade) + " → " +
                        GradeName(school.GradeLevel) + "  ·  " + L("변경 예정", "Pending");
                string gradeReason = school.Value == true ?
                    L("재입학 후 성적을 설정할 수 있습니다.", "Enroll again to change grades.") : school.GradeBlockedReason;
                gradeStatus = Caption(gradeText);
                gradeStatus.Name = "SchoolGradeStatus";
                gradeStatus.Font = MapStyle.Button;
                gradeStatus.ForeColor = MapStyle.Ink;
                gradeButtons = Enumerable.Range(1, 5).Reverse().Select(level => {
                    string letter = GradeLetters[level - 1];
                    var button = new RelationshipChip(letter) {
                        Name = "SchoolGrade" + letter,
                        AccessibleName = L(letter + " 등급 선택", "Select grade " + letter),
                        Enabled = school.GradeCanEdit && school.Value != true && school.AvailableGrades.Contains(level)
                    };
                    if (school.GradeLevel == level) {
                        button.Face = Color.FromArgb(214, 238, 235);
                        button.Border = Color.FromArgb(79, 153, 146);
                    }
                    button.Click += (sender, args) => owner.SetSchoolGrade(level);
                    owner.tips.SetToolTip(button, button.Enabled ? button.AccessibleName :
                        gradeReason ?? L("이 등급은 편집할 수 없습니다.", "This grade is unavailable for editing."));
                    return button;
                }).ToArray();
                gradeUndo = new RelationshipChip("↶") {
                    Name = "RestoreSchoolGrade",
                    AccessibleName = L("성적 변경 되돌리기", "Undo grade change"),
                    Visible = school.GradeChanged
                };
                showGradeUndo = school.GradeChanged;
                gradeUndo.Click += (sender, args) => owner.SetSchoolGrade(school.OriginalGrade);
                Controls.AddRange(new Control[] { name, status, dropout, enroll, undo, gradeStatus, gradeUndo });
                Controls.AddRange(gradeButtons);
                owner.tips.SetToolTip(name, school.IsElementary ? name.Text : school.BlockReason ?? name.Text);
                owner.tips.SetToolTip(status, description);
                owner.tips.SetToolTip(dropout, L("자퇴 특성을 추가하고 고등학교 및 학교 동아리 등록을 종료합니다.",
                    "Add the dropout trait and end high school and school-club enrollment."));
                owner.tips.SetToolTip(enroll, L("자퇴 특성을 해제하고 고등학교에 등록합니다.",
                    "Clear the dropout trait and enroll this Sim in high school."));
                owner.tips.SetToolTip(undo, undo.AccessibleName);
                owner.tips.SetToolTip(gradeStatus, gradeReason ?? gradeText);
                owner.tips.SetToolTip(gradeUndo, gradeUndo.AccessibleName);
            }

            private static string GradeName(int? level)
            {
                if (!level.HasValue || level.Value < 1 || level.Value > 5)
                    return L("미확인", "Unknown");
                string letter = GradeLetters[level.Value - 1];
                return L(letter + " 등급", letter);
            }

            internal int RowHeight { get { return owner.P(128); } }

            internal void PositionControls()
            {
                int edge = Width - owner.P(8), height = owner.P(29);
                Place(undo, showUndo, height, ref edge);
                Place(enroll, showEnroll, owner.P(77), ref edge);
                Place(dropout, showDropout, owner.P(72), ref edge);
                int labelWidth = Math.Max(1, edge - owner.P(10));
                name.SetBounds(owner.P(9), owner.P(3), labelWidth, owner.P(28));
                status.SetBounds(owner.P(9), owner.P(31), labelWidth, owner.P(28));
                int pad = owner.P(9), gap = owner.P(5), gradeTop = owner.P(92);
                gradeStatus.SetBounds(pad, owner.P(64), Math.Max(1, Width - pad * 2), owner.P(25));
                int gradeWidth = Math.Min(owner.P(58), Math.Max(1,
                    (Width - pad * 2 - gap * 5) / 6));
                for (int index = 0; index < gradeButtons.Length; index++)
                    gradeButtons[index].SetBounds(pad + index * (gradeWidth + gap), gradeTop, gradeWidth, height);
                if (showGradeUndo)
                    gradeUndo.SetBounds(pad + gradeButtons.Length * (gradeWidth + gap), gradeTop, gradeWidth, height);
            }

            private void Place(Control button, bool show, int width, ref int edge)
            {
                if (!show) return;
                edge -= width;
                int height = owner.P(29);
                button.SetBounds(edge, (owner.P(65) - height) / 2, width, height);
                edge -= owner.P(5);
            }

            internal void ReleaseTips()
            {
                foreach (var item in new Control[] { name, status, dropout, enroll, undo, gradeStatus, gradeUndo }.Concat(gradeButtons))
                    owner.tips.SetToolTip(item, null);
            }
        }
    }
}
