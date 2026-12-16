using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class RelationshipHousehold
    {
        internal readonly string Name, World, Lot, Status, PhotoPath;
        internal readonly IReadOnlyList<SocialTarget> Members;

        internal RelationshipHousehold(IEnumerable<SocialTarget> members)
        {
            Members = members.ToArray();
            var first = Members[0];
            Name = first.Household;
            World = first.World;
            Lot = first.Lot;
            Status = first.Status;
            PhotoPath = Members.Select(member => member.HouseholdThumbnailPath)
                .FirstOrDefault(photo => !String.IsNullOrWhiteSpace(photo));
        }

        public override string ToString() { return String.Join(" · ", Name, World, Lot, Status); }

        internal static string Scope(SocialTarget member)
        {
            if (!String.IsNullOrWhiteSpace(member.HouseholdScope)) return member.HouseholdScope;
            return member.ZoneId.ToString(CultureInfo.InvariantCulture) + ":" + member.HouseholdId.ToString(CultureInfo.InvariantCulture) +
                ":" + (member.ZoneId == 0 ? member.Reference.TrayFile ?? "" : "");
        }
    }

    internal sealed class RelationshipFamilyPanel : UserControl
    {
        private enum CandidateSort { Family, Friends, Friendship, Romance }

        private const TextFormatFlags LineFlags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        private readonly IReadOnlyList<RelationshipHousehold> directory;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly TextBox search = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(233, 239, 240) };
        private readonly ListBox cards = new ListBox { BorderStyle = BorderStyle.None, IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed, Dock = DockStyle.Fill, Margin = Padding.Empty };
        private readonly Label empty = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
        private readonly Label heading = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly Label range = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, AutoEllipsis = true };
        private readonly Label dnaHint = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        private readonly ToolTip tips = new ToolTip();
        private readonly TableLayoutPanel layout, sortBar;
        private readonly RelationshipMemberTabs candidates;
        private readonly List<Button> sortButtons = new List<Button>();
        private RelationshipHousehold tipped;
        private SocialTarget anchor;
        private Func<SocialTarget, bool> isFamily;
        private Func<SocialTarget, decimal?> friendship, romance;
        private CandidateSort sort;
        private bool dnaMode, familySearch, updating;

        internal event Action<RelationshipHousehold> HouseholdSelected;
        internal event Action<SocialTarget> DnaMemberSelected;
        internal RelationshipHousehold SelectedHousehold { get { return cards.SelectedItem as RelationshipHousehold; } }
        internal SocialTarget SelectedDnaMember { get { return candidates.SelectedMember; } }

        internal void ClearHouseholdSelection()
        {
            cards.ClearSelected();
        }

        internal Action<SocialTarget> CaptureRelationshipSelection()
        {
            string query = search.Text;
            var household = SelectedHousehold;
            int scroll = cards.TopIndex;
            var ordering = sort;
            return subject => {
                sort = ordering;
                search.Text = query;
                SetRelationshipMode(subject);
                if (household != null && cards.Items.Contains(household)) cards.SelectedItem = household;
                else cards.ClearSelected();
                if (cards.Items.Count > 0) cards.TopIndex = Math.Max(0, Math.Min(scroll, cards.Items.Count - 1));
            };
        }

        internal RelationshipFamilyPanel(IEnumerable<SocialTarget> targets, FamilyWorkspaceView.PhotoCache photos)
        {
            this.photos = photos;
            directory = targets.GroupBy(RelationshipHousehold.Scope, StringComparer.OrdinalIgnoreCase)
                .Select(group => new RelationshipHousehold(group)).ToArray();
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer, true);
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            BackColor = Color.Transparent;
            Font = MapStyle.Body;
            heading.Font = MapStyle.Heading;
            heading.ForeColor = MapStyle.Ink;
            range.ForeColor = empty.ForeColor = dnaHint.ForeColor = MapStyle.SoftInk;
            range.Text = L("전 지역", "All worlds");
            search.Font = MapStyle.Body;
            search.ForeColor = MapStyle.Ink;
            search.AccessibleName = L("가구·심·월드·부지 검색", "Search households, Sims, worlds or lots");
            search.HandleCreated += (sender, args) => SendMessage(search.Handle, 0x1501, new IntPtr(1), search.AccessibleName);
            search.TextChanged += (sender, args) => ReloadCards(true);
            search.KeyDown += OnSearchKey;
            cards.BackColor = empty.BackColor = Color.FromArgb(247, 250, 250);
            cards.AccessibleName = L("전 지역 거주 및 입주 예정 가구", "All resident and queued households");
            cards.DrawItem += DrawCard;
            cards.SelectedIndexChanged += (sender, args) => {
                if (!updating) NotifyHousehold();
            };
            cards.MouseMove += (sender, args) => UpdateTip(cards.IndexFromPoint(args.Location));
            cards.MouseLeave += (sender, args) => UpdateTip(-1);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                BackColor = Color.Transparent, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
            header.Controls.Add(heading, 0, 0);
            header.Controls.Add(range, 1, 0);

            var searchField = new SearchField(search) { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) };

            sortBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2,
                BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 4) };
            for (int index = 0; index < 2; index++) {
                sortBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                sortBar.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            }
            AddSortButton(sortBar, CandidateSort.Family, L("가족 구성원", "Family members"));
            AddSortButton(sortBar, CandidateSort.Friends, L("친구", "Friends"));
            AddSortButton(sortBar, CandidateSort.Friendship, L("친밀도 순", "By friendship"));
            AddSortButton(sortBar, CandidateSort.Romance, L("애정도 순", "By romance"));

            var cardHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.Transparent };
            cardHost.Controls.Add(cards);
            cardHost.Controls.Add(empty);
            candidates = new RelationshipMemberTabs(photos, true) { Dock = DockStyle.Fill };
            candidates.MemberSelected += member => {
                var handler = DnaMemberSelected;
                if (handler != null) handler(member);
            };

            layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, BackColor = Color.Transparent };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 35, 44, 0, 0, 0, 0 })
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            layout.RowStyles[3].SizeType = SizeType.Percent;
            layout.RowStyles[3].Height = 100;
            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(searchField, 0, 1);
            layout.Controls.Add(sortBar, 0, 2);
            layout.Controls.Add(cardHost, 0, 3);
            layout.Controls.Add(dnaHint, 0, 4);
            layout.Controls.Add(candidates, 0, 5);
            Controls.Add(layout);
            SetRelationshipMode(null);
        }

        internal void SetRelationshipMode(SocialTarget subject)
        {
            anchor = subject;
            dnaMode = familySearch = false;
            heading.Text = L("상대 가구", "Other household");
            UpdateLayout();
            ReloadCards(false);
        }

        internal void SetDnaMode(SocialTarget subject, Func<SocialTarget, bool> family,
            Func<SocialTarget, decimal?> friendshipScore, Func<SocialTarget, decimal?> romanceScore)
        {
            anchor = subject;
            isFamily = family;
            friendship = friendshipScore;
            romance = romanceScore;
            if (!dnaMode) sort = CandidateSort.Family;
            dnaMode = true;
            familySearch = false;
            heading.Text = L("연결할 심 선택", "Choose a Sim to link");
            UpdateLayout();
            ReloadCards(false);
        }

        internal void SetFamilySearchMode(SocialTarget subject, Func<SocialTarget, bool> family,
            Func<SocialTarget, decimal?> friendshipScore, Func<SocialTarget, decimal?> romanceScore)
        {
            anchor = subject;
            isFamily = family;
            friendship = friendshipScore;
            romance = romanceScore;
            if (!dnaMode) sort = CandidateSort.Family;
            dnaMode = familySearch = true;
            heading.Text = L("가구 찾기", "Find a household");
            UpdateLayout();
            ReloadCards(false);
        }

        protected override void OnHandleCreated(EventArgs args)
        {
            base.OnHandleCreated(args);
            UpdateLayout();
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (layout != null) UpdateLayout();
        }

        private void UpdateLayout()
        {
            layout.RowStyles[0].Height = Math.Max(MapStyle.Pixels(this, 37), MapStyle.Heading.Height + 6);
            layout.RowStyles[1].Height = Math.Max(MapStyle.Pixels(this, 44), MapStyle.Body.Height + 20);
            layout.RowStyles[2].Height = dnaMode ? Math.Max(MapStyle.Pixels(this, 62), MapStyle.Body.Height * 2 + 12) : 0;
            bool showCandidates = dnaMode && !familySearch && SelectedHousehold != null;
            layout.RowStyles[4].Height = showCandidates ? Math.Max(MapStyle.Pixels(this, 27), MapStyle.Body.Height + 7) : 0;
            layout.RowStyles[5].Height = showCandidates ? Math.Min(MapStyle.Pixels(this, 132), Math.Max(MapStyle.Pixels(this, 45), Height / 3)) : 0;
            sortBar.Visible = dnaMode;
            dnaHint.Visible = candidates.Visible = showCandidates;
            cards.ItemHeight = Math.Max(MapStyle.Pixels(this, 99), MapStyle.Button.Height + 3 * MapStyle.Body.Height + 15);
        }

        private void AddSortButton(TableLayoutPanel bar, CandidateSort choice, string title)
        {
            var button = new SortTab { Text = title, AccessibleName = title, Tag = choice, AutoEllipsis = true,
                Dock = DockStyle.Fill, Margin = new Padding(1, 1, 3, 2) };
            button.Click += (sender, args) => {
                sort = choice;
                ReloadCards(false);
            };
            int index = sortButtons.Count;
            sortButtons.Add(button);
            bar.Controls.Add(button, index % 2, index / 2);
        }

        private bool CanChoose(SocialTarget member)
        {
            return anchor != null && !SocialPairs.IsSameSim(anchor.Reference, member.Reference) && (!dnaMode || member.CanEditFamily);
        }

        private decimal? Score(SocialTarget member)
        {
            switch (sort) {
                case CandidateSort.Family: return isFamily != null && isFamily(member) ? 1m : 0m;
                case CandidateSort.Friends: {
                    decimal? score = friendship == null ? null : friendship(member);
                    return score >= 35m ? score : null;
                }
                case CandidateSort.Romance: return romance == null ? null : romance(member);
                default: return friendship == null ? null : friendship(member);
            }
        }

        private IEnumerable<RelationshipHousehold> MatchingHouseholds()
        {
            string query = search.Text.Trim();
            var matches = directory.Where(household => household.Members.Any(CanChoose) && (query.Length == 0 ||
                new[] { household.Name, household.World, household.Lot }.Any(value => Matches(value, query)) ||
                household.Members.Any(member => Matches(member.Name, query))));
            var ranked = dnaMode ? matches.OrderByDescending(household => household.Members.Where(CanChoose).Select(Score).Max()) :
                matches.OrderBy(household => 0);
            return ranked.ThenBy(household => household.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(household => household.World, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(household => household.Lot, StringComparer.CurrentCultureIgnoreCase);
        }

        private static bool Matches(string value, string query)
        {
            return !String.IsNullOrWhiteSpace(value) && CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, query,
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }

        private void ReloadCards(bool notifyWhenCleared)
        {
            var previous = SelectedHousehold;
            updating = true;
            cards.BeginUpdate();
            try {
                cards.Items.Clear();
                cards.Items.AddRange(MatchingHouseholds().ToArray());
                if (previous != null && cards.Items.Contains(previous)) cards.SelectedItem = previous;
            }
            finally {
                cards.EndUpdate();
                updating = false;
            }
            empty.Text = anchor == null ? L("기준 심을 선택하세요.", "Choose a Sim first.") :
                L("조건에 맞는 가구가 없습니다.", "No households match.");
            empty.Visible = cards.Items.Count == 0;
            if (empty.Visible) empty.BringToFront();
            UpdateTip(-1);
            foreach (SortTab button in sortButtons) {
                button.Highlighted = (CandidateSort)button.Tag == sort;
                button.Invalidate();
            }
            if (notifyWhenCleared && previous != SelectedHousehold) NotifyHousehold();
            else ShowCandidates();
        }

        private void NotifyHousehold()
        {
            ShowCandidates();
            var handler = HouseholdSelected;
            if (handler != null) handler(SelectedHousehold);
        }

        private void ShowCandidates()
        {
            var household = SelectedHousehold;
            dnaHint.Text = household != null ? household.Name + " · " + household.Lot : String.Empty;
            candidates.SetMembers(dnaMode && !familySearch && household != null ? household.Members.Where(CanChoose).OrderByDescending(Score)
                .ThenBy(member => member.Name, StringComparer.CurrentCultureIgnoreCase) : Enumerable.Empty<SocialTarget>(), null);
            UpdateLayout();
        }

        private void OnSearchKey(object sender, KeyEventArgs args)
        {
            if (cards.Items.Count == 0 || (args.KeyCode != Keys.Enter && args.KeyCode != Keys.Down)) return;
            if (cards.SelectedIndex < 0) cards.SelectedIndex = 0;
            cards.Focus();
            args.SuppressKeyPress = true;
        }

        private void UpdateTip(int index)
        {
            var next = index < 0 || index >= cards.Items.Count ? null : (RelationshipHousehold)cards.Items[index];
            if (next == tipped) return;
            tipped = next;
            tips.SetToolTip(cards, next == null ? null : String.Join(Environment.NewLine, next.Name, next.Lot, next.World));
        }

        private void DrawCard(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= cards.Items.Count || args.Bounds.Width < 30) return;
            var household = (RelationshipHousehold)cards.Items[args.Index];
            var graphics = args.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int px = MapStyle.Pixels(this, 7);
            var rect = new Rectangle(args.Bounds.Left + 1, args.Bounds.Top + 1, args.Bounds.Width - 4, args.Bounds.Height - px);
            bool selected = (args.State & DrawItemState.Selected) != 0;
            RelationshipPortrait.FillTile(graphics, rect, MapStyle.Pixels(this, 14), selected);
            int photoWidth = Math.Max(1, Math.Min(rect.Width / 3, MapStyle.Pixels(this, 105)));
            var imageBounds = new Rectangle(rect.Left + px, rect.Top + px, photoWidth, rect.Height - px * 2);
            var image = photos == null ? null : photos.Get(household.PhotoPath);
            using (var shape = MapStyle.Round(imageBounds, MapStyle.Pixels(this, 8))) {
                RelationshipPortrait.DrawImage(graphics, imageBounds, shape, image, false, scale: MapStyle.DpiScale(this));
                if (image == null) {
                    bool loading = photos != null && photos.IsLoading(household.PhotoPath);
                    var photoLabel = new Rectangle(imageBounds.X, imageBounds.Bottom - MapStyle.Body.Height - 2, imageBounds.Width, MapStyle.Body.Height);
                    TextRenderer.DrawText(graphics, loading ? L("불러오는 중", "Loading") : L("사진 없음", "No photo"),
                        MapStyle.Body, photoLabel, MapStyle.SoftInk, LineFlags | TextFormatFlags.HorizontalCenter);
                }
            }
            int left = imageBounds.Right + px * 2, width = Math.Max(1, rect.Right - left - px);
            int height = Math.Max(MapStyle.Body.Height, MapStyle.Button.Height);
            int lotLines = rect.Height >= 5 * height && TextRenderer.MeasureText(graphics, household.Lot, MapStyle.Body).Width > width ? 2 : 1;
            int y = rect.Top + Math.Max(0, (rect.Height - (2 + lotLines) * height) / 2);
            DrawLine(graphics, household.Name, MapStyle.Button, MapStyle.Ink, left, y, width, height);
            if (lotLines == 1) DrawLine(graphics, household.Lot, MapStyle.Body, MapStyle.Ink, left, y + height, width, height);
            else TextRenderer.DrawText(graphics, household.Lot, MapStyle.Body, new Rectangle(left, y + height, width, height * lotLines),
                MapStyle.Ink, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
            DrawLine(graphics, household.World, MapStyle.Body, MapStyle.SoftInk, left, y + height * (1 + lotLines), width, height);
            if ((args.State & DrawItemState.Focus) != 0) ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(rect, -3, -3));
        }

        private static void DrawLine(Graphics graphics, string value, Font font, Color color, int x, int y, int w, int h)
        {
            TextRenderer.DrawText(graphics, value, font, new Rectangle(x, y, w, h), color, LineFlags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string text);

        private static string L(string korean, string english) { return EditorLocale.Text(korean, english); }

        private sealed class SortTab : UiShapeButton
        {
            private bool hot;
            internal bool Highlighted;

            internal SortTab()
            {
                Cursor = Cursors.Hand;
            }

            protected override void OnMouseEnter(EventArgs args) { base.OnMouseEnter(args); hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs args) { base.OnMouseLeave(args); hot = false; Invalidate(); }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width < 6 || Height < 6) return;
                var graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.FillTile(graphics, new Rectangle(1, 1, Width - 3, Height - 3), Height / 2f, Highlighted, hot);
                TextRenderer.DrawText(graphics, Text, MapStyle.Button, ClientRectangle, MapStyle.Ink,
                    LineFlags | TextFormatFlags.HorizontalCenter);
                PaintFocusRing(graphics, Height / 2f, MapStyle.SoftInk);
            }
        }

        private sealed class SearchField : Panel
        {
            private readonly TextBox input;

            internal SearchField(TextBox input)
            {
                this.input = input;
                SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Color.Transparent;
                Controls.Add(input);
                Click += (sender, args) => input.Focus();
            }

            protected override void OnResize(EventArgs args)
            {
                base.OnResize(args);
                int left = MapStyle.Pixels(this, 30);
                input.SetBounds(left, Math.Max(0, (Height - input.PreferredHeight) / 2), Math.Max(1, Width - left - 12), input.PreferredHeight);
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                base.OnPaint(args);
                var graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int x = MapStyle.Pixels(this, 13), y = Height / 2 - 2;
                using (var shape = MapStyle.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f))
                using (var fill = new SolidBrush(input.BackColor))
                using (var pen = new Pen(Color.FromArgb(101, 126, 133), 1.8f) { EndCap = LineCap.Round }) {
                    graphics.FillPath(fill, shape);
                    graphics.DrawEllipse(pen, x - 4, y - 4, 8, 8);
                    graphics.DrawLine(pen, x + 3, y + 3, x + 7, y + 7);
                }
            }
        }
    }

    internal sealed class RelationshipMemberTabs : FlowLayoutPanel
    {
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly bool vertical;
        private readonly Color? surface;
        private readonly ToolTip tips = new ToolTip();

        internal SocialTarget SelectedMember { get; private set; }
        internal event Action<SocialTarget> MemberSelected;

        internal RelationshipMemberTabs(FamilyWorkspaceView.PhotoCache photos, bool vertical = false, Color? surface = null)
        {
            this.photos = photos;
            this.vertical = vertical;
            this.surface = surface;
            BackColor = surface ?? Color.Transparent;
            Margin = Padding.Empty;
            AutoScroll = true;
            WrapContents = false;
            FlowDirection = vertical ? FlowDirection.TopDown : FlowDirection.LeftToRight;
            AccessibleName = EditorLocale.Text("가구원 탭", "Household member tabs");
        }

        internal void SetMembers(IEnumerable<SocialTarget> members, SocialTarget selected)
        {
            var items = members.ToArray();
            SelectedMember = selected == null ? null : items.FirstOrDefault(item => SocialPairs.IsSameSim(item.Reference, selected.Reference));
            if (Controls.Cast<MemberButton>().Select(tab => tab.Member).SequenceEqual(items)) {
                HighlightSelection();
                return;
            }
            SuspendLayout();
            try {
                tips.RemoveAll();
                foreach (Control old in Controls.Cast<Control>().ToArray()) old.Dispose();
                foreach (var member in items) {
                    var tab = new MemberButton(member, photos, surface) { Selected = member == SelectedMember };
                    tab.Click += (sender, args) => SelectMember(tab);
                    tips.SetToolTip(tab, PortraitTip(member));
                    Controls.Add(tab);
                }
                ResizeTabs();
            }
            finally { ResumeLayout(true); }
        }

        private static string PortraitTip(SocialTarget member)
        {
            string suffix = member.PortraitIsIndividual ? null : EditorLocale.Text("개별 사진 없음", "No individual portrait");
            return String.Join(Environment.NewLine, new[] { member.Name, member.Household, member.World, member.Lot, suffix }
                .Where(line => !String.IsNullOrWhiteSpace(line)));
        }

        private void SelectMember(MemberButton tab)
        {
            SelectedMember = tab.Member;
            HighlightSelection();
            var handler = MemberSelected;
            if (handler != null) handler(tab.Member);
        }

        private void HighlightSelection()
        {
            foreach (MemberButton item in Controls) {
                item.Selected = item.Member == SelectedMember;
                item.Invalidate();
            }
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            ResizeTabs();
        }

        private void ResizeTabs()
        {
            if (Controls.Count == 0 || Width < 1) return;
            int gap = MapStyle.Pixels(this, 6);
            int minWidth = MapStyle.Pixels(this, 106);
            int maxWidth = MapStyle.Pixels(this, 225);
            int idealHeight = MapStyle.Pixels(this, vertical ? 40 : 48);
            var tabs = Controls.Cast<MemberButton>().ToArray();
            var widths = tabs.Select(tab => Math.Max(minWidth, Math.Min(maxWidth,
                TextRenderer.MeasureText(tab.Text, MapStyle.Button).Width + MapStyle.Pixels(this, 54)))).ToArray();
            int freeWidth = Width - widths.Sum() - gap * Controls.Count;
            int equalWidth = (Width - gap * tabs.Length) / tabs.Length;
            if (!vertical && surface.HasValue && freeWidth < 0 && equalWidth >= minWidth) {
                for (int index = 0; index < widths.Length; index++) widths[index] = equalWidth;
                freeWidth = Width - widths.Sum() - gap * tabs.Length;
            }
            int stretch = Math.Max(0, freeWidth) / Controls.Count;
            bool horizontalOverflow = !vertical && freeWidth < 0;
            bool verticalOverflow = vertical && (idealHeight + gap) * Controls.Count > Height;
            if (!vertical && surface.HasValue && AutoScroll != horizontalOverflow) {
                if (!horizontalOverflow) AutoScrollPosition = Point.Empty;
                AutoScroll = horizontalOverflow;
            }
            int availableHeight = Math.Max(26, Height - (horizontalOverflow ? MapStyle.HorizontalScrollHeight(this) : 0) - 2);
            int availableWidth = Width - (verticalOverflow ? MapStyle.VerticalScrollWidth(this) : 0) - 4;
            for (int index = 0; index < tabs.Length; index++) {
                var tab = tabs[index];
                int tabWidth = vertical ? Math.Max(1, availableWidth) : Math.Min(maxWidth, widths[index] + stretch);
                tab.Size = new Size(tabWidth, vertical ? idealHeight : Math.Min(availableHeight, idealHeight));
                tab.Margin = vertical ? new Padding(0, 0, 3, gap) : new Padding(0, 0, gap, 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
        }

        private sealed class MemberButton : UiShapeButton
        {
            private readonly FamilyWorkspaceView.PhotoCache photos;
            private bool hot;
            internal readonly SocialTarget Member;
            internal bool Selected;

            internal MemberButton(SocialTarget member, FamilyWorkspaceView.PhotoCache photos, Color? surface)
            {
                Member = member;
                this.photos = photos;
                Text = member.Name;
                AccessibleName = member.Name;
                AccessibleRole = AccessibleRole.PageTab;
                Cursor = Cursors.Hand;
                BackColor = surface ?? Color.Transparent;
            }

            protected override void OnMouseEnter(EventArgs args) { base.OnMouseEnter(args); hot = true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs args) { base.OnMouseLeave(args); hot = false; Invalidate(); }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width < 10 || Height < 10) return;
                var graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.FillTile(graphics, new Rectangle(1, 1, Width - 3, Height - 3), Height / 2f, Selected, hot);
                int gap = MapStyle.Pixels(this, 6), side = Math.Max(12, Math.Min(Height - 2 * gap, MapStyle.Pixels(this, 36)));
                var bounds = new Rectangle(gap, (Height - side) / 2, side, side);
                RelationshipPortrait.Draw(graphics, this, Member, bounds, photos, Selected);
                int x = bounds.Right + gap;
                TextRenderer.DrawText(graphics, Text, MapStyle.Button, new Rectangle(x, 0, Math.Max(1, Width - x - gap), Height), MapStyle.Ink,
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
                PaintFocusRing(graphics, Height / 2f, MapStyle.SoftInk);
            }
        }
    }

    internal static class RelationshipPortrait
    {
        internal static void FillTile(Graphics graphics, Rectangle bounds, float radius, bool selected, bool hot = false)
        {
            using (var shape = MapStyle.Round(bounds, radius))
            using (var fill = new SolidBrush(selected ? Color.FromArgb(231, 243, 244) : hot ? Color.FromArgb(240, 247, 248) : Color.White))
            using (var edge = new Pen(selected ? Color.FromArgb(103, 165, 171) : Color.FromArgb(219, 232, 234))) {
                graphics.FillPath(fill, shape);
                graphics.DrawPath(edge, shape);
            }
        }

        internal static void Draw(Graphics graphics, Control owner, SocialTarget member, Rectangle bounds,
            FamilyWorkspaceView.PhotoCache photos, bool selected)
        {
            using (var circle = new GraphicsPath()) {
                circle.AddEllipse(bounds);
                var image = member != null && member.PortraitIsIndividual && photos != null ? photos.Get(member.ThumbnailPath) : null;
                DrawImage(graphics, bounds, circle, image, true, scale: MapStyle.DpiScale(owner));
            }
            using (var edge = new Pen(selected ? Color.FromArgb(91, 158, 166) : Color.FromArgb(202, 218, 222),
                Math.Max(1f, MapStyle.DevicePixels(owner, .8f)))) graphics.DrawEllipse(edge, bounds);
        }

        internal static void DrawImage(Graphics graphics, Rectangle bounds, GraphicsPath shape, Image image, bool individual,
            bool fit = false, float scale = 1)
        {
            using (var fill = new SolidBrush(fit && image != null ? Color.White : Color.FromArgb(229, 237, 240)))
                graphics.FillPath(fill, shape);
            if (image == null) {
                MapStyle.Icon(graphics, MapIcon.People, bounds, Color.FromArgb(113, 137, 147), scale);
                return;
            }
            UiPaint.DrawPhoto(graphics, image, bounds, shape, fit, individual ? .25f : 0f);
        }
    }
}
