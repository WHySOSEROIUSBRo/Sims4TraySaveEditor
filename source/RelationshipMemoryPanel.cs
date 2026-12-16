using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class RelationshipMemoryCard
    {
        internal readonly ulong Id;
        internal readonly bool FromSubject, IsPending;

        internal RelationshipMemoryCard(ulong id, bool fromSubject, bool isPending)
        {
            Id = id;
            FromSubject = fromSubject;
            IsPending = isPending;
        }
    }

    internal sealed class RelationshipMemoryPanel : UserControl
    {
        private const int DirectionLimit = 4;
        private const TextFormatFlags Plain = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        private static readonly Color Face = Color.FromArgb(251, 253, 253);
        private static readonly Color Edge = Color.FromArgb(211, 227, 230);
        private static readonly Color Ink = Color.FromArgb(35, 57, 63);
        private static readonly Color Muted = Color.FromArgb(88, 108, 114);
        private static readonly Color Accent = Color.FromArgb(48, 117, 125);
        private static readonly Color Selected = Color.FromArgb(227, 242, 243);
        private static readonly Color Pending = Color.FromArgb(253, 243, 247);
        private static readonly Color PendingEdge = Color.FromArgb(213, 159, 180);
        private readonly TableLayoutPanel grid = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, Margin = Padding.Empty };
        private readonly Label heading = new Label { Dock = DockStyle.Top, TextAlign = ContentAlignment.MiddleLeft,
            Margin = Padding.Empty, ForeColor = Ink, Font = MapStyle.Button };
        private readonly ToolTip tips = new ToolTip { InitialDelay = 350 };
        private readonly IReadOnlyList<SocialSentimentOption> options;
        private readonly Dictionary<ulong, SocialSentimentOption> byId;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly List<RelationshipMemoryCard> shown = new List<RelationshipMemoryCard>();
        private SocialTarget subject, target;
        private ToolStripDropDown picker;
        private bool editable;

        // Changes use the orientation of the pair most recently supplied to SetPair.
        internal event Action<ulong, bool, bool> ChangeRequested;

        internal RelationshipMemoryPanel(IReadOnlyList<SocialSentimentOption> availableSentiments)
        {
            options = availableSentiments;
            byId = options.ToDictionary(option => option.Id);
            photos = new FamilyWorkspaceView.PhotoCache(this, ignored => {
                if (picker != null) picker.Invalidate(true);
            });
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            Dock = DockStyle.Top;
            Margin = Padding.Empty;
            BackColor = Color.Transparent;
            Font = MapStyle.Body;
            ForeColor = Ink;
            AccessibleName = heading.Text = T("기억", "Memories");
            for (int column = 0; column < 3; column++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));
            Controls.Add(grid);
            Controls.Add(heading);
            RebuildCards();
        }

        internal void SetPair(SocialTarget from, SocialTarget other, IEnumerable<RelationshipMemoryCard> cards, bool canEdit)
        {
            bool pairChanged = !SameMember(subject, from) || !SameMember(target, other);
            subject = from;
            target = other;
            editable = canEdit && subject != null && target != null;
            var incoming = cards == null || subject == null || target == null ?
                new List<RelationshipMemoryCard>() : cards.ToList();
            if (pairChanged || !editable) ClosePicker();
            if (pairChanged) shown.Clear();

            // Keep visible slots stable as the controller reapplies the saved and queued overlay.
            var next = new List<RelationshipMemoryCard>();
            foreach (var previous in shown)
            {
                int index = incoming.FindIndex(item => item.Id == previous.Id && item.FromSubject == previous.FromSubject);
                if (index < 0) continue;
                next.Add(incoming[index]);
                incoming.RemoveAt(index);
            }
            next.AddRange(incoming);
            shown.Clear();
            shown.AddRange(next);
            RebuildCards();
        }

        private static bool SameMember(SocialTarget left, SocialTarget right)
        {
            if (left == right) return true;
            return left != null && right != null && SocialPairs.IsSameSim(left.Reference, right.Reference);
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            RebuildCards();
        }

        private void RebuildCards()
        {
            SuspendLayout();
            grid.SuspendLayout();
            try
            {
                tips.RemoveAll();
                while (grid.Controls.Count > 0) grid.Controls[0].Dispose();
                grid.RowStyles.Clear();
                heading.Height = P(29);
                bool hasRoom = shown.Count(item => item.FromSubject) < DirectionLimit ||
                    shown.Count(item => !item.FromSubject) < DirectionLimit;
                bool hasPair = subject != null && target != null;
                int rows = hasPair ? (shown.Count + 3) / 3 : 0;
                grid.RowCount = rows;
                for (int row = 0; row < rows; row++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, P(51)));
                grid.Height = rows * P(51);
                for (int index = 0; index < shown.Count; index++)
                {
                    var item = shown[index];
                    var card = new PaintedButton(this, button => DrawCard(button, item)) { Dock = DockStyle.Fill,
                        Margin = new Padding(0, P(2), P(7), P(4)), AccessibleName = NameOf(item.Id) + " · " + FullDirection(item.FromSubject) };
                    if (byId.ContainsKey(item.Id) && editable) card.Click += (sender, args) => OpenRemove(card, item);
                    else { card.TabStop = false; card.Cursor = Cursors.Default; }
                    tips.SetToolTip(card, card.AccessibleName + (item.IsPending ? T(" · 변경 예정", " · Pending") : ""));
                    grid.Controls.Add(card, index % 3, index / 3);
                }
                if (hasPair)
                {
                    int slot = shown.Count;
                    var add = new PaintedButton(this, DrawAdd) { Dock = DockStyle.Fill,
                        Margin = new Padding(0, P(2), P(7), P(4)), Name = "AddRelationshipMemory",
                        AccessibleName = T("기억 추가", "Add memory"), Enabled = editable && hasRoom && options.Count != 0 };
                    add.Click += (sender, args) => OpenPicker(add);
                    tips.SetToolTip(add, hasRoom ? add.AccessibleName : LimitText());
                    grid.Controls.Add(add, slot % 3, slot / 3);
                }
                Height = heading.Height + grid.Height;
            }
            finally { grid.ResumeLayout(); ResumeLayout(true); }
        }

        private int P(float value) { return Math.Max(1, MapStyle.Pixels(this, value)); }

        private string NameOf(ulong id)
        {
            SocialSentimentOption option;
            return byId.TryGetValue(id, out option) ? option.ToString() :
                EditorLocale.Format("미확인 기억 {0}", "Unidentified sentiment {0}", id);
        }

        private string FullDirection(bool fromSubject)
        {
            return subject.Name + (fromSubject ? " → " : " ← ") + target.Name;
        }

        private bool CanAdd(ulong id, bool fromSubject)
        {
            var direction = shown.Where(item => item.FromSubject == fromSubject).ToList();
            return editable && direction.Count < DirectionLimit && !direction.Any(item => item.Id == id);
        }

        private string DirectionHelp(ulong id, bool fromSubject)
        {
            if (shown.Any(item => item.FromSubject == fromSubject && item.Id == id))
                return T("이 방향에 이미 있는 기억입니다.", "This memory already exists in this direction.");
            return shown.Count(item => item.FromSubject == fromSubject) >= DirectionLimit ? LimitText() : FullDirection(fromSubject);
        }

        private static string LimitText()
        {
            return T("한 심이 같은 상대에게 갖는 기억은 최대 4개입니다.", "A Sim can hold up to four memories about the same Sim.");
        }

        private void RequestChange(ulong id, bool fromSubject, bool add)
        {
            if (!editable || (add && !CanAdd(id, fromSubject))) return;
            ClosePicker();
            var callback = ChangeRequested;
            if (callback != null) callback(id, fromSubject, add);
        }

        private void OpenPicker(Control anchor)
        {
            ClosePicker();
            int width = Math.Min(P(630), Math.Max(P(400), Screen.FromControl(anchor).WorkingArea.Width - P(24)));
            var root = new TableLayoutPanel { Width = width, Height = P(250), Padding = new Padding(P(11)),
                BackColor = Face, ColumnCount = 2, RowCount = 1 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            var picking = PickerColumn(P(15));
            picking.RowStyles.Add(new RowStyle(SizeType.Absolute, P(28)));
            picking.RowStyles.Add(new RowStyle(SizeType.Absolute, P(34)));
            picking.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(picking, 0, 0);
            picking.Controls.Add(Caption(T("기억 찾기", "Find a memory"), true), 0, 0);
            var search = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, P(5)), Font = MapStyle.Body,
                BorderStyle = BorderStyle.FixedSingle, AccessibleName = T("기억 검색", "Search memories"), Name = "SearchRelationshipMemories" };
            picking.Controls.Add(search, 0, 1);
            var results = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = P(31), BackColor = Face,
                Name = "RelationshipMemorySearchResults", AccessibleName = T("기억 검색 결과", "Memory search results") };
            var noMatch = Caption(T("일치하는 기억이 없습니다.", "No matching memories."), false);
            var listArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            listArea.Controls.Add(results);
            listArea.Controls.Add(noMatch);
            picking.Controls.Add(listArea, 0, 2);
            results.DrawItem += DrawSearchOption;

            var details = PickerColumn(0);
            for (int index = 0; index < 6; index++) details.RowStyles.Add(new RowStyle(SizeType.Absolute,
                P(index == 2 || index == 3 ? 42 : index == 4 ? 36 : 28)));
            root.Controls.Add(details, 1, 0);
            details.Controls.Add(Caption(T("누가 이 기억을 갖나요?", "Who holds this memory?"), true), 0, 0);
            var selection = Caption(T("검색 목록에서 기억을 고르세요.", "Choose a memory from the results."), false);
            details.Controls.Add(selection, 0, 1);
            var explain = Caption("", false);
            explain.AutoEllipsis = false;
            details.Controls.Add(explain, 0, 4);
            var forward = DirectionButton(true);
            var backward = DirectionButton(false);
            details.Controls.Add(forward, 0, 2);
            details.Controls.Add(backward, 0, 3);
            details.Controls.Add(BackToMemoryCards(anchor), 0, 5);
            SocialSentimentOption selected = null;
            var directionTips = new ToolTip();
            root.Disposed += (sender, args) => directionTips.Dispose();

            Action displaySelection = () => {
                selection.Text = selected == null ? T("검색 목록에서 기억을 고르세요.", "Choose a memory from the results.") : selected.ToString();
                forward.Visible = backward.Visible = selected != null;
                if (selected == null) { explain.Text = ""; return; }
                forward.Enabled = CanAdd(selected.Id, true);
                backward.Enabled = CanAdd(selected.Id, false);
                directionTips.SetToolTip(forward, DirectionHelp(selected.Id, true));
                directionTips.SetToolTip(backward, DirectionHelp(selected.Id, false));
                explain.Text = !forward.Enabled || !backward.Enabled ? T("이미 등록했거나 한도에 도달한 방향은 선택할 수 없어요.",
                    "Directions that already have this memory or are full are unavailable.") : "";
            };
            Action readSelection = () => {
                selected = results.SelectedItem as SocialSentimentOption;
                displaySelection();
            };
            results.SelectedIndexChanged += (sender, args) => readSelection();
            results.KeyDown += (sender, args) => {
                if (args.KeyCode != Keys.Enter || selected == null) return;
                args.SuppressKeyPress = true;
                if (forward.Enabled) forward.Focus();
                else if (backward.Enabled) backward.Focus();
            };
            Action searchCatalog = () => {
                string query = search.Text.Trim();
                var compare = CultureInfo.CurrentCulture.CompareInfo;
                results.BeginUpdate();
                try {
                    results.Items.Clear();
                    foreach (var option in options.Where(item => query.Length == 0 ||
                        compare.IndexOf(item.Korean, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0 ||
                        compare.IndexOf(item.English, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                        .OrderBy(item => item.ToString(), StringComparer.CurrentCultureIgnoreCase)) results.Items.Add(option);
                }
                finally { results.EndUpdate(); }
                bool found = results.Items.Count > 0;
                results.Visible = found;
                noMatch.Visible = !found;
                readSelection();
            };
            search.TextChanged += (sender, args) => searchCatalog();
            search.KeyDown += (sender, args) => {
                if ((args.KeyCode != Keys.Enter && args.KeyCode != Keys.Down) || results.Items.Count == 0) return;
                args.SuppressKeyPress = true;
                results.SelectedIndex = 0;
                results.Focus();
            };
            forward.Click += (sender, args) => { if (selected != null) RequestChange(selected.Id, true, true); };
            backward.Click += (sender, args) => { if (selected != null) RequestChange(selected.Id, false, true); };
            searchCatalog();
            ShowPopup(anchor, root, search);
        }

        private TableLayoutPanel PickerColumn(int rightPadding)
        {
            var column = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty,
                Padding = new Padding(0, 0, rightPadding, 0), BackColor = Face };
            column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return column;
        }

        private static Label Caption(string content, bool bold)
        {
            return new Label { Dock = DockStyle.Fill, Text = content, ForeColor = bold ? Ink : Muted,
                Font = bold ? MapStyle.Button : MapStyle.Body, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty,
                AutoEllipsis = true };
        }

        private PaintedButton DirectionButton(bool fromSubject)
        {
            return new PaintedButton(this, button => DrawDirection(button, fromSubject)) { Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, P(5)), Name = fromSubject ? "RelationshipMemoryForward" : "RelationshipMemoryBackward",
                AccessibleName = FullDirection(fromSubject) };
        }

        private void OpenRemove(Control anchor, RelationshipMemoryCard item)
        {
            ClosePicker();
            var root = new TableLayoutPanel { Width = P(265), Height = P(108), BackColor = Face, ColumnCount = 1,
                RowCount = 3, Padding = new Padding(P(7)) };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, P(28)));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, P(30)));
            root.Controls.Add(Caption(NameOf(item.Id), true), 0, 0);
            string title = item.IsPending ? T("추가 예약 취소", "Cancel queued addition") : T("이 기억 해제", "Remove this memory");
            var remove = new PaintedButton(this, button => DrawRemove(button, title)) {
                Dock = DockStyle.Fill, Margin = Padding.Empty, AccessibleName = title };
            remove.Click += (sender, args) => RequestChange(item.Id, item.FromSubject, false);
            root.Controls.Add(remove, 0, 1);
            root.Controls.Add(BackToMemoryCards(anchor), 0, 2);
            ShowPopup(anchor, root, remove);
        }

        private Control BackToMemoryCards(Control anchor)
        {
            var button = new RelationshipChip(T("기억 목록으로", "Back to memories")) { Dock = DockStyle.Fill, Margin = Padding.Empty };
            button.Click += (sender, args) => { ClosePicker(); if (anchor.CanFocus) anchor.Focus(); };
            return button;
        }

        private void ShowPopup(Control anchor, Control content, Control focus)
        {
            var menu = new ToolStripDropDown { Padding = new Padding(1), AutoSize = true, BackColor = Edge };
            var host = new ToolStripControlHost(content) { AutoSize = false, Size = content.Size,
                Padding = Padding.Empty, Margin = Padding.Empty };
            menu.Items.Add(host);
            menu.Closed += (sender, args) => {
                if (picker != menu) return;
                picker = null;
                // ToolStrip still uses its HWND after firing Closed.
                BeginInvoke(new Action(menu.Dispose));
                if (args.CloseReason == ToolStripDropDownCloseReason.Keyboard && anchor.CanFocus) anchor.Focus();
            };
            picker = menu;
            Rectangle screen = Screen.FromControl(anchor).WorkingArea;
            Point point = anchor.PointToScreen(new Point(0, anchor.Height + P(4)));
            point.X = Math.Max(screen.Left, Math.Min(point.X, screen.Right - content.Width - P(4)));
            if (point.Y + content.Height + P(4) > screen.Bottom)
                point.Y = Math.Max(screen.Top, point.Y - anchor.Height - content.Height - P(10));
            menu.Show(point);
            focus.Focus();
        }

        private void ClosePicker(bool deferDisposal = true)
        {
            if (picker == null) return;
            var open = picker;
            picker = null;
            if (open.Visible) open.Close();
            if (deferDisposal && IsHandleCreated && !Disposing) BeginInvoke(new Action(open.Dispose));
            else open.Dispose();
        }

        private void DrawCard(PaintContext button, RelationshipMemoryCard item)
        {
            DrawSurface(button, item.IsPending ? Pending : Face, item.IsPending ? PendingEdge : Edge, false);
            int size = P(25);
            var badge = new Rectangle(P(9), (button.Bounds.Height - size) / 2, size, size);
            DrawBadge(button.Graphics, badge, item.Id);
            int x = badge.Right + P(6), w = Math.Max(1, button.Bounds.Width - x - P(6));
            int lineHeight = Math.Max(Font.Height, P(15));
            int combined = lineHeight * 2;
            int top = Math.Max(0, (button.Bounds.Height - combined) / 2);
            int nameWidth = TextRenderer.MeasureText(NameOf(item.Id), MapStyle.Button, new Size(w, lineHeight), Plain).Width;
            int leftName = TextRenderer.MeasureText(subject.Name, MapStyle.Body).Width;
            int rightName = TextRenderer.MeasureText(target.Name, MapStyle.Body).Width;
            if (w >= nameWidth + Math.Max(leftName, rightName) * 2 + P(22))
            {
                TextRenderer.DrawText(button.Graphics, NameOf(item.Id), MapStyle.Button,
                    new Rectangle(x, 0, nameWidth, button.Bounds.Height), Ink, Plain);
                DrawPairNames(button.Graphics, new Rectangle(x + nameWidth + P(6), 0,
                    Math.Max(1, w - nameWidth - P(6)), button.Bounds.Height), item.FromSubject, false);
            }
            else
            {
                TextRenderer.DrawText(button.Graphics, NameOf(item.Id), MapStyle.Button,
                    new Rectangle(x, top, w, lineHeight), Ink, Plain);
                DrawPairNames(button.Graphics, new Rectangle(x, top + lineHeight, w, lineHeight), item.FromSubject, false);
            }
        }

        private void DrawAdd(PaintContext button)
        {
            DrawSurface(button, Face, Edge, true);
            int size = P(24), x = (button.Bounds.Width - size) / 2, y = (button.Bounds.Height - size) / 2;
            var bounds = new Rectangle(x, y, size, size);
            Color color = button.Enabled ? Accent : Muted;
            using (var brush = new SolidBrush(Selected)) button.Graphics.FillEllipse(brush, bounds);
            using (var pen = new Pen(color, P(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                int cx = x + size / 2, cy = y + size / 2, step = P(4);
                button.Graphics.DrawLine(pen, cx - step, cy, cx + step, cy);
                button.Graphics.DrawLine(pen, cx, cy - step, cx, cy + step);
            }
        }

        private void DrawDirection(PaintContext button, bool fromSubject)
        {
            DrawSurface(button, Face, Edge, false);
            DrawPairNames(button.Graphics, Rectangle.Inflate(button.Bounds, -P(8), 0), fromSubject, true, button.Enabled);
        }

        private void DrawRemove(PaintContext button, string title)
        {
            DrawSurface(button, Pending, PendingEdge, false);
            TextRenderer.DrawText(button.Graphics, title, MapStyle.Button, button.Bounds, Ink, Plain | TextFormatFlags.HorizontalCenter);
        }

        private void DrawSurface(PaintContext button, Color face, Color edge, bool dotted)
        {
            if (button.Hot || button.Focused) { face = Selected; edge = Accent; }
            using (var rounded = MapStyle.Round(new RectangleF(1, 1, button.Bounds.Width - 2, button.Bounds.Height - 2), P(11)))
            using (var brush = new SolidBrush(face))
            using (var pen = new Pen(edge, button.Focused ? P(2) : 1))
            {
                if (dotted && !button.Focused) pen.DashStyle = DashStyle.Dash;
                button.Graphics.FillPath(brush, rounded);
                button.Graphics.DrawPath(pen, rounded);
            }
        }

        private void DrawPairNames(Graphics graphics, Rectangle content, bool fromSubject, bool portraits, bool enabled = true)
        {
            var color = enabled ? Muted : SystemColors.GrayText;
            int arrowSpace = P(portraits ? 26 : 15), half = (content.Width - arrowSpace) / 2;
            if (half < P(5)) return;
            var left = new Rectangle(content.Left, content.Top, half, content.Height);
            var right = new Rectangle(content.Left + half + arrowSpace, content.Top, half, content.Height);
            if (portraits)
            {
                int size = Math.Min(P(24), (half - P(8)) / 2);
                if (size > P(7))
                {
                    DrawPortrait(graphics, new Rectangle(left.Left, left.Top + (left.Height - size) / 2, size, size), subject);
                    DrawPortrait(graphics, new Rectangle(right.Left, right.Top + (right.Height - size) / 2, size, size), target);
                    left.X += size + P(4);
                    left.Width -= size + P(4);
                    right.X += size + P(4);
                    right.Width -= size + P(4);
                }
            }
            var font = portraits ? MapStyle.Button : MapStyle.Body;
            TextRenderer.DrawText(graphics, subject.Name, font, left, color, Plain | (portraits ? 0 : TextFormatFlags.Right));
            TextRenderer.DrawText(graphics, target.Name, font, right, color, Plain);
            int x1 = content.Left + half + P(1), x2 = x1 + arrowSpace - P(3), y = content.Top + content.Height / 2;
            int end = fromSubject ? x2 : x1, tail = fromSubject ? x1 : x2, tick = P(4) * (fromSubject ? -1 : 1);
            using (var pen = new Pen(color, P(1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                graphics.DrawLine(pen, tail, y, end, y);
                graphics.DrawLines(pen, new[] { new Point(end + tick, y - P(3)), new Point(end, y), new Point(end + tick, y + P(3)) });
            }
        }

        private void DrawPortrait(Graphics graphics, Rectangle bounds, SocialTarget person)
        {
            var photo = person.PortraitIsIndividual ? photos.Get(person.ThumbnailPath) : null;
            using (var brush = new SolidBrush(Selected)) graphics.FillEllipse(brush, bounds);
            if (photo == null)
            {
                MapStyle.Icon(graphics, MapIcon.People, bounds, Accent, MapStyle.DpiScale(this));
                return;
            }
            using (var mask = new GraphicsPath())
            {
                mask.AddEllipse(bounds);
                UiPaint.DrawPhoto(graphics, photo, bounds, mask, false);
            }
        }

        private void DrawSearchOption(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0) return;
            var list = (ListBox)sender;
            var option = (SocialSentimentOption)list.Items[args.Index];
            bool selected = (args.State & DrawItemState.Selected) != 0;
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Face)) args.Graphics.FillRectangle(brush, args.Bounds);
            Rectangle face = Rectangle.Inflate(args.Bounds, -P(2), -P(1));
            using (var path = MapStyle.Round(face, P(8)))
            using (var brush = new SolidBrush(selected ? Selected : Face))
            using (var border = new Pen(selected ? Accent : Edge))
            {
                args.Graphics.FillPath(brush, path);
                args.Graphics.DrawPath(border, path);
            }
            int size = P(21);
            var badge = new Rectangle(face.Left + P(7), face.Top + (face.Height - size) / 2, size, size);
            DrawBadge(args.Graphics, badge, option.Id);
            TextRenderer.DrawText(args.Graphics, option.ToString(), MapStyle.Body,
                Rectangle.FromLTRB(badge.Right + P(7), face.Top, face.Right - P(3), face.Bottom), Ink, Plain);
        }

        private void DrawBadge(Graphics graphics, Rectangle bounds, ulong id)
        {
            SocialSentimentOption definition;
            byId.TryGetValue(id, out definition);
            string word = definition == null ? "" : definition.English.ToLowerInvariant();
            bool heart = HasAny(word, "love", "crush", "smitten", "romance", "kiss", "attract", "adoring", "flirt", "marry", "affair");
            bool grudge = HasAny(word, "grudge", "resent", "bitter", "furi", "angry", "hurt", "betray", "wound", "rival", "jealous", "fight");
            bool bond = HasAny(word, "bond", "connect", "closer", "friend", "trust", "help", "support");
            Color ink = heart ? Color.FromArgb(167, 73, 112) : grudge ? Color.FromArgb(150, 64, 77) : Accent;
            Color background = heart ? Color.FromArgb(248, 226, 236) : grudge ? Color.FromArgb(247, 227, 229) : Selected;
            using (var brush = new SolidBrush(background)) graphics.FillEllipse(brush, bounds);
            if (bond && !heart && !grudge)
            {
                MapStyle.Icon(graphics, MapIcon.Link, bounds, ink, MapStyle.DpiScale(this));
                return;
            }
            var state = graphics.Save();
            try {
                graphics.TranslateTransform(bounds.Left, bounds.Top);
                graphics.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
                using (var brush = new SolidBrush(ink))
                using (var path = new GraphicsPath())
                {
                    if (heart) {
                        path.StartFigure();
                        path.AddBezier(12, 18.5f, 3.8f, 13.6f, 3.5f, 8.1f, 7.5f, 7);
                        path.AddBezier(7.5f, 7, 9.5f, 6.1f, 11.2f, 7.3f, 12, 8.7f);
                        path.AddBezier(12, 8.7f, 12.8f, 7.3f, 14.5f, 6.1f, 16.5f, 7);
                        path.AddBezier(16.5f, 7, 20.5f, 8.1f, 20.2f, 13.6f, 12, 18.5f);
                        path.CloseFigure();
                    }
                    else {
                        int points = grudge ? 8 : 4;
                        var vertices = new PointF[points * 2];
                        for (int index = 0; index < vertices.Length; index++) {
                            double angle = Math.PI * index / points - Math.PI / 2;
                            double radius = index % 2 == 0 ? 7.3 : grudge ? 5.2 : 2.8;
                            vertices[index] = new PointF((float)(12 + Math.Cos(angle) * radius), (float)(12 + Math.Sin(angle) * radius));
                        }
                        path.AddPolygon(vertices);
                    }
                    graphics.FillPath(brush, path);
                }
                if (grudge && !heart)
                    using (var pen = new Pen(background, 1.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                        graphics.DrawLine(pen, 8.4f, 11, 10.2f, 12);
                        graphics.DrawLine(pen, 15.6f, 11, 13.8f, 12);
                    }
            }
            finally { graphics.Restore(state); }
        }

        private static bool HasAny(string word, params string[] parts) { return parts.Any(word.Contains); }
        private static string T(string korean, string english) { return EditorLocale.Text(korean, english); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { ClosePicker(false); photos.Dispose(); tips.Dispose(); }
            base.Dispose(disposing);
        }

        private sealed class PaintContext
        {
            internal readonly Graphics Graphics;
            internal readonly Rectangle Bounds;
            internal readonly bool Hot, Focused, Enabled;

            internal PaintContext(Graphics graphics, PaintedButton sender, bool hot)
            {
                Graphics = graphics;
                Bounds = sender.ClientRectangle;
                Hot = hot && sender.Enabled;
                Focused = sender.Focused && sender.Enabled;
                Enabled = sender.Enabled;
            }
        }

        private sealed class PaintedButton : UiShapeButton
        {
            private readonly Action<PaintContext> paint;
            private bool hot;

            internal PaintedButton(RelationshipMemoryPanel owner, Action<PaintContext> paint)
            {
                this.paint = paint;
                Font = owner.Font;
                Cursor = Cursors.Hand;
                AccessibleRole = AccessibleRole.PushButton;
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width < 4 || Height < 4) return;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                paint(new PaintContext(args.Graphics, this, hot));
            }

            protected override void OnMouseEnter(EventArgs args) { base.OnMouseEnter(args); hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs args) { base.OnMouseLeave(args); hot = false; Invalidate(); }
        }
    }
}
