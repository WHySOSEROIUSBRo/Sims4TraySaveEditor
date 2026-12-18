using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private readonly List<TraitTag> traitTags = new List<TraitTag>();
        private Label traitTitle;
        private RelationshipChip addTrait, jumpTraits;
        private ToolStripDropDown traitPicker;
        private string traitSearchText = String.Empty;

        private void FillTraitTags()
        {
            foreach (var tag in traitTags) { tag.ReleaseTips(); tag.Dispose(); }
            traitTags.Clear();
            if (traitTitle == null) {
                traitTitle = Caption(L("특성", "Traits"));
                traitTitle.Font = MapStyle.Button;
                addTrait = new RelationshipChip("＋") { Name = "AddSimTrait", AccessibleName = L("특성 추가", "Add trait") };
                addTrait.Click += (sender, args) => OpenTraitPicker();
                tips.SetToolTip(addTrait, addTrait.AccessibleName);
                jumpTraits = new RelationshipChip(L("특성", "Traits") + " ↓") {
                    Name = "JumpToSimTraits", AccessibleName = L("특성 목록으로 이동", "Jump to traits")
                };
                jumpTraits.Click += (sender, args) => {
                    detailViewport.AutoScrollPosition = new Point(0, Math.Max(0, traitTitle.Top - P(5)));
                    if (addTrait.Enabled) addTrait.Focus();
                };
                detailBody.Controls.AddRange(new Control[] { traitTitle, addTrait, jumpTraits });
            }
            addTrait.Enabled = selected != null && selected.TraitChoices.Count != 0;
            if (selected == null) return;
            foreach (var trait in selected.TraitItems.Where(item => item.Present || item.OriginalPresent)) {
                var tag = new TraitTag(this, trait);
                traitTags.Add(tag);
                detailBody.Controls.Add(tag);
            }
            if (traitTags.Count == 0) {
                var tag = new TraitTag(this, null);
                traitTags.Add(tag);
                detailBody.Controls.Add(tag);
            }
        }

        private int PositionTraits(int topY, int width)
        {
            int titleWidth = TextRenderer.MeasureText(traitTitle.Text, traitTitle.Font).Width + P(6);
            traitTitle.SetBounds(0, topY, titleWidth, P(30));
            addTrait.SetBounds(traitTitle.Right + P(6), topY + P(1), P(28), P(28));
            int x = 0, y = traitTitle.Bottom + P(4), height = P(29), gap = P(6);
            foreach (var tag in traitTags) {
                int span = Math.Min(width, tag.MeasureWidth());
                if (x > 0 && x + span > width) { x = 0; y += height + gap; }
                tag.SetBounds(x, y, Math.Max(1, span), height);
                x += span + gap;
            }
            return y + height + P(9);
        }

        private int PositionTraitJump(int right)
        {
            int width = TextRenderer.MeasureText(jumpTraits.Text, jumpTraits.Font).Width + P(22);
            jumpTraits.SetBounds(right - width, P(8), width, P(28));
            return jumpTraits.Left - P(8);
        }

        private void SetTraitPresence(SimSkillsTrait item, bool present)
        {
            if (selected == null || item.ManagedBySchool || item.Present == present || (!present && !item.CanRemove)) return;
            var scroll = detailViewport.AutoScrollPosition;
            item.Present = present;
            FillTraitTags();
            LayoutState();
            var replacement = traitTags.FirstOrDefault(tag => tag.HasActionFor(item));
            if (replacement != null) replacement.FocusAction();
            else if (addTrait.Enabled) addTrait.Focus();
            detailViewport.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
            RefreshApply();
        }

        private void OpenTraitPicker()
        {
            CloseTraitPicker();
            var member = selected;
            if (member == null) return;
            int width = Math.Min(P(445), Math.Max(P(290), detailViewport.Width - P(16)));
            var root = new TableLayoutPanel { Width = width, Height = P(360), Padding = new Padding(P(10)), BackColor = Color.White,
                ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, P(28)));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, P(33)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, P(50)));
            var title = Caption(L("특성 찾기", "Find a trait"));
            title.Dock = DockStyle.Fill;
            title.Font = MapStyle.Button;
            var search = NameBox(L("특성 이름 또는 ID 검색", "Search trait name or ID"));
            search.Name = "SearchSimTraits";
            search.MaxLength = 128;
            search.Text = traitSearchText;
            search.Dock = DockStyle.Fill;
            var filterRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Margin = Padding.Empty, Padding = Padding.Empty };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, P(111)));
            var categories = new ComboBox { Name = "FilterSimTraitCategory", Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList, Font = MapStyle.Body };
            categories.Items.AddRange(new object[] { L("전체", "All"),
                SimTraitCatalog.CategoryLabel(SimTraitCategory.Personality),
                SimTraitCatalog.CategoryLabel(SimTraitCategory.Reward),
                SimTraitCatalog.CategoryLabel(SimTraitCategory.Aspiration) });
            categories.SelectedIndex = 0;
            filterRow.Controls.Add(search, 0, 0);
            filterRow.Controls.Add(categories, 1, 0);
            var results = new ListBox { Name = "SimTraitSearchResults", Dock = DockStyle.Fill, IntegralHeight = false,
                Font = MapStyle.Body, ItemHeight = P(28), BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
                FormattingEnabled = true, AccessibleName = L("특성 검색 결과", "Trait search results") };
            var reason = Caption(String.Empty);
            reason.Dock = DockStyle.Fill;
            root.Controls.Add(title, 0, 0);
            root.Controls.Add(filterRow, 0, 1);
            root.Controls.Add(results, 0, 2);
            root.Controls.Add(reason, 0, 3);
            results.Format += (sender, args) => {
                var option = args.ListItem as SimSkillsTraitOption;
                if (option != null) args.Value = option.Name;
            };
            results.DrawItem += (sender, args) => {
                if (args.Index < 0 || args.Index >= results.Items.Count) return;
                var option = (SimSkillsTraitOption)results.Items[args.Index];
                bool active = (args.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(active ? Color.FromArgb(230, 238, 242) : Color.White))
                    args.Graphics.FillRectangle(fill, args.Bounds);
                var category = SimTraitCatalog.CategoryOf(option.Id);
                string label = category.HasValue ? SimTraitCatalog.CategoryLabel(category.Value) : String.Empty;
                int accessoryWidth = String.IsNullOrEmpty(label) ? 0 : TextRenderer.MeasureText(label, results.Font).Width + P(10);
                Rectangle nameBounds = Rectangle.Inflate(args.Bounds, -P(6), 0);
                nameBounds.Width = Math.Max(1, nameBounds.Width - accessoryWidth);
                TextRenderer.DrawText(args.Graphics, option.Name, results.Font, nameBounds,
                    option.CanAdd ? MapStyle.Ink : MapStyle.SoftInk, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (accessoryWidth > 0)
                    TextRenderer.DrawText(args.Graphics, label, results.Font,
                        new Rectangle(args.Bounds.Right - accessoryWidth, args.Bounds.Top, accessoryWidth - P(4), args.Bounds.Height),
                        MapStyle.SoftInk, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                args.DrawFocusRectangle();
            };

            Action refreshDetails = () => {
                var option = results.SelectedItem as SimSkillsTraitOption;
                reason.Text = option == null ? L("일치하는 특성이 없습니다.", "No matching traits.") : option.CanAdd ?
                    L("목록에서 클릭하거나 Enter를 눌러 추가합니다.", "Click a trait or press Enter to add it.") :
                    option.BlockReason ?? L("현재 심에게 추가할 수 없습니다.", "This trait cannot be added to this Sim.");
                reason.AccessibleDescription = reason.Text;
            };
            Action filter = () => {
                var present = new HashSet<ulong>(member.TraitItems.Where(item => item.Present).Select(item => item.Id));
                var words = search.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                var filtered = member.TraitChoices.Where(option => !present.Contains(option.Id) &&
                    (categories.SelectedIndex <= 0 || SimTraitCatalog.CategoryOf(option.Id) == (SimTraitCategory)(categories.SelectedIndex - 1)) &&
                    (!option.SearchOnly || words.Length != 0) && words.All(word =>
                    (option.Name ?? String.Empty).IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    (option.SearchText ?? String.Empty).IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    option.Id.ToString(CultureInfo.InvariantCulture).Contains(word)))
                    .OrderByDescending(option => option.CanAdd)
                    .ThenBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
                results.BeginUpdate();
                results.Items.Clear();
                results.Items.AddRange(filtered);
                if (filtered.Length > 0) results.SelectedIndex = 0;
                results.EndUpdate();
                title.Text = EditorLocale.Format("특성 찾기 · {0}개", "Find a trait · {0}", filtered.Length);
                refreshDetails();
            };
            Action choose = () => {
                var option = results.SelectedItem as SimSkillsTraitOption;
                if (selected != member || option == null || !option.CanAdd) return;
                var item = member.TraitItems.FirstOrDefault(current => current.Id == option.Id);
                if (item == null) {
                    item = new SimSkillsTrait { Id = option.Id, Name = option.Name, CanRemove = true };
                    member.TraitItems.Add(item);
                }
                CloseTraitPicker();
                SetTraitPresence(item, true);
            };
            search.TextChanged += (sender, args) => { traitSearchText = search.Text; filter(); };
            categories.SelectedIndexChanged += (sender, args) => filter();
            results.SelectedIndexChanged += (sender, args) => refreshDetails();
            results.MouseUp += (sender, args) => {
                if (args.Button == MouseButtons.Left && results.IndexFromPoint(args.Location) != ListBox.NoMatches) choose();
            };
            KeyEventHandler keys = (sender, args) => {
                if (args.KeyCode == Keys.Enter) choose();
                else if (args.KeyCode == Keys.Escape) CloseTraitPicker();
                else if (args.KeyCode == Keys.Down && sender == search && results.Items.Count > 0) results.Focus();
                else return;
                args.Handled = args.SuppressKeyPress = true;
            };
            search.KeyDown += keys;
            results.KeyDown += keys;

            var host = new ToolStripControlHost(root) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = root.Size };
            var drop = new ToolStripDropDown { Padding = Padding.Empty };
            drop.Items.Add(host);
            drop.Closed += (sender, args) => {
                if (traitPicker != drop) return;
                traitPicker = null;
                BeginInvoke(new Action(drop.Dispose));
                if (args.CloseReason == ToolStripDropDownCloseReason.Keyboard && addTrait.CanFocus) addTrait.Focus();
            };
            traitPicker = drop;
            filter();
            Rectangle screen = Screen.FromControl(addTrait).WorkingArea;
            Point position = addTrait.PointToScreen(new Point(0, addTrait.Height + P(4)));
            position.X = Math.Max(screen.Left, Math.Min(position.X, screen.Right - root.Width - P(4)));
            if (position.Y + root.Height + P(4) > screen.Bottom)
                position.Y = Math.Max(screen.Top, position.Y - addTrait.Height - root.Height - P(9));
            drop.Show(position);
            search.Focus();
        }

        private void CloseTraitPicker(bool deferDisposal = true)
        {
            var drop = traitPicker;
            traitPicker = null;
            if (drop == null) return;
            if (drop.Visible) drop.Close();
            if (deferDisposal && IsHandleCreated && !Disposing) BeginInvoke(new Action(drop.Dispose));
            else drop.Dispose();
        }

        private sealed class TraitTag : Panel
        {
            private readonly SimSkillsWorkspace owner;
            private readonly SimSkillsTrait item;
            private readonly RelationshipChip action;

            internal TraitTag(SimSkillsWorkspace owner, SimSkillsTrait item)
            {
                this.owner = owner;
                this.item = item;
                string status = item == null || item.Present == item.OriginalPresent ? String.Empty : item.Present ?
                    L(" · 추가 예정", " · Addition pending") : L(" · 삭제 예정", " · Removal pending");
                Text = item == null ? L("표시할 특성 없음", "No traits to show") :
                    (item.Present != item.OriginalPresent ? item.Present ? "+ " : "− " : String.Empty) + item.Name;
                AccessibleName = item == null ? Text : item.Name + status;
                Font = MapStyle.Body;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                string hint = item == null || String.IsNullOrWhiteSpace(item.BlockReason) ? AccessibleName :
                    AccessibleName + Environment.NewLine + item.BlockReason;
                owner.tips.SetToolTip(this, hint);
                AccessibleDescription = hint;
                if (item != null && !item.ManagedBySchool && (item.Present ? item.CanRemove : item.OriginalPresent)) {
                    action = new RelationshipChip(item.Present ? "×" : "↶") {
                        Name = item.Present ? "RemoveSimTrait" : "RestoreSimTrait",
                        AccessibleName = item.Name + " · " + (item.Present ? L("삭제", "Remove") : L("삭제 취소", "Undo removal"))
                    };
                    action.Click += (sender, args) => owner.SetTraitPresence(item, !item.Present);
                    Controls.Add(action);
                    owner.tips.SetToolTip(action, action.AccessibleName);
                }
            }

            internal int MeasureWidth() { return TextRenderer.MeasureText(Text, Font).Width + owner.P(action == null ? 19 : 45); }

            internal bool HasActionFor(SimSkillsTrait other) { return item == other && action != null; }

            internal void FocusAction() { action.Focus(); }

            internal void ReleaseTips()
            {
                owner.tips.SetToolTip(this, null);
                if (action != null) owner.tips.SetToolTip(action, null);
            }

            protected override void OnResize(EventArgs args)
            {
                base.OnResize(args);
                if (action == null) return;
                int side = owner.P(23);
                action.SetBounds(Width - side - owner.P(3), (Height - side) / 2, side, side);
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width < 4 || Height < 4) return;
                var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color face = item == null || item.Present == item.OriginalPresent ? Color.FromArgb(234, 239, 242) :
                    item.Present ? Color.FromArgb(226, 239, 241) : Color.FromArgb(247, 232, 234);
                using (var path = MapStyle.Round(bounds, Height / 2f))
                using (var fill = new SolidBrush(face)) args.Graphics.FillPath(fill, path);
                var text = new Rectangle(owner.P(8), 0, Math.Max(1, (action == null ? Width : action.Left) - owner.P(13)), Height);
                TextRenderer.DrawText(args.Graphics, Text, Font, text, MapStyle.SoftInk, TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }
}
