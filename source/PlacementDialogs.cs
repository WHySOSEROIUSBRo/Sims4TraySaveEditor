using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal class PlacementDialog : Form
    {
        protected static readonly Color Ink = MapStyle.Ink;
        protected static readonly Color Muted = MapStyle.SoftInk;
        protected static readonly Color Accent = Color.FromArgb(10, 104, 84);
        protected static Font Normal { get { return MapStyle.Body; } }
        protected static Font TitleFont { get { return MapStyle.Heading; } }

        protected PlacementDialog(string title, int width, int height)
        {
            Text = title;
            Size = new Size(width, height);
            MinimumSize = new Size(width - 30, height - 30);
            Font = Normal;
            ForeColor = Ink;
            BackColor = Color.FromArgb(248, 251, 246);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
        }

        protected static Label Caption(string text, bool title = false)
        {
            return new Label {
                Text = text, AutoEllipsis = true, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, Font = title ? TitleFont : Normal,
                ForeColor = title ? Ink : Muted, Margin = Padding.Empty
            };
        }

        protected static Button ActionButton(string text, int width, bool primary = false)
        {
            var button = new Button {
                Text = text, Width = width, Height = 35, Margin = new Padding(6, 5, 0, 0),
                BackColor = primary ? Accent : Color.FromArgb(222, 238, 228),
                ForeColor = primary ? Color.White : Ink, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        protected TableLayoutPanel LayoutRows(params float[] height)
        {
            var table = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = height.Length,
                Padding = new Padding(16, 10, 16, 11)
            };
            foreach (float row in height)
                table.RowStyles.Add(row == 0f ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, row));
            Controls.Add(table);
            return table;
        }

        protected static FlowLayoutPanel Footer(params Control[] items)
        {
            var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false, Margin = Padding.Empty };
            foreach (Control button in items) panel.Controls.Add(button);
            return panel;
        }

        protected static DataGridView Grid(params string[] columns)
        {
            var grid = new DataGridView {
                BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill, ReadOnly = true, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 29, GridColor = Color.FromArgb(239, 244, 237)
            };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(231, 242, 235);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 239, 230);
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 0, 0);
            grid.RowTemplate.Height = 29;
            for (int i = 0; i < columns.Length; i++)
                grid.Columns.Add(new DataGridViewTextBoxColumn {
                    Name = "column" + i, HeaderText = columns[i],
                    FillWeight = i == 0 ? 50 : 25, SortMode = DataGridViewColumnSortMode.NotSortable
                });
            return grid;
        }
    }

    internal sealed class LotListForm : PlacementDialog
    {
        private readonly DataGridView grid = Grid(EditorLocale.Text("부지", "Lot"), EditorLocale.Text("지역", "World"),
            EditorLocale.Text("상태", "Status"));
        internal LotEntry SelectedLot { get; private set; }

        internal LotListForm(string world, List<LotEntry> lots, IEnumerable<Placement> queue,
            Func<LotEntry, bool> canReceive = null, bool building = false)
            : base(building ? EditorLocale.Text("호실 선택", "Select unit") : EditorLocale.Text("부지 목록", "Lot list"), 650, 490)
        {
            if (canReceive == null) canReceive = PlacementRules.CanAssign;
            var body = LayoutRows(35, 0, 47);
            var planned = new HashSet<ulong>(queue.Select(item => item.ZoneId));
            string countLabel = building
                ? EditorLocale.Format("{0} · 전체 {1}호실 · 입주 가능 {2}호실", "{0} · {1} units · {2} available",
                    world, lots.Count, lots.Count(lot => canReceive(lot) && !planned.Contains(lot.ZoneId)))
                : EditorLocale.Format("{0} · 부지 {1}", lots.Count == 1 ? "{0} · {1} lot" : "{0} · {1} lots",
                    EditorLocale.World(world), lots.Count);
            body.Controls.Add(Caption(countLabel, true), 0, 0);
            if (building) {
                grid.Columns[0].FillWeight = 46;
                grid.Columns[1].FillWeight = 20;
                grid.Columns[2].FillWeight = 34;
            }
            foreach (LotEntry lot in lots.OrderBy(EditorLocale.Lot, StringComparer.CurrentCultureIgnoreCase))
            {
                string state = planned.Contains(lot.ZoneId) ? EditorLocale.Text("배치 예정", "Planned") :
                    canReceive(lot) && lot.Status == "occupied" ? EditorLocale.Text("퇴거 예정 · 입주 가능", "Move-out queued · Available") :
                    canReceive(lot) ? (lot.IsPlex ? EditorLocale.Text("빈 세대 · 입주 가능", "Vacant unit · Available") :
                        EditorLocale.Text("빈 주거", "Vacant residence")) :
                    lot.Status == "occupied" ? EditorLocale.Text("거주 중", "Occupied") :
                    lot.Status == "free" && lot.IsPlex && lot.VenueId == 28614UL ? EditorLocale.Text("빈 세대 · 입주 지원 안 됨", "Vacant unit · Unsupported") :
                    lot.Status == "conflict" ? EditorLocale.Text("기록 불일치", "Conflicting records") :
                    lot.Status == "unknown" ? EditorLocale.Text("확인 필요", "Needs review") : EditorLocale.Text("기타 부지", "Other lot");
                int row = grid.Rows.Add(EditorLocale.Lot(lot), EditorLocale.World(lot.WorldName), state);
                grid.Rows[row].Tag = lot;
            }
            body.Controls.Add(grid, 0, 1);
            var open = ActionButton(EditorLocale.Text("부지 선택", "Select lot"), 114, true);
            var close = ActionButton(EditorLocale.Text("닫기", "Close"), 80);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            AcceptButton = open;
            open.Click += (sender, args) => Choose();
            grid.CellDoubleClick += (sender, args) => { if (args.RowIndex >= 0) Choose(); };
            body.Controls.Add(Footer(open, close), 0, 2);
        }

        private void Choose()
        {
            if (grid.CurrentRow == null) return;
            SelectedLot = grid.CurrentRow.Tag as LotEntry;
            if (SelectedLot == null) return;
            DialogResult = DialogResult.OK;
        }
    }

    internal sealed class PickHouseholdForm : PlacementDialog
    {
        private readonly List<TrayFamily> all;
        private readonly DataGridView grid = Grid(EditorLocale.Text("가족", "Household"), EditorLocale.Text("구성원", "Members"),
            EditorLocale.Text("심", "Sims"));
        private readonly TextBox search = new TextBox();
        private readonly TextBox name = new TextBox();
        private readonly TextBox funds = new TextBox();
        private readonly Label message = Caption("");
        internal TrayFamily SelectedFamily { get; private set; }
        internal string FamilyName { get; private set; }
        internal ulong? Funds { get; private set; }

        internal PickHouseholdForm(LotEntry lot, List<TrayFamily> candidates, bool confirmedSelection = false)
            : base(EditorLocale.Text("부지에 가족 배치", "Place household on lot"), 690, confirmedSelection ? 295 : 508)
        {
            all = candidates;
            var body = LayoutRows(33, 25, confirmedSelection ? 31 : 38, 0, 38, 28, 47);
            body.Controls.Add(Caption(EditorLocale.Lot(lot), true), 0, 0);
            body.Controls.Add(Caption(EditorLocale.World(lot.WorldName) + " · " + EditorLocale.Text("빈 주거 부지", "Vacant residential lot")), 0, 1);

            var filter = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill };
            filter.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 53));
            filter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            filter.Controls.Add(Caption(EditorLocale.Text("검색", "Search")), 0, 0);
            search.Dock = DockStyle.Fill;
            search.Margin = new Padding(0, 4, 0, 3);
            search.AccessibleName = EditorLocale.Text("가족이나 구성원 검색", "Search households or members");
            filter.Controls.Add(search, 1, 0);
            if (!confirmedSelection) body.Controls.Add(filter, 0, 2);
            else body.Controls.Add(Caption(candidates[0].Name, true), 0, 2);
            grid.Columns[0].FillWeight = 37;
            grid.Columns[1].FillWeight = 49;
            grid.Columns[2].FillWeight = 14;
            if (!confirmedSelection) body.Controls.Add(grid, 0, 3);
            else SelectedFamily = candidates[0];
            search.TextChanged += (sender, args) => Fill();
            grid.CellDoubleClick += (sender, args) => { if (args.RowIndex >= 0) Accept(); };

            var fields = new TableLayoutPanel { ColumnCount = 4, Dock = DockStyle.Fill };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 56));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
            fields.Controls.Add(Caption(EditorLocale.Text("가족명", "Name")), 0, 0);
            fields.Controls.Add(Caption(EditorLocale.Text("자금", "Funds")), 2, 0);
            name.Dock = funds.Dock = DockStyle.Fill;
            name.AccessibleName = EditorLocale.Text("가족명", "Household name");
            funds.AccessibleName = EditorLocale.Text("가족 자금", "Household funds");
            name.Margin = new Padding(0, 4, 10, 2);
            funds.Margin = new Padding(0, 4, 0, 2);
            fields.Controls.Add(name, 1, 0);
            fields.Controls.Add(funds, 3, 0);
            body.Controls.Add(fields, 0, 4);
            message.Text = EditorLocale.Text("가족명과 자금은 변경할 때만 입력하세요.", "Enter a household name or funds only if you want to change them.");
            body.Controls.Add(message, 0, 5);
            var select = ActionButton(EditorLocale.Text("배치표에 추가", "Add to plan"), 123, true);
            var close = ActionButton(EditorLocale.Text("취소", "Cancel"), 80);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            AcceptButton = select;
            select.Click += (sender, args) => Accept();
            body.Controls.Add(Footer(select, close), 0, 6);
            if (!confirmedSelection) Fill();
        }

        private void Fill()
        {
            string term = search.Text.Trim();
            grid.Rows.Clear();
            foreach (TrayFamily family in all.Where(item => term.Length == 0 ||
                item.Name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                item.Members.Any(sim => sim.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0))
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int row = grid.Rows.Add(family.Name, String.Join(" · ", family.Members), family.Members.Count);
                grid.Rows[row].Tag = family;
                string file = EditorLocale.Format("Tray 파일 {0}", "Tray file {0}", family.FileName);
                grid.Rows[row].Cells[0].ToolTipText = String.IsNullOrWhiteSpace(family.SourceGroup) ? file :
                    family.SourceGroup + Environment.NewLine + file;
            }
        }

        private void Accept()
        {
            if (SelectedFamily == null && grid.CurrentRow == null) { message.Text = EditorLocale.Text("배치할 가족을 선택하세요.", "Select a household to place."); return; }
            string requested = funds.Text.Trim();
            ulong amount;
            if (requested.Length > 0 && !UInt64.TryParse(requested, NumberStyles.None, CultureInfo.InvariantCulture, out amount))
            {
                message.Text = EditorLocale.Text("자금은 0 이상의 숫자로 입력하세요.", "Enter a whole number of 0 or more for funds.");
                return;
            }
            if (grid.CurrentRow != null) SelectedFamily = grid.CurrentRow.Tag as TrayFamily;
            if (SelectedFamily == null) return;
            FamilyName = name.Text;
            Funds = requested.Length == 0 ? (ulong?)null : UInt64.Parse(requested, CultureInfo.InvariantCulture);
            DialogResult = DialogResult.OK;
        }
    }

    internal sealed class QuickCountForm : PlacementDialog
    {
        private readonly NumericUpDown count = new NumericUpDown();
        internal int SelectedCount { get { return Decimal.ToInt32(count.Value); } }

        internal QuickCountForm(string world, int capacity, int skipped = 0)
            : base(EditorLocale.Text("빠른 마을 편집", "Quick world edit"), 520, skipped > 0 ? 264 : 222)
        {
            var body = LayoutRows(37, 29, skipped > 0 ? 32 : 0, 36, 47);
            body.Controls.Add(Caption(EditorLocale.World(world), true), 0, 0);
            body.Controls.Add(Caption(EditorLocale.Text("라이브러리 가족을 이 지역의 빈 주거 부지에 무작위로 배정합니다.",
                "Randomly assign library households to vacant homes in this world.")), 0, 1);
            if (skipped > 0) body.Controls.Add(Caption(EditorLocale.Format("지원 범위나 외부 관계 때문에 {0}가구를 제외했습니다.",
                "Excluded {0} households with unsupported data or unresolved external ties.", skipped)), 0, 2);
            var row = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
            row.Controls.Add(Caption(EditorLocale.Format("배치할 가족 수  ·  최대 {0}", "Households to place · Up to {0}", capacity)), 0, 0);
            count.Minimum = 1;
            count.Maximum = capacity;
            count.Value = capacity;
            count.Dock = DockStyle.Fill;
            count.Margin = new Padding(0, 5, 0, 0);
            row.Controls.Add(count, 1, 0);
            body.Controls.Add(row, 0, 3);
            var accept = ActionButton(EditorLocale.Text("배치표에 추가", "Add to plan"), 130, true);
            accept.DialogResult = DialogResult.OK;
            var close = ActionButton(EditorLocale.Text("취소", "Cancel"), 80);
            close.DialogResult = DialogResult.Cancel;
            AcceptButton = accept;
            CancelButton = close;
            body.Controls.Add(Footer(accept, close), 0, 4);
        }
    }

    internal sealed class QueueForm : PlacementDialog
    {
        private readonly DataGridView grid = Grid(EditorLocale.Text("가족", "Household"), EditorLocale.Text("지역", "World"),
            EditorLocale.Text("부지", "Lot"), EditorLocale.Text("상태", "Status"));
        private readonly Label status = Caption("");
        private readonly Button apply = ActionButton(EditorLocale.Text("변경 적용", "Apply changes"), 125, true);
        private readonly Button remove = ActionButton(EditorLocale.Text("선택 예약 취소", "Cancel selected"), 128);
        private readonly Button restore = ActionButton(EditorLocale.Text("선택 예약 복원", "Restore selected"), 135);
        private readonly Button close = ActionButton(EditorLocale.Text("닫기", "Close"), 86);
        internal readonly HashSet<ulong> RemovedZones = new HashSet<ulong>();

        internal QueueForm(IEnumerable<Placement> queue, IEnumerable<LotEntry> lots = null)
            : base(EditorLocale.Text("배치표", "Placement plan"), 685, 481)
        {
            var body = LayoutRows(33, 0, 30, 47);
            body.Controls.Add(Caption(EditorLocale.Text("배치 예정 가족", "Planned households"), true), 0, 0);
            grid.MultiSelect = true;
            grid.Columns[0].FillWeight = 31;
            grid.Columns[1].FillWeight = 21;
            grid.Columns[2].FillWeight = 31;
            grid.Columns[3].FillWeight = 17;
            var lotsByZone = (lots ?? Enumerable.Empty<LotEntry>()).ToDictionary(lot => lot.ZoneId);
            foreach (Placement item in queue)
            {
                LotEntry lot;
                string targetName = lotsByZone.TryGetValue(item.ZoneId, out lot) ? EditorLocale.Lot(lot) : item.TargetName;
                int row = grid.Rows.Add(item.DisplayName, EditorLocale.World(item.World), targetName);
                grid.Rows[row].Tag = item.ZoneId;
            }
            body.Controls.Add(grid, 0, 1);
            body.Controls.Add(status, 0, 2);
            apply.DialogResult = DialogResult.OK;
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            remove.Click += (sender, args) => SetSelectedZoneState(true);
            restore.Click += (sender, args) => SetSelectedZoneState(false);
            grid.SelectionChanged += (sender, args) => RefreshActions();
            body.Controls.Add(Footer(apply, close, restore, remove), 0, 3);
            RefreshActions();
        }

        private void SetSelectedZoneState(bool removed)
        {
            foreach (DataGridViewRow row in grid.SelectedRows)
            {
                ulong zone = (ulong)row.Tag;
                if (removed) RemovedZones.Add(zone);
                else RemovedZones.Remove(zone);
            }
            foreach (DataGridViewRow row in grid.Rows)
            {
                bool pending = RemovedZones.Contains((ulong)row.Tag);
                row.Cells[3].Value = pending ? EditorLocale.Text("취소 예정", "Will cancel") : String.Empty;
                row.DefaultCellStyle.BackColor = pending ? Color.FromArgb(243, 244, 245) : Color.Empty;
                row.DefaultCellStyle.ForeColor = pending ? Muted : Color.Empty;
            }
            RefreshActions();
        }

        private void RefreshActions()
        {
            var selected = grid.SelectedRows.Cast<DataGridViewRow>().Select(row => RemovedZones.Contains((ulong)row.Tag)).ToArray();
            remove.Enabled = selected.Any(pending => !pending);
            restore.Enabled = selected.Any(pending => pending);
            apply.Enabled = RemovedZones.Count > 0;
            close.Text = apply.Enabled ? EditorLocale.Text("변경 버리기", "Discard") : EditorLocale.Text("닫기", "Close");
            status.Text = apply.Enabled
                ? EditorLocale.Format("부지 {0}곳의 예약을 취소할 예정입니다.", "Pending cancellations on {0} lots.", RemovedZones.Count)
                : EditorLocale.Text("같은 부지의 입주와 퇴거 예약은 함께 취소됩니다.", "Move-in and move-out on the same lot are cancelled together.");
        }
    }
}
