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
        private RelationshipChip addSkill;
        private ToolStripDropDown skillPicker;

        private sealed class LearnableSkill
        {
            internal ulong Id;
            internal string Name, SearchText;
            public override string ToString() { return Name; }
        }

        private void OpenSkillPicker()
        {
            CloseSkillPicker();
            var member = selected;
            if (member == null || !addSkill.Enabled) return;
            var available = member.LearnableSkills.Select(id => {
                string korean, english;
                SkillCatalog.TryGetName(id, false, out korean);
                SkillCatalog.TryGetName(id, true, out english);
                return new LearnableSkill { Id = id, Name = EditorLabels.Skill(id),
                    SearchText = String.Join(" ", korean, english, id.ToString(CultureInfo.InvariantCulture)) };
            }).OrderBy(skill => skill.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var panel = new TableLayoutPanel { Width = Math.Max(P(282), Math.Min(P(390), left.Width)),
                Height = P(288), ColumnCount = 1, RowCount = 4, BackColor = Color.White, Padding = new Padding(P(10)) };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, P(28)));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, P(33)));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, P(39)));
            var title = Caption(L("기술 찾기", "Find a skill"));
            title.Dock = DockStyle.Fill;
            title.Font = MapStyle.Button;
            var search = NameBox(L("기술 이름 또는 ID 검색", "Search by skill name or ID"));
            search.Name = "SearchSimSkills";
            search.Dock = DockStyle.Fill;
            var results = new ListBox { Name = "SimSkillSearchResults", Dock = DockStyle.Fill, IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.None, Font = MapStyle.Body, ItemHeight = P(28),
                AccessibleName = L("기술 검색 결과", "Skill search results") };
            var footerRow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            var learn = new RelationshipChip(L("추가", "Add")) { Name = "ConfirmSimSkill", Width = P(69), Height = P(30) };
            var closePicker = new RelationshipChip(L("닫기", "Close")) { Name = "CloseSimSkillPicker", Width = P(53), Height = P(30) };
            closePicker.Click += (sender, args) => CloseSkillPicker();
            var level = new ComboBox { Name = "ChooseNewSkillLevel", Width = P(58), DropDownStyle = ComboBoxStyle.DropDownList,
                Font = MapStyle.Body, AccessibleName = L("추가할 기술 레벨", "Level for new skill") };
            var caption = Caption(L("레벨", "Level"));
            caption.AutoSize = true;
            caption.Margin = new Padding(P(2), P(7), P(2), 0);
            footerRow.Controls.AddRange(new Control[] { learn, level, caption, closePicker });
            panel.Controls.Add(title, 0, 0);
            panel.Controls.Add(search, 0, 1);
            panel.Controls.Add(results, 0, 2);
            panel.Controls.Add(footerRow, 0, 3);

            results.DrawItem += (sender, args) => {
                if (args.Index < 0) return;
                bool active = (args.State & DrawItemState.Selected) != 0;
                using (var background = new SolidBrush(active ? Color.FromArgb(227, 240, 242) : Color.White))
                    args.Graphics.FillRectangle(background, args.Bounds);
                TextRenderer.DrawText(args.Graphics, results.Items[args.Index].ToString(), results.Font,
                    Rectangle.Inflate(args.Bounds, -P(6), 0), MapStyle.Ink, TextFormatFlags.SingleLine |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                args.DrawFocusRectangle();
            };
            Action chooseLevels = () => {
                int previous = level.SelectedItem is int ? (int)level.SelectedItem : 1;
                level.Items.Clear();
                var option = results.SelectedItem as LearnableSkill;
                int current, max = 0;
                learn.Enabled = level.Enabled = option != null && SkillCatalog.TryGetLevel(option.Id, 0, out current, out max);
                if (!level.Enabled) return;
                for (int count = 1; count <= max; count++) level.Items.Add(count);
                level.SelectedItem = Math.Min(previous, max);
            };
            Action filter = () => {
                string[] words = search.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var known = new HashSet<ulong>(member.Skills.Where(skill => !skill.IsNew || !skill.Removed).Select(skill => skill.Id));
                var matches = available.Where(option => !known.Contains(option.Id) && words.All(word =>
                    option.SearchText.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToArray();
                results.BeginUpdate();
                results.Items.Clear();
                results.Items.AddRange(matches);
                if (matches.Length > 0) results.SelectedIndex = 0;
                results.EndUpdate();
                title.Text = matches.Length > 0 ? L("기술 찾기", "Find a skill") : L("추가할 기술 없음", "No skills to add");
                chooseLevels();
            };
            Action choose = () => {
                var option = results.SelectedItem as LearnableSkill;
                if (selected != member || option == null || !(level.SelectedItem is int)) return;
                int current, max;
                if (!SkillCatalog.TryGetLevel(option.Id, 0, out current, out max)) return;
                var skill = member.Skills.FirstOrDefault(item => item.Id == option.Id);
                if (skill == null) {
                    skill = new SimSkillsSkill { Id = option.Id, Name = option.Name, IsNew = true, Maximum = max };
                    member.Skills.Add(skill);
                }
                skill.Level = (int)level.SelectedItem;
                skill.Removed = false;
                RefreshSkillList();
                filter();
            };
            search.TextChanged += (sender, args) => filter();
            results.SelectedIndexChanged += (sender, args) => chooseLevels();
            results.DoubleClick += (sender, args) => choose();
            learn.Click += (sender, args) => choose();
            KeyEventHandler keys = (sender, args) => {
                if (args.KeyCode == Keys.Enter) choose();
                else if (args.KeyCode == Keys.Escape) CloseSkillPicker();
                else if (args.KeyCode == Keys.Down && sender == search && results.Items.Count != 0) results.Focus();
                else return;
                args.Handled = args.SuppressKeyPress = true;
            };
            search.KeyDown += keys;
            results.KeyDown += keys;
            level.KeyDown += keys;

            var host = new ToolStripControlHost(panel) { AutoSize = false, Size = panel.Size, Margin = Padding.Empty };
            var dropdown = new ToolStripDropDown { Padding = Padding.Empty };
            dropdown.Items.Add(host);
            dropdown.Closed += (sender, args) => {
                if (skillPicker != dropdown) return;
                skillPicker = null;
                BeginInvoke(new Action(dropdown.Dispose));
            };
            skillPicker = dropdown;
            filter();
            Rectangle screen = Screen.FromControl(addSkill).WorkingArea;
            Point position = addSkill.PointToScreen(new Point(0, addSkill.Height + P(4)));
            position.X = Math.Max(screen.Left, Math.Min(position.X, screen.Right - panel.Width - P(4)));
            if (position.Y + panel.Height + P(4) > screen.Bottom)
                position.Y = Math.Max(screen.Top, position.Y - addSkill.Height - panel.Height - P(9));
            dropdown.Show(position);
            search.Focus();
        }

        private void RefreshSkillList()
        {
            int offset = -skills.AutoScrollPosition.Y;
            FillSkills();
            LayoutSkills();
            skills.AutoScrollPosition = new Point(0, offset);
            RefreshApply();
        }

        private void CloseSkillPicker(bool deferDisposal = true)
        {
            var dropdown = skillPicker;
            skillPicker = null;
            if (dropdown == null) return;
            if (dropdown.Visible) dropdown.Close();
            if (deferDisposal && IsHandleCreated && !Disposing) BeginInvoke(new Action(dropdown.Dispose));
            else dropdown.Dispose();
        }
    }
}
