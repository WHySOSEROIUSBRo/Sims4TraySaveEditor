using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private readonly List<CareerRow> careerRows = new List<CareerRow>();
        private Label careerTitle, careerEmpty;
        private SchoolStatusRow schoolRow;

        private static string CareerName(CareerChoice choice)
        {
            string name = L(choice.KoreanCareer, choice.EnglishCareer);
            string branch = L(choice.KoreanTrack, choice.EnglishTrack);
            return String.IsNullOrWhiteSpace(branch) || String.Equals(name, branch, StringComparison.CurrentCultureIgnoreCase)
                ? name : name + " · " + branch;
        }

        private static string RankName(CareerChoice choice)
        {
            string level = String.Format(L("레벨 {0}", "Level {0}"), choice.UserLevel);
            string rank = L(choice.KoreanRank, choice.EnglishRank);
            return String.IsNullOrWhiteSpace(rank) || rank == level ? level : level + " · " + rank;
        }

        private static string[] CareerSignature(SimSkillsMember member)
        {
            return member.Careers.Where(job => job.Level.HasValue).OrderBy(job => job.CareerId)
                .Select(job => String.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", job.CareerId, job.TrackId, job.Level)).ToArray();
        }

        private void FillCareerRows()
        {
            foreach (var old in careerRows) { old.ReleaseTips(); old.Dispose(); }
            careerRows.Clear();
            if (schoolRow != null) { schoolRow.ReleaseTips(); schoolRow.Dispose(); schoolRow = null; }
            if (careerTitle == null) {
                careerTitle = Caption(L("직업", "Career"));
                careerTitle.Font = MapStyle.Button;
                careerTitle.ForeColor = MapStyle.Ink;
                careerEmpty = Caption(String.Empty);
                detailBody.Controls.AddRange(new Control[] { careerTitle, careerEmpty });
            }
            bool showSchool = selected != null && selected.School != null && selected.School.Visible;
            careerTitle.Text = showSchool ? L("현재 학교 · 직업", "Current school and career") :
                L("현재 직업", "Current career");
            if (showSchool) {
                schoolRow = new SchoolStatusRow(this, selected.School);
                detailBody.Controls.Add(schoolRow);
            }
            if (selected != null) {
                foreach (var job in selected.Careers.Where(job => (job.Level.HasValue || job.OriginalLevel.HasValue) &&
                    (!showSchool || job.CareerId != (selected.School.IsElementary ?
                        SimSchoolCatalog.ElementarySchoolCareer : SimLifeStageCatalog.TeenSchoolCareer)))) {
                    var row = new CareerRow(this, job);
                    careerRows.Add(row);
                    detailBody.Controls.Add(row);
                }
            }
            careerEmpty.Visible = careerRows.Count == 0;
            careerEmpty.Text = selected == null || selected.CareerDataLoaded ?
                L("현재 직업 없음", "No current career") : L("직업 정보 미확인", "Career information unavailable");
        }

        private int PositionCareers(int topY, int width)
        {
            careerTitle.SetBounds(0, topY, width, P(32));
            int y = topY + P(37);
            if (schoolRow != null) {
                schoolRow.SetBounds(0, y, width, schoolRow.RowHeight);
                schoolRow.PositionControls();
                y += schoolRow.Height + P(6);
            }
            if (careerRows.Count == 0) {
                careerEmpty.SetBounds(P(4), y, Math.Max(1, width - P(8)), P(29));
                return y + P(34);
            }
            foreach (var row in careerRows) {
                row.SetBounds(0, y, width, P(60));
                row.PositionControls();
                y += row.Height + P(5);
            }
            return y;
        }

        private void RefreshCareers()
        {
            int y = -detailViewport.AutoScrollPosition.Y;
            FillCareerRows();
            RefreshCareerRankControl(false);
            LayoutCareerDetails();
            detailViewport.AutoScrollPosition = new Point(0, y);
            RefreshApply();
        }

        private void RemoveCareer(SimSkillsCareer job)
        {
            if (selected == null || !selected.Careers.Contains(job) || !job.CanEdit) return;
            if (!job.OriginalLevel.HasValue) selected.Careers.Remove(job);
            else job.Level = null;
            RefreshCareers();
        }

        private void RestoreCareer(SimSkillsCareer job)
        {
            if (selected == null || !selected.Careers.Contains(job) || !job.OriginalLevel.HasValue) return;
            if (!job.Level.HasValue && job.IsOccupation)
                selected.Careers.RemoveAll(item => item.IsOccupation && !item.OriginalLevel.HasValue && item.Level.HasValue);
            job.TrackId = job.OriginalTrackId;
            job.Level = job.OriginalLevel;
            RefreshCareers();
        }

        private sealed class CareerGroup
        {
            internal CareerChoice[] Levels;
            internal string SearchText;
            public override string ToString()
            {
                var choice = Levels[0];
                string kind = choice.Category == "AdultPartTime" || choice.Category == "TeenPartTime" ?
                    L("아르바이트", "Part-time") : choice.Category == "TeenSideHustle" ?
                    L("부업", "Side hustle") : choice.CanFollow ? L("현장 직업", "Active career") : null;
                return kind == null ? CareerName(choice) : CareerName(choice) + "　· " + kind;
            }
        }

        private bool StageCareerChoice(SimSkillsMember member, SimSkillsCareer existing, CareerChoice choice)
        {
            var job = existing ?? member.Careers.FirstOrDefault(item => item.CareerId == choice.CareerId);
            if (job != null && !job.CanEdit) return false;
            if (existing == null) {
                var others = member.Careers.Where(item => item.IsOccupation && item.Level.HasValue && item.CareerId != choice.CareerId).ToArray();
                if (others.Any(item => !item.CanEdit)) {
                    MessageBox.Show(this, L("현재 직업에 추가로 보존해야 하는 기록이 있어 다른 직업으로 바꿀 수 없습니다.",
                        "The current job has records that prevent changing to another career."), L("직업 설정", "Set career"));
                    return false;
                }
                if (others.Length != 0 && MessageBox.Show(this,
                    L("현재 직업을 종료하고 선택한 직업으로 변경할까요?", "End the current career and switch to the selected career?"),
                    L("직업 설정", "Set career"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                foreach (var old in others) {
                    if (old.OriginalLevel.HasValue) old.Level = null;
                    else member.Careers.Remove(old);
                }
            }
            if (job == null) {
                job = new SimSkillsCareer { CareerId = choice.CareerId, CanEdit = true, IsOccupation = true };
                member.Careers.Add(job);
            }
            job.TrackId = choice.TrackId;
            job.Level = choice.UserLevel;
            return true;
        }

        private sealed class CareerRow : Panel
        {
            private readonly SimSkillsWorkspace owner;
            private readonly Label name, status;
            private readonly RelationshipChip edit, remove, undo;
            private readonly bool showEdit, showRemove, showUndo;
            internal CareerRow(SimSkillsWorkspace owner, SimSkillsCareer job)
            {
                this.owner = owner;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                CareerChoice choice = null;
                bool known = job.Level.HasValue && CareerCatalog.TryGet(job.CareerId, job.TrackId, job.Level.Value, out choice);
                name = Caption(known ? CareerName(choice) : job.OriginalName ?? String.Format(L("직업 {0}", "Career {0}"), job.CareerId));
                name.Font = MapStyle.Button; name.ForeColor = MapStyle.Ink;
                status = Caption(!job.Level.HasValue ? L("종료 예정", "Scheduled to end") :
                    known ? RankName(choice) : String.Format(L("레벨 {0}", "Level {0}"), job.Level));
                if (owner.selected.School != null && owner.selected.School.Changed &&
                    owner.selected.School.Value == true && SimSchoolCatalog.IsSchoolClub(job.CareerId))
                    status.Text = L("자퇴와 함께 종료 예정", "Ends with high school dropout");
                if (job.Changed && job.Level.HasValue)
                    status.Text = (job.OriginalLevel.HasValue ? String.Format(L("기존 레벨 {0} → ", "Level {0} → "), job.OriginalLevel)
                        : L("추가 예정 · ", "Planned · ")) + status.Text;
                edit = new RelationshipChip(L("편집", "Edit")) { Name = "EditSimCareer" };
                remove = new RelationshipChip("×") { AccessibleName = L("직업 종료", "End career"), Name = "RemoveSimCareer" };
                undo = new RelationshipChip("↶") { AccessibleName = L("직업 변경 되돌리기", "Undo career change"), Name = "RestoreSimCareer" };
                edit.Visible = showEdit = job.CanEdit && job.Level.HasValue && owner.selected.CareerChoices.Any(item => item.CareerId == job.CareerId);
                remove.Visible = showRemove = job.CanEdit && job.Level.HasValue;
                undo.Visible = showUndo = job.Changed && job.OriginalLevel.HasValue;
                edit.Click += (sender, args) => owner.SelectCareerForEditing(job);
                remove.Click += (sender, args) => owner.RemoveCareer(job);
                undo.Click += (sender, args) => owner.RestoreCareer(job);
                owner.tips.SetToolTip(name, job.BlockReason ?? name.Text);
                owner.tips.SetToolTip(status, status.Text);
                owner.tips.SetToolTip(remove, remove.AccessibleName);
                owner.tips.SetToolTip(undo, undo.AccessibleName);
                Controls.AddRange(new Control[] { name, status, edit, remove, undo });
            }
            internal void PositionControls()
            {
                int edge = Width - owner.P(8), size = owner.P(28);
                foreach (var chip in new[] { remove, undo, edit }) {
                    if (chip == edit && !showEdit || chip == remove && !showRemove || chip == undo && !showUndo) continue;
                    int width = chip == edit ? owner.P(53) : size;
                    edge -= width; chip.SetBounds(edge, (Height - size) / 2, width, size); edge -= owner.P(5);
                }
                int labelWidth = Math.Max(1, edge - owner.P(8));
                name.SetBounds(owner.P(9), owner.P(3), labelWidth, owner.P(26));
                status.SetBounds(owner.P(9), owner.P(29), labelWidth, owner.P(25));
            }
            internal void ReleaseTips()
            {
                foreach (var control in new Control[] { name, status, remove, undo }) owner.tips.SetToolTip(control, null);
            }
        }
    }
}
