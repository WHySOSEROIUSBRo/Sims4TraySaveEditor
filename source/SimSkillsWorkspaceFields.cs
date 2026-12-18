using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private readonly List<SkillRow> skillRows = new List<SkillRow>();
        private readonly List<Control> stateRows = new List<Control>();

        private void FillSkills()
        {
            skills.SuspendLayout();
            skills.AutoScrollPosition = Point.Empty;
            foreach (var old in skillRows) { old.ReleaseTips(); old.Dispose(); }
            skillRows.Clear();
            if (selected != null) {
                foreach (var skill in selected.Skills.Where(skill => !(skill.IsNew && skill.Removed))
                    .OrderBy(skill => skill.Name, StringComparer.CurrentCultureIgnoreCase)) {
                    var row = new SkillRow(this, skill);
                    skillRows.Add(row);
                    skills.Controls.Add(row);
                }
            }
            skillEmpty.Visible = skillRows.Count == 0;
            skills.Visible = !skillEmpty.Visible;
            addSkill.Enabled = selected != null && selected.LearnableSkills.Length != 0;
            tips.SetToolTip(addSkill, addSkill.Enabled ? L("이 심에게 새 기술을 가르칩니다.", "Teach this Sim a new skill.") :
                L("현재 심에게 새로 추가할 수 있는 기술이 없습니다.", "This Sim has no available skills to add."));
            skills.ResumeLayout();
        }

        private void LayoutSkills()
        {
            int rowHeight = P(57), rowGap = P(6);
            int bodyHeight = (rowHeight + rowGap) * skillRows.Count;
            int available = Math.Max(1, skills.Width - (bodyHeight > skills.Height ? MapStyle.VerticalScrollWidth(skills) + P(4) : 0));
            int start = skills.AutoScrollPosition.Y;
            for (int index = 0; index < skillRows.Count; index++)
                skillRows[index].SetBounds(0, start + index * (rowHeight + rowGap), available, rowHeight);
            skills.AutoScrollMinSize = new Size(0, bodyHeight);
        }

        private void FillState()
        {
            detailViewport.AutoScrollPosition = Point.Empty;
            foreach (var old in stateRows) {
                var state = old as StateRow;
                if (state != null) state.ReleaseTips();
                old.Dispose();
            }
            stateRows.Clear();
            FillTraitTags();
            if (selected == null) return;
            var sections = selected.State.GroupBy(field => String.IsNullOrWhiteSpace(field.Group) ? L("상태", "State") : field.Group)
                .OrderBy(section => section.Any(field => field.Key == "life-stage") ? 0 : section.Any(field => field.IsMotive) ? 1 : 2);
            foreach (var section in sections) {
                var heading = Caption(section.Key);
                heading.Font = MapStyle.Button;
                heading.ForeColor = MapStyle.Ink;
                detailBody.Controls.Add(heading);
                stateRows.Add(heading);
                foreach (var field in section) {
                    var row = new StateRow(this, field);
                    detailBody.Controls.Add(row);
                    stateRows.Add(row);
                }
            }
        }

        private void LayoutState()
        {
            if (detailViewport.Width < P(104)) return;
            int width = detailViewport.Width;
            int height = PositionState(width);
            if (height > detailViewport.Height) {
                width = Math.Max(1, width - MapStyle.VerticalScrollWidth(detailViewport) - P(4));
                height = PositionState(width);
            }
            detailBody.Size = new Size(width, height);
            detailViewport.AutoScrollMinSize = new Size(0, height);
        }

        private int PositionState(int width)
        {
            int portraitWidth = Math.Min(P(215), width * 32 / 100);
            int portraitHeight = Math.Min(P(153), portraitWidth * 6 / 5);
            int gap = P(10);
            int detailsLeft = portraitWidth + P(16), detailsWidth = Math.Max(1, width - detailsLeft);
            int nameRight = PositionTraitJump(width);
            identity.SetBounds(0, P(3), Math.Max(1, nameRight), P(38));
            speciesAge.SetBounds(0, identity.Bottom, width, P(28));
            portrait.SetBounds(0, speciesAge.Bottom + P(5), portraitWidth, portraitHeight);
            int y = portrait.Top, x = detailsLeft, rowWidth = detailsWidth, motiveTop = 0, motiveCount = 0;
            var motives = stateRows.OfType<StateRow>().Where(row => row.IsMotive).ToArray();
            int rowCount = (motives.Length + 1) / 2;
            foreach (var row in stateRows) {
                var item = row as StateRow;
                if (item != null && item.IsMotive) {
                    if (motiveCount == 0) motiveTop = y;
                    int col = motiveCount / rowCount, rowIndex = motiveCount % rowCount;
                    int columnWidth = (width - gap) / 2;
                    int motiveX = col == 0 ? 0 : columnWidth + gap;
                    int motiveHeight = P(58);
                    row.SetBounds(motiveX, motiveTop + rowIndex * (motiveHeight + P(5)),
                        col == 0 ? columnWidth : width - motiveX, motiveHeight);
                    item.PositionControls();
                    motiveCount++;
                    if (motiveCount == motives.Length) y = motiveTop + rowCount * (motiveHeight + P(5));
                    continue;
                }
                if (item == null && row.Text == L("욕구", "Needs")) {
                    y = Math.Max(y, portrait.Bottom + P(7));
                    x = 0;
                    rowWidth = width;
                }
                int height = item == null ? P(25) : P(36);
                row.SetBounds(x, y, rowWidth, height);
                if (item != null) item.PositionControls();
                y += height + P(4);
            }
            return PositionTraits(Math.Max(y, portrait.Bottom) + P(8), width);
        }

        private sealed class SkillRow : Panel
        {
            private readonly SimSkillsWorkspace owner;
            private readonly SimSkillsSkill skill;
            private readonly Label name, hint;
            private readonly ComboBox level;
            private readonly RelationshipChip remove, revert;
            private bool synchronizing;

            internal SkillRow(SimSkillsWorkspace owner, SimSkillsSkill skill)
            {
                this.owner = owner;
                this.skill = skill;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                name = Caption(skill.Name);
                name.Font = MapStyle.Button;
                name.ForeColor = MapStyle.Ink;
                hint = Caption(String.Empty);
                level = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                    Font = MapStyle.Body, BackColor = Color.White, ForeColor = MapStyle.Ink,
                    AccessibleName = skill.Name + " · " + L("레벨 선택", "Choose level") };
                if (skill.CanEdit && skill.Maximum.HasValue) {
                    int start = skill.OriginalLevel == 0 || skill.Level == 0 ? 0 : 1;
                    for (int number = start; number <= skill.Maximum.Value; number++) level.Items.Add(number);
                }
                level.SelectedIndexChanged += (sender, args) => {
                    if (synchronizing || !(level.SelectedItem is int)) return;
                    skill.Level = (int)level.SelectedItem;
                    UpdateVisuals();
                };
                remove = new RelationshipChip("×");
                remove.Click += (sender, args) => {
                    skill.Removed = !skill.Removed;
                    if (skill.IsNew) owner.RefreshSkillList(); else UpdateVisuals();
                };
                revert = new RelationshipChip("↶") { AccessibleName = skill.Name + " · " + L("이전 레벨로", "Restore original level") };
                revert.Click += (sender, args) => { skill.Level = skill.OriginalLevel; UpdateVisuals(); };
                Controls.AddRange(new Control[] { name, hint, level, remove, revert });
                owner.tips.SetToolTip(name, skill.Name);
                owner.tips.SetToolTip(revert, revert.AccessibleName);
                UpdateVisuals();
            }

            private void UpdateVisuals()
            {
                synchronizing = true;
                level.SelectedItem = skill.Level.HasValue ? (object)skill.Level.Value : null;
                synchronizing = false;
                bool changed = skill.OriginalLevel.HasValue && skill.Level.HasValue && skill.OriginalLevel != skill.Level;
                name.ForeColor = skill.Removed ? MapStyle.SoftInk : MapStyle.Ink;
                hint.Text = skill.IsNew ? String.Format(L("추가 · 레벨 {0}", "New · Level {0}"), skill.Level) :
                    skill.Removed ? L("삭제 예정", "Will be removed") : changed ?
                    String.Format(L("레벨 {0} → {1}", "Level {0} → {1}"), skill.OriginalLevel, skill.Level) :
                    skill.Level.HasValue ? String.Format(L("레벨 {0}", "Level {0}"), skill.Level) : L("레벨 미확인", "Level unverified");
                level.Visible = skill.CanEdit && !skill.Removed;
                remove.Visible = skill.CanEdit || skill.IsNew || skill.Removed;
                remove.Text = skill.Removed ? "↶" : "×";
                remove.AccessibleName = skill.Name + " · " + (skill.IsNew ? L("추가 취소", "Undo addition") :
                    skill.Removed ? L("삭제 취소", "Undo removal") : L("기술 삭제", "Remove skill"));
                owner.tips.SetToolTip(remove, remove.AccessibleName);
                revert.Visible = skill.CanEdit && !skill.Removed && changed;
                Arrange();
                Invalidate();
                owner.RefreshApply();
            }

            protected override void OnResize(EventArgs args)
            {
                base.OnResize(args);
                if (name != null) Arrange();
            }

            private void Arrange()
            {
                int pad = owner.P(9), gap = owner.P(5), chip = owner.P(27);
                int x = Width - pad;
                if (skill.CanEdit || skill.IsNew || skill.Removed) {
                    x -= chip;
                    remove.SetBounds(x, (Height - chip) / 2, chip, chip);
                    x -= gap;
                }
                if (skill.CanEdit && !skill.IsNew && !skill.Removed && skill.Level != skill.OriginalLevel) {
                    x -= chip;
                    revert.SetBounds(x, (Height - chip) / 2, chip, chip);
                    x -= gap;
                }
                if (skill.CanEdit && !skill.Removed) {
                    int levelWidth = owner.P(52);
                    x -= levelWidth;
                    level.SetBounds(x, (Height - level.PreferredHeight) / 2, levelWidth, level.PreferredHeight);
                    x -= gap;
                }
                int textWidth = Math.Max(1, x - pad);
                name.SetBounds(pad, owner.P(3), textWidth, owner.P(26));
                hint.SetBounds(pad, name.Bottom, textWidth, owner.P(23));
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                base.OnPaint(args);
                if (Width < 4 || Height < 4) return;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.FillTile(args.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), owner.P(12), false);
            }

            internal void ReleaseTips()
            {
                owner.tips.SetToolTip(name, null);
                owner.tips.SetToolTip(remove, null);
                owner.tips.SetToolTip(revert, null);
            }
        }

    }
}
