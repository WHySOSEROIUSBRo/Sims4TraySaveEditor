using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class FamilyWorkspaceData
    {
        public string LotName, Context, CurrentResidentName, CurrentResidentKey, SelectedKey;
        public bool CanKickResident, EvictionQueued, PinHousehold;
        public List<FamilyWorkspaceTile> Families = new List<FamilyWorkspaceTile>();
        public FamilyWorkspaceDetail Detail;
        public int InitialTab = 2;
    }

    internal sealed class FamilyWorkspaceTile
    {
        public string Key, Name, ThumbnailPath, SearchText;
        public int MemberCount;
        public bool InMyLibrary;
        public DateTime? LastWriteTimeUtc;
    }

    internal sealed class FamilyWorkspaceDetail
    {
        public string Key, Name, ThumbnailPath, Summary, Funds, Issues, UseText;
        public bool CanUse, CanAddMember, CanEditFunds;
        public List<FamilyWorkspaceMember> Members = new List<FamilyWorkspaceMember>();
    }

    internal sealed class FamilyWorkspaceMember
    {
        public string Key, Name, Summary, Species, Age, Status, Skills, Relations, Traits, ThumbnailPath, SourceName;
        public bool IsAdded, CanRemove;
    }

    internal sealed partial class FamilyWorkspaceView : UserControl
    {
        private static readonly Color ActionFill = Color.FromArgb(43, 46, 50);
        private static readonly Color SelectionEdge = Color.FromArgb(87, 91, 97);
        private static readonly Color Pale = Color.FromArgb(239, 241, 244);
        private static readonly Color Line = Color.FromArgb(219, 222, 226);
        private static readonly Color White = Color.FromArgb(254, 254, 254);
        private const TextFormatFlags SingleLine = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        private const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        private readonly DoorPanel library = new DoorPanel();
        private readonly DoorPanel profile = new DoorPanel();
        private readonly UiSlideLayer doorFrames = new UiSlideLayer();
        private Bitmap doorBackdrop;
        private int doorRegionDpi;
        internal Func<Bitmap> CaptureBackdrop { get; set; }
        private readonly Label libraryTitle, count, hint, sortCaption, page, title, familySummary, lotCaption, lotName, lotFacts,
            residentFacts, moneyCaption, money, stateTitle, speciesCaption, species, ageCaption, age, infoTitle;
        private readonly TextBox status;
        private readonly Panel searchBox;
        private readonly TextBox search;
        private readonly ComboBox sortChoice;
        private readonly Button resident, close, issues, use;
        private readonly ResidentKickButton kick = new ResidentKickButton { Visible = false };
        private readonly Button[] sources = new Button[3];
        private readonly Button[] sections = new Button[4];
        private readonly int[] sourceScroll = new int[3];
        private readonly FlowLayoutPanel memberStrip;
        private readonly PhotoSurface portrait;
        private readonly FamilyGrid grid;
        private readonly PhotoCache photos;
        private Font normal, small, emphasis, heading, hero;
        private readonly System.Windows.Forms.Timer transition = new System.Windows.Forms.Timer { Interval = 15 };
        private readonly Stopwatch elapsed = new Stopwatch();
        private FamilyWorkspaceData data = new FamilyWorkspaceData();
        private FamilyWorkspaceDetail detail;
        private FamilyWorkspaceMember member;
        private string selectedKey;
        private int source = 2, section, duration, sortOrder;
        private double openness, initial, target;
        private bool englishFonts, kickBusy;

        public event Action<string> FamilySelected;
        public event Action<string> MemberSelected;
        public event Action CurrentResidentRequested;
        public event Action KickResident;
        public event Action IssuesRequested;
        public event Action UseRequested;
        public event Action CloseRequested;
        public event Action Closed;


        public FamilyWorkspaceView()
        {
            Dock = DockStyle.Fill;
            Visible = false;
            TabStop = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            CreateFonts();
            Controls.AddRange(new Control[] { library, profile, doorFrames });
            photos = new PhotoCache(this);

            libraryTitle = LabelOn(library, heading, false, false);
            count = LabelOn(library, small, true);
            count.TextAlign = ContentAlignment.MiddleRight;
            for (int index = 0; index < sources.Length; index++)
            {
                int captured = index;
                sources[index] = ButtonOn(library, String.Empty, false, true);
                sources[index].Click += (sender, args) => ChangeSource(captured);
            }
            searchBox = new Panel { BackColor = Pale };
            library.Controls.Add(searchBox);
            RoundControl(searchBox, 17f);
            search = new TextBox { BorderStyle = BorderStyle.None, BackColor = Pale, ForeColor = MapStyle.Ink, Font = normal };
            searchBox.Controls.Add(search);
            hint = LabelOn(searchBox, small, true);
            hint.BackColor = Pale;
            hint.Cursor = Cursors.IBeam;
            hint.Click += (sender, args) => search.Focus();
            search.TextChanged += (sender, args) =>
            {
                Array.Clear(sourceScroll, 0, sourceScroll.Length);
                UpdateSearchHint();
                RefreshTiles(true);
            };
            search.GotFocus += (sender, args) => UpdateSearchHint();
            search.LostFocus += (sender, args) => UpdateSearchHint();
            search.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Down) { grid.Focus(); args.Handled = args.SuppressKeyPress = true; }
                if (args.KeyCode == Keys.Enter) { grid.ActivateFirst(); args.Handled = args.SuppressKeyPress = true; }
            };
            sortCaption = LabelOn(library, small, true);
            sortChoice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                IntegralHeight = true, Font = small, BackColor = White, ForeColor = MapStyle.Ink };
            sortChoice.SelectedIndexChanged += (sender, args) => SortTiles();
            library.Controls.Add(sortChoice);
            resident = ButtonOn(library, String.Empty, false);
            resident.TextAlign = ContentAlignment.MiddleLeft;
            resident.Click += (sender, args) =>
            {
                if (data.PinHousehold) BackFromDonor();
                else if (CurrentResidentRequested != null) CurrentResidentRequested();
            };
            kick.Click += (sender, args) => { if (HasKickTarget() && KickResident != null) KickResident(); };
            library.Controls.Add(kick);
            grid = new FamilyGrid(photos, small, emphasis);
            page = LabelOn(library, small, true);
            grid.Activated += key => { SelectFamily(key); if (FamilySelected != null) FamilySelected(key); };
            grid.VisibleRangeChanged += (first, last, total) => page.Text = total == 0 ?
                L("표시할 가족 없음", "No households to show") : String.Format(L("{0}–{1} / {2}가구", "{0}–{1} of {2} households"), first, last, total);
            library.Controls.Add(grid);

            title = LabelOn(profile, hero, false, false);
            familySummary = LabelOn(profile, normal, true, false);
            close = ButtonOn(profile, "×", false);
            RoundControl(close, 18f);
            close.Click += (sender, args) => RequestClose();
            portrait = new PhotoSurface(photos, small);
            profile.Controls.Add(portrait);
            lotCaption = LabelOn(profile, small, true);
            lotName = LabelOn(profile, heading, false, false);
            lotFacts = LabelOn(profile, small, true, false);
            residentFacts = LabelOn(profile, emphasis, false, false);
            moneyCaption = LabelOn(profile, small, true);
            money = LabelOn(profile, emphasis, false, false);
            memberStrip = new FlowLayoutPanel { BackColor = Color.Transparent, FlowDirection = FlowDirection.LeftToRight,
                AutoScroll = true, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false };
            profile.Controls.Add(memberStrip);
            for (int index = 0; index < sections.Length; index++)
            {
                int captured = index;
                sections[index] = ButtonOn(profile, String.Empty, false, true);
                sections[index].Click += (sender, args) => { section = captured; RefreshMember(); };
            }
            infoTitle = LabelOn(profile, emphasis);
            speciesCaption = LabelOn(profile, small, true);
            species = LabelOn(profile, emphasis);
            ageCaption = LabelOn(profile, small, true);
            age = LabelOn(profile, emphasis);
            stateTitle = LabelOn(profile, emphasis);
            status = new TextBox { Multiline = true, BorderStyle = BorderStyle.None, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, Font = normal, BackColor = White, ForeColor = MapStyle.SoftInk };
            profile.Controls.Add(status);
            issues = ButtonOn(profile, String.Empty, false);
            issues.TextAlign = ContentAlignment.MiddleLeft;
            issues.Click += (sender, args) => { if (IssuesRequested != null) IssuesRequested(); };
            use = ButtonOn(profile, String.Empty, true);
            RoundControl(use, 19f);
            use.Click += (sender, args) => { if (UseRequested != null) UseRequested(); };
            library.Paint += (sender, args) =>
            {
                using (var line = new Pen(Line))
                {
                    args.Graphics.DrawLine(line, searchBox.Left, searchBox.Top - 7, searchBox.Right, searchBox.Top - 7);
                    args.Graphics.DrawLine(line, page.Left, page.Top - 3, page.Right, page.Top - 3);
                }
            };
            profile.Paint += (sender, args) =>
            {
                using (var line = new Pen(Line))
                {
                    args.Graphics.DrawLine(line, portrait.Left, memberStrip.Top - 3, issues.Right, memberStrip.Top - 3);
                    args.Graphics.DrawLine(line, portrait.Left, sections[0].Bottom + 2, issues.Right, sections[0].Bottom + 2);
                    args.Graphics.DrawLine(line, issues.Left, issues.Top - 9, issues.Right, issues.Top - 9);
                }
            };
            BuildMemberTools();
            transition.Tick += (sender, args) => MoveDoors();
            ApplyLocale();
            SetDetail(null);
        }

        public void Present(FamilyWorkspaceData value)
        {
            var next = value ?? new FamilyWorkspaceData();
            bool keepDonor = data.PinHousehold && next.PinHousehold && trayDonor != null && detail != null && next.Detail != null &&
                String.Equals(detail.Key, next.Detail.Key, StringComparison.Ordinal);
            if (!keepDonor && trayDonor != null) SetTrayDonor(null);
            data = next;
            bool wasVisible = Visible;
            if (!wasVisible) source = Math.Max(0, Math.Min(2, data.InitialTab));
            ApplyLocale();
            selectedKey = keepDonor ? trayDonor.Key : data.SelectedKey ?? (data.Detail == null ? null : data.Detail.Key);
            lotName.Text = data.LotName ?? L("부지 미선택", "No lot selected");
            lotFacts.Text = data.Context ?? String.Empty;
            residentFacts.Text = String.IsNullOrWhiteSpace(data.CurrentResidentName) ? String.Empty :
                String.Format(L("현재 거주  {0}", "Current resident  {0}"), data.CurrentResidentName);
            resident.Text = data.PinHousehold && data.Detail != null
                ? String.Format(L("이 부지의 가구 · {0}", "Household on this lot · {0}"), data.Detail.Name)
                : String.IsNullOrWhiteSpace(data.CurrentResidentName) ? L("현재 거주 가족 없음", "No current household") :
                    String.Format(L("현재 거주 · {0}   ›", "Current household · {0}   ›"), data.CurrentResidentName);
            resident.AccessibleName = resident.Text;
            resident.Enabled = data.PinHousehold || !String.IsNullOrWhiteSpace(data.CurrentResidentName);
            kick.Present(data.EvictionQueued);
            kick.Visible = HasKickTarget();
            kick.Enabled = HasKickTarget() && !kickBusy;
            SetDetail(data.Detail);
            RefreshTiles(false);
            if (!wasVisible) grid.ScrollOffset = sourceScroll[source];
            SelectFamily(selectedKey);
            grid.Select(selectedKey, !wasVisible && grid.ScrollOffset == 0);
            Visible = true;
            BringToFront();
            LayoutDoors();
            if (!wasVisible || target != 1d) StartMotion(1d, true);
        }

        public void SelectFamily(string key)
        {
            selectedKey = key;
            grid.Select(key, false);
            string residentKey = data.PinHousehold && detail != null ? detail.Key : data.CurrentResidentKey;
            ((FamilyActionButton)resident).FaceColor =
                !String.IsNullOrWhiteSpace(key) && String.Equals(key, residentKey, StringComparison.Ordinal) ? Pale : White;
        }

        public void SetKickBusy(bool active)
        {
            kickBusy = active;
            kick.Enabled = HasKickTarget() && !kickBusy;
        }

        private bool HasKickTarget()
        {
            return data.CanKickResident && !String.IsNullOrWhiteSpace(data.CurrentResidentName) &&
                !String.IsNullOrEmpty(data.CurrentResidentKey) && data.CurrentResidentKey.StartsWith("save:", StringComparison.Ordinal);
        }

        public void SetDetail(FamilyWorkspaceDetail value)
        {
            string previousMember = detail != null && value != null && String.Equals(detail.Key, value.Key, StringComparison.Ordinal) &&
                member != null ? member.Key : null;
            bool sameFamily = detail != null && value != null && String.Equals(detail.Key, value.Key, StringComparison.Ordinal);
            if (!sameFamily) ResetMemberTools();
            detail = value;
            if (!sameFamily) section = 0;
            title.Text = detail == null || String.IsNullOrWhiteSpace(detail.Name) ? L("가족 선택", "Select a household") : detail.Name;
            familySummary.Text = detail == null ? String.Empty : detail.Summary ?? String.Empty;
            portrait.Path = detail == null ? null : detail.ThumbnailPath;
            portrait.Invalidate();
            money.Text = detail == null ? String.Empty : ShowValue(detail.Funds);
            money.Visible = moneyCaption.Visible = detail != null;
            editFunds.Visible = detail != null && detail.CanEditFunds;
            use.Text = detail == null || String.IsNullOrWhiteSpace(detail.UseText) ? L("이 가족 사용", "Use this household") : detail.UseText;
            use.AccessibleName = use.Text;
            use.Enabled = detail != null && detail.CanUse;
            use.Visible = detail != null && !String.IsNullOrWhiteSpace(detail.UseText);
            string issueNote = detail == null ? null : detail.Issues;
            issues.Text = String.IsNullOrWhiteSpace(issueNote) ? L("오류 확인   ›", "Check issues   ›") :
                L("오류 확인   ·   ", "Check issues   ·   ") + issueNote;
            issues.AccessibleName = issues.Text;
            issues.Enabled = detail != null;
            bool tabHadFocus = memberStrip.ContainsFocus;
            foreach (MemberTab tab in memberStrip.Controls.OfType<MemberTab>().ToArray())
            {
                tab.ReleaseTip();
                tab.Dispose();
            }
            var people = detail == null || detail.Members == null ? new FamilyWorkspaceMember[0] : detail.Members.ToArray();
            member = people.FirstOrDefault(item => item.Key == previousMember) ?? people.FirstOrDefault();
            if (member != null && !member.IsAdded) lastOriginalMember = member.Key;
            foreach (FamilyWorkspaceMember person in people)
            {
                FamilyWorkspaceMember captured = person;
                var tab = new MemberTab(this, person, CanRemoveMember(person));
                memberStrip.Controls.Add(tab);
                tab.SelectButton.Click += (sender, args) =>
                {
                    if (trayDonor != null) BackFromDonor();
                    member = captured;
                    if (!captured.IsAdded) lastOriginalMember = captured.Key;
                    RefreshMember();
                    if (MemberSelected != null) MemberSelected(captured.Key);
                };
            }
            if (inlineGenealogy != null && !people.Any(item => item.IsAdded && item.Key == inlineMemberKey)) CloseInlineGenealogy();
            RefreshMember();
            LayoutDoors();
            if (sameFamily && previousMember != null)
            {
                MemberTab selected = SelectedMemberTab();
                if (selected != null) {
                    memberStrip.ScrollControlIntoView(selected);
                    if (tabHadFocus) selected.SelectButton.Focus();
                }
            }
        }

        public void HideWorkspace(bool animate = true)
        {
            if (!Visible || (animate && target == 0d && transition.Enabled)) return;
            sourceScroll[source] = grid.ScrollOffset;
            ResetMemberTools();
            StartMotion(0d, animate);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (Visible && keyData == Keys.Escape) { if (!TryBackFromInline()) RequestClose(); return true; }
            if (Visible && keyData == (Keys.Control | Keys.F))
            {
                if (trayMemberPicker.Visible) trayMemberPicker.FocusSearch();
                else if (!InlineGenealogyVisible) { search.Focus(); search.SelectAll(); }
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (transition != null && transition.Enabled) FinishMotion();
            if (grid != null) LayoutDoors();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (grid != null) LayoutDoors();
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            RelayoutForDpi();
        }

        internal void RelayoutForDpi()
        {
            if (grid == null) return;
            if (transition.Enabled) FinishMotion();
            LayoutDoors();
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                transition.Dispose();
                if (doorBackdrop != null) doorBackdrop.Dispose();
                memberTips.Dispose();
                if (photos != null) photos.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                foreach (Font font in new[] { normal, small, emphasis, heading, hero }) if (font != null) font.Dispose();
            }
        }

        private void RequestClose()
        {
            if (CloseRequested != null) CloseRequested();
            HideWorkspace();
        }

        private void ApplyLocale()
        {
            UpdateFonts();
            libraryTitle.Text = L("가족 선택", "Choose a household");
            sources[0].Text = "Tray";
            sources[1].Text = L("내 라이브러리", "My Library");
            sources[2].Text = "ALL";
            grid.AccessibleName = L("가족 썸네일", "Household thumbnails");
            search.AccessibleName = hint.Text = L("가족명 또는 심 이름 검색", "Search households or Sims");
            sortCaption.Text = L("정렬", "Sort by");
            sortChoice.AccessibleName = L("가족 목록 정렬", "Sort the household list");
            sortChoice.AccessibleDescription = L("수정일은 Tray 가족 파일을 마지막으로 수정한 시각입니다.",
                "File modified is the last modification time of the Tray household file.");
            sortChoice.BeginUpdate();
            sortChoice.Items.Clear();
            sortChoice.Items.AddRange(new object[] {
                L("이름 오름차순", "Name ascending"), L("이름 내림차순", "Name descending"),
                L("파일 수정일 최신순", "File modified: newest"), L("파일 수정일 오래된 순", "File modified: oldest")
            });
            sortChoice.SelectedIndex = sortOrder;
            sortChoice.EndUpdate();
            close.AccessibleName = L("가족 선택 닫기", "Close household selection");
            portrait.AccessibleName = L("가족 사진", "Household photo");
            lotCaption.Text = L("입주 대상", "Destination lot");
            moneyCaption.Text = L("선택한 가족의 자금", "Selected household funds");
            sections[0].Text = L("상태", "Status");
            sections[1].Text = L("스킬", "Skills");
            sections[2].Text = L("관계", "Relationships");
            sections[3].Text = L("특성", "Traits");
            infoTitle.Text = L("심 정보", "Sim details");
            speciesCaption.Text = L("종족", "Species");
            ageCaption.Text = L("연령", "Age");
            LocalizeMemberTools();
            UpdateSearchHint();
        }

        private void CreateFonts()
        {
            englishFonts = EditorLocale.English;
            normal = MapStyle.CreateFont(11f, FontStyle.Regular);
            small = MapStyle.CreateFont(10f, FontStyle.Regular);
            emphasis = MapStyle.CreateFont(11f, FontStyle.Bold);
            heading = MapStyle.CreateFont(19f, FontStyle.Bold);
            hero = MapStyle.CreateFont(23f, FontStyle.Bold);
        }

        private void UpdateFonts()
        {
            if (englishFonts == EditorLocale.English) return;
            Font[] previous = { normal, small, emphasis, heading, hero };
            CreateFonts();
            normal = KeepEquivalentFont(previous[0], normal);
            small = KeepEquivalentFont(previous[1], small);
            emphasis = KeepEquivalentFont(previous[2], emphasis);
            heading = KeepEquivalentFont(previous[3], heading);
            hero = KeepEquivalentFont(previous[4], hero);
            Font[] current = { normal, small, emphasis, heading, hero };
            foreach (Control panel in new Control[] { library, profile, memberStrip, searchBox })
            {
                foreach (Control control in panel.Controls)
                {
                    int match = Array.IndexOf(previous, control.Font);
                    if (match >= 0) control.Font = current[match];
                }
            }
            grid.SetFonts(small, emphasis);
            portrait.SetFont(small);
            UpdateMemberToolFonts();
            for (int i = 0; i < previous.Length; i++)
                if (!Object.ReferenceEquals(previous[i], current[i])) previous[i].Dispose();
        }

        private static Font KeepEquivalentFont(Font previous, Font current)
        {
            if (!previous.Equals(current)) return current;
            current.Dispose();
            return previous;
        }

        private void UpdateSearchHint()
        {
            hint.Visible = !search.Focused && search.TextLength == 0;
        }

        private void ChangeSource(int next)
        {
            if (source == next) return;
            sourceScroll[source] = grid.ScrollOffset;
            source = next;
            RefreshTiles(false);
            grid.ScrollOffset = sourceScroll[source];
        }

        private void SortTiles()
        {
            int order = sortChoice.SelectedIndex;
            if (order < 0 || order == sortOrder) return;
            bool reveal = grid.IsSelectionInView;
            sortOrder = order;
            RefreshTiles(false);
            if (reveal) grid.Select(selectedKey, true);
        }

        private void RefreshTiles(bool reset)
        {
            if (grid == null) return;
            string needle = search.Text.Trim();
            var families = data.Families ?? new List<FamilyWorkspaceTile>();
            var filtered = families.Where(item => item != null && (source != 1 || item.InMyLibrary) &&
                (source != 0 || !item.InMyLibrary && !String.IsNullOrWhiteSpace(item.Key) && !item.Key.StartsWith("save:", StringComparison.Ordinal)) &&
                (needle.Length == 0 || Matches(item.Name, needle) || Matches(item.SearchText, needle)));
            StringComparer names = StringComparer.CurrentCultureIgnoreCase;
            IOrderedEnumerable<FamilyWorkspaceTile> ordered;
            switch (sortOrder)
            {
                case 1: ordered = filtered.OrderByDescending(item => item.Name, names); break;
                case 2:
                    ordered = filtered.OrderByDescending(item => item.LastWriteTimeUtc.HasValue)
                        .ThenByDescending(item => item.LastWriteTimeUtc).ThenBy(item => item.Name, names);
                    break;
                case 3:
                    ordered = filtered.OrderByDescending(item => item.LastWriteTimeUtc.HasValue)
                        .ThenBy(item => item.LastWriteTimeUtc).ThenBy(item => item.Name, names);
                    break;
                default: ordered = filtered.OrderBy(item => item.Name, names); break;
            }
            var visible = ordered.ThenBy(item => item.Key, StringComparer.Ordinal).ToList();
            count.Text = String.Format(L("{0}가구", "{0} households"), visible.Count);
            for (int index = 0; index < sources.Length; index++) MarkOption(sources[index], index == source);
            grid.LoadRows(visible, selectedKey, reset);
        }

        private static bool Matches(string haystack, string needle)
        {
            return !String.IsNullOrEmpty(haystack) && haystack.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private void RefreshMember()
        {
            for (int index = 0; index < sections.Length; index++) MarkOption(sections[index], index == section);
            foreach (MemberTab tab in memberStrip.Controls.OfType<MemberTab>())
                MarkOption(tab.SelectButton, Object.ReferenceEquals(tab.Person, member));
            infoTitle.Visible = speciesCaption.Visible = species.Visible = ageCaption.Visible = age.Visible = section == 0 && member != null;
            species.Text = ShowValue(member == null ? null : member.Species);
            age.Text = ShowValue(member == null ? null : member.Age);
            stateTitle.Text = section == 0 ? L("플레이 상태", "Play status") : sections[section].Text;
            string subject = member == null ? null : new[] { member.Status, member.Skills, member.Relations, member.Traits }[section];
            if (section == 0 && member != null && !String.IsNullOrWhiteSpace(member.Summary))
                subject = String.IsNullOrWhiteSpace(subject) ? member.Summary : member.Summary + Environment.NewLine + subject;
            status.Text = member == null ? L("구성원 정보 없음", "No member details") : ShowValue(subject);
            status.AccessibleName = stateTitle.Text;
            status.ScrollBars = section == 0 && status.Lines.Length <= 4 && status.TextLength < 160 ? ScrollBars.None : ScrollBars.Vertical;
            RefreshMemberTools();
            LayoutDoors();
        }

        private void StartMotion(double end, bool animate)
        {
            transition.Stop();
            initial = openness;
            target = end;
            if (!animate || !SystemInformation.IsMenuAnimationEnabled || Math.Abs(target - openness) < 0.001 || CaptureBackdrop == null)
            {
                FinishMotion();
                return;
            }
            doorFrames.BeginFrame(openness, (graphics, clip, progress) => UiSlideLayer.PaintMap(graphics, doorBackdrop, ClientSize));
            if (doorBackdrop != null) doorBackdrop.Dispose();
            doorBackdrop = CaptureBackdrop();
            if (doorBackdrop == null) { FinishMotion(); return; }
            doorFrames.CapturePart(library, new Point(-library.Right, 0), library.CornerRadius);
            doorFrames.CapturePart(profile, new Point(Width - profile.Left, 0), profile.CornerRadius);
            var previous = Region;
            Region = null;
            if (previous != null) previous.Dispose();
            doorFrames.ShowFrames();
            duration = Math.Max(1, (int)((target == 1d ? 500 : 350) * Math.Abs(target - initial)));
            elapsed.Restart();
            transition.Start();
        }

        private void MoveDoors()
        {
            double progress = Math.Min(1d, elapsed.Elapsed.TotalMilliseconds / duration);
            openness = initial + (target - initial) * (progress * progress * (3d - 2d * progress));
            if (progress >= 1d) FinishMotion();
            else doorFrames.PaintFrame(openness);
        }

        private void FinishMotion()
        {
            transition.Stop();
            openness = target;
            if (target == 0d) Visible = false;
            doorFrames.EndFrames();
            if (doorBackdrop != null) { doorBackdrop.Dispose(); doorBackdrop = null; }
            LayoutDoorFrame();
            if (target == 0d && Closed != null) Closed();
        }

        private void LayoutDoors()
        {
            if (Width < 2 || Height < 2 || grid == null) return;
            LayoutDoorFrame();
            int dpi = MapStyle.DeviceDpi(this);
            using (Graphics graphics = IsHandleCreated ? CreateGraphics() : null) LayoutContents(graphics, dpi);
        }

        private void LayoutContents(IDeviceContext graphics, int dpi)
        {
            Func<int, int> px = logical => MapStyle.PixelsAtDpi(logical, dpi);
            int lw = library.Width, lh = library.Height, rw = profile.Width, rh = profile.Height;
            if (lw < 140 || rw < 200 || rh < 200) return;
            int captionLine = MeasureLine(graphics, small, dpi);
            int bodyLine = MeasureLine(graphics, normal, dpi);
            int boldLine = MeasureLine(graphics, emphasis, dpi);
            grid.SetMetrics(dpi, captionLine, boldLine);
            int lpad = Math.Min(px(23), Math.Max(px(12), lw / 18));
            int content = lw - 2 * lpad;
            int countWidth = Math.Min(content / 2, Math.Max(px(109), Measure(graphics, count.Text, small, Size.Empty, SingleLine).Width + px(6)));
            int titleWidth = content - countWidth;
            libraryTitle.SetBounds(lpad, px(15), titleWidth, WrappedHeight(graphics, libraryTitle, titleWidth, px(45), dpi));
            count.SetBounds(lw - lpad - countWidth, px(23), countWidth, Math.Max(px(32), captionLine + px(6)));
            SetStrip(sources, lpad, libraryTitle.Bottom + px(1), content, Math.Max(px(36), boldLine + px(9)));
            searchBox.SetBounds(lpad, sources[0].Bottom + px(8), content, Math.Max(px(38), search.PreferredHeight + px(12)));
            int searchWidth = Math.Max(1, content - px(26));
            search.SetBounds(px(13), Math.Max(px(5), (searchBox.Height - search.PreferredHeight) / 2), searchWidth, search.PreferredHeight);
            hint.SetBounds(px(13), 0, searchWidth, searchBox.Height);
            int sortWidth = Math.Min(content / 2, Math.Max(px(52), Measure(graphics, sortCaption.Text, small, Size.Empty, SingleLine).Width + px(3)));
            sortCaption.SetBounds(lpad + px(3), searchBox.Bottom + px(5), sortWidth, Math.Max(px(27), sortChoice.PreferredHeight + px(2)));
            sortChoice.SetBounds(sortCaption.Right + px(2), sortCaption.Top + px(1), Math.Max(1, Math.Min(px(205), content - sortWidth - px(5))), sortChoice.PreferredHeight);
            int residentHeight = Math.Max(px(33), boldLine + px(10));
            int residentWidth = content;
            int residentY = sortCaption.Bottom + px(1);
            if (HasKickTarget())
            {
                int kickSize = Math.Max(px(31), boldLine + px(8));
                int measured = Measure(graphics, resident.Text, emphasis, Size.Empty, SingleLine).Width + px(12);
                residentWidth = Math.Max(1, Math.Min(content - kickSize - px(6), measured));
                kick.SetBounds(lpad + residentWidth + px(6), residentY + (residentHeight - kickSize) / 2, kickSize, kickSize);
            }
            resident.SetBounds(lpad, residentY, residentWidth, residentHeight);
            int gridTop = resident.Bottom + px(5);
            int footerHeight = Math.Max(px(29), captionLine + px(8));
            page.SetBounds(lpad, lh - footerHeight - px(11), content, footerHeight);
            grid.SetBounds(lpad, gridTop, content, Math.Max(1, page.Top - gridTop - px(3)));

            int pad = Math.Min(px(30), Math.Max(px(16), rw / 23));
            int bodyWidth = rw - 2 * pad;
            int photoWidth = (int)(bodyWidth * 0.49);
            int metaLeft = pad + photoWidth + Math.Min(px(27), pad);
            int metaWidth = Math.Max(1, rw - metaLeft - pad);
            int closeWidth = Math.Max(px(42), boldLine + px(12));
            int familyTitleWidth = Math.Max(1, bodyWidth - closeWidth - px(11) - (undoDraft.Visible ? closeWidth + px(5) : 0));
            title.SetBounds(pad, px(13), familyTitleWidth, WrappedHeight(graphics, title, familyTitleWidth, px(44), dpi));
            familySummary.SetBounds(pad, title.Bottom + px(3), familyTitleWidth,
                WrappedHeight(graphics, familySummary, familyTitleWidth, Math.Max(px(24), bodyLine + px(4)), dpi));
            int photoTop = familySummary.Bottom + px(12);
            int photoHeight = Math.Max(px(116), Math.Min(px(310), (int)(rh * 0.304)) - Math.Max(0, photoTop - px(96)));
            close.SetBounds(rw - pad - closeWidth, px(18), closeWidth, Math.Max(px(39), boldLine + px(10)));
            undoDraft.SetBounds(close.Left - closeWidth - px(5), close.Top, closeWidth, close.Height);
            portrait.SetBounds(pad, photoTop, photoWidth, photoHeight);
            int metaGap = Math.Min(px(15), Math.Max(0, (photoHeight - px(173)) / 6));
            lotCaption.SetBounds(metaLeft, photoTop + px(5), metaWidth, Math.Max(px(22), captionLine + px(4)));
            lotName.SetBounds(metaLeft, lotCaption.Bottom + metaGap / 2, metaWidth, WrappedHeight(graphics, lotName, metaWidth, px(32), dpi));
            lotFacts.SetBounds(metaLeft, lotName.Bottom + metaGap / 2, metaWidth, WrappedHeight(graphics, lotFacts, metaWidth, px(35), dpi));
            residentFacts.SetBounds(metaLeft, lotFacts.Bottom, metaWidth,
                WrappedHeight(graphics, residentFacts, metaWidth, Math.Max(px(26), boldLine + px(4)), dpi));
            moneyCaption.SetBounds(metaLeft, residentFacts.Bottom + metaGap, metaWidth, Math.Max(px(22), captionLine + px(4)));
            int fundsButtonSize = Math.Max(px(32), boldLine + px(8));
            int fundsGap = px(8);
            int amountWidth = Math.Max(px(100), Measure(graphics, money.Text, money.Font, Size.Empty, SingleLine).Width + px(8));
            bool fundsButtonBelow = editFunds.Visible && amountWidth + fundsGap + fundsButtonSize > metaWidth;
            int amountHeight = Math.Max(fundsButtonSize, amountWidth > metaWidth ? 2 * boldLine + px(3) : boldLine + px(5));
            money.SetBounds(metaLeft, moneyCaption.Bottom, Math.Min(metaWidth, amountWidth), amountHeight);
            if (fundsButtonBelow)
                editFunds.SetBounds(money.Left, money.Bottom + px(3), fundsButtonSize, fundsButtonSize);
            else
                editFunds.SetBounds(money.Right + fundsGap, money.Top + (money.Height - fundsButtonSize) / 2, fundsButtonSize, fundsButtonSize);
            int fundsBottom = editFunds.Visible ? Math.Max(money.Bottom, editFunds.Bottom) : money.Bottom;
            int memberY = Math.Max(portrait.Bottom + px(15), fundsBottom + px(8));
            int memberHeight = Math.Max(px(34), boldLine + px(9));
            memberY = LayoutRosterActions(pad, memberY, bodyWidth, memberHeight);
            int memberAreaWidth = bodyWidth;
            memberStrip.SetBounds(pad, memberY, memberAreaWidth, memberHeight + px(10));
            int members = memberStrip.Controls.Count;
            if (members > 0)
            {
                int span = Math.Max(px(115), Math.Min(px(157), (memberAreaWidth - px(5) * members) / members));
                foreach (MemberTab tab in memberStrip.Controls.OfType<MemberTab>())
                {
                    int fullName = Measure(graphics, tab.SelectButton.Text, emphasis, Size.Empty, SingleLine).Width + px(14) + tab.RemoveWidth(memberHeight);
                    tab.SetSize(Math.Max(span, Math.Min(px(250), fullName)), memberHeight);
                }
            }
            SetStrip(sections, pad, memberStrip.Bottom + px(3), Math.Min(Math.Max(px(430), boldLine * 24), bodyWidth), Math.Max(px(36), boldLine + px(9)));
            int infoY = sections[0].Bottom + px(13);
            int infoWidth = Math.Max(1, (bodyWidth - px(30)) / 2);
            int statusX = section == 0 && member != null ? pad + infoWidth + px(30) : pad;
            int infoHeading = Math.Max(px(26), boldLine + px(4));
            int metaLine = Math.Max(px(24), Math.Max(captionLine, boldLine) + px(4));
            int statsY = infoY + infoHeading + px(5);
            int infoCaptionWidth = Math.Min(infoWidth / 2, Math.Max(px(75),
                Math.Max(Measure(graphics, speciesCaption.Text, small, Size.Empty, SingleLine).Width,
                    Measure(graphics, ageCaption.Text, small, Size.Empty, SingleLine).Width) + px(5)));
            infoTitle.SetBounds(pad, infoY, infoWidth, infoHeading);
            speciesCaption.SetBounds(pad, statsY, infoCaptionWidth, metaLine);
            int infoValueWidth = Math.Max(1, infoWidth - infoCaptionWidth - px(3));
            species.SetBounds(pad + infoCaptionWidth + px(3), statsY, infoValueWidth, metaLine);
            ageCaption.SetBounds(pad, statsY + metaLine + px(2), infoCaptionWidth, metaLine);
            age.SetBounds(pad + infoCaptionWidth + px(3), statsY + metaLine + px(2), infoValueWidth, metaLine);
            stateTitle.SetBounds(statusX, infoY, rw - pad - statusX, infoHeading);
            int issuesHeight = Math.Max(px(38), boldLine + px(12));
            issues.SetBounds(pad, rh - issuesHeight - px(17), bodyWidth, issuesHeight);
            int useHeight = Math.Max(px(43), boldLine + px(12));
            int useWidth = Math.Min(bodyWidth / 2, Math.Max(px(164), Measure(graphics, use.Text, emphasis, Size.Empty, SingleLine).Width + px(26)));
            use.SetBounds(rw - pad - useWidth, issues.Top - useHeight - px(19), useWidth, useHeight);
            int detailsHeight = Math.Max(bodyLine + px(6), LayoutMemberTools(pad, bodyWidth, statsY, boldLine) - statsY - px(4));
            if (status.ScrollBars == ScrollBars.None) {
                int visibleLines = Math.Max(1, status.Lines.Length);
                int fullHeight = (bodyLine + px(2)) * visibleLines + px(7);
                int available = Math.Max(bodyLine + px(7), (use.Visible ? use.Top : issues.Top) - statsY - px(10));
                detailsHeight = Math.Min(available, fullHeight);
            }
            status.SetBounds(statusX, statsY, rw - pad - statusX, detailsHeight);
            LayoutTrayDonor(pad, memberStrip.Bottom + px(2), bodyWidth, issues.Top, boldLine);
        }

        private static int WrappedHeight(IDeviceContext graphics, Label label, int width, int minimum, int dpi)
        {
            int metric = Measure(graphics, "가Ag", label.Font, Size.Empty, SingleLine).Height;
            int lineHeight = MeasureLine(graphics, label.Font, dpi);
            float ratio = (float)lineHeight / Math.Max(1, metric);
            bool wraps = label.Text.IndexOfAny(new[] { '\r', '\n' }) >= 0 ||
                Measure(graphics, label.Text, label.Font, Size.Empty, SingleLine).Width * ratio > width;
            return Math.Max(minimum, lineHeight * (wraps ? 2 : 1) + MapStyle.PixelsAtDpi(3, dpi));
        }

        private static int MeasureLine(IDeviceContext graphics, Font font, int dpi)
        {
            // The native text DC can report system-DPI metrics while a window is moving monitors.
            int minimum = (int)Math.Ceiling(font.GetHeight(dpi)) + Math.Max(2, dpi / 48);
            return Math.Max(minimum, Measure(graphics, "가Ag", font, Size.Empty, SingleLine).Height);
        }

        private static Size Measure(IDeviceContext graphics, string text, Font font, Size available, TextFormatFlags flags)
        {
            return graphics == null ? TextRenderer.MeasureText(text, font, available, flags) : TextRenderer.MeasureText(graphics, text, font, available, flags);
        }

        private void LayoutDoorFrame()
        {
            if (ClientSize.Width < 2 || ClientSize.Height < 2 || transition.Enabled) return;
            int dpi = MapStyle.DeviceDpi(this);
            int inset = Math.Max(MapStyle.PixelsAtDpi(8, dpi), Math.Min(MapStyle.PixelsAtDpi(15, dpi), Width / 85));
            int gap = Math.Max(MapStyle.PixelsAtDpi(8, dpi), inset - MapStyle.PixelsAtDpi(3, dpi));
            int left = Math.Max(1, Math.Min(MapStyle.PixelsAtDpi(500, dpi), (int)(Width * 0.348)) - inset);
            int right = Math.Max(1, Width - inset * 2 - gap - left);
            int height = Math.Max(1, Height - inset * 2);
            int leftX = inset, rightX = inset + left + gap;
            if (doorRegionDpi == dpi && Region != null && library.Bounds == new Rectangle(leftX, inset, left, height) &&
                profile.Bounds == new Rectangle(rightX, inset, right, height)) return;
            library.SetBounds(leftX, inset, left, height);
            profile.SetBounds(rightX, inset, right, height);
            doorRegionDpi = dpi;
            using (var a = MapStyle.Round(library.Bounds, library.CornerRadius))
            using (var b = MapStyle.Round(profile.Bounds, profile.CornerRadius))
            {
                var clipped = new Region(a);
                clipped.Union(b);
                clipped.Intersect(ClientRectangle);
                Region previous = Region;
                Region = clipped;
                if (previous != null) previous.Dispose();
            }
        }

        private static void SetStrip(Button[] group, int x, int y, int width, int height)
        {
            for (int i = 0; i < group.Length; i++)
            {
                int first = x + i * width / group.Length;
                int next = x + (i + 1) * width / group.Length;
                group[i].SetBounds(first, y, next - first, height);
            }
        }

        private Label LabelOn(Control owner, Font font, bool muted = false, bool singleLine = true)
        {
            var label = new Label { ForeColor = muted ? MapStyle.SoftInk : MapStyle.Ink, Font = font,
                BackColor = Color.Transparent, AutoEllipsis = singleLine, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
            if (!singleLine) label.TextAlign = ContentAlignment.TopLeft;
            owner.Controls.Add(label);
            return label;
        }

        private Button ButtonOn(Control owner, string name, bool primary, bool option = false)
        {
            Button button = option ? (Button)new OptionButton() : new FamilyActionButton();
            button.Text = name;
            button.Font = emphasis;
            button.ForeColor = primary ? Color.White : MapStyle.Ink;
            var face = primary ? ActionFill : White;
            var action = button as FamilyActionButton;
            if (action == null) button.BackColor = face;
            else action.FaceColor = face;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.UseMnemonic = false;
            button.AutoEllipsis = true;
            button.Margin = new Padding(0, 0, 4, 0);
            button.Cursor = Cursors.Hand;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(60, 64, 69) : Pale;
            button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(26, 28, 31) : Color.FromArgb(225, 228, 231);
            owner.Controls.Add(button);
            return button;
        }

        private static void MarkOption(Button button, bool active)
        {
            button.ForeColor = MapStyle.Ink;
            var option = button as OptionButton;
            if (option == null) button.BackColor = active ? Pale : White;
            else { option.Selected = active; button.Invalidate(); }
        }

        private sealed class OptionButton : Button
        {
            public bool Selected;
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (!Selected || Width < 12) return;
                using (var brush = new SolidBrush(SelectionEdge))
                    e.Graphics.FillRectangle(brush, 7, Height - 3, Width - 14, 2);
            }
        }

        private class FamilyActionButton : UiShapeButton
        {
            private Color face = White;
            private bool hot, pressed;
            internal float CornerRadius = 8;

            internal Color FaceColor
            {
                get { return face; }
                set { if (face != value) { face = value; Invalidate(); } }
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width <= 2 || Height <= 2) return;
                var graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
                var color = !Enabled ? Pale : pressed && !FlatAppearance.MouseDownBackColor.IsEmpty ?
                    FlatAppearance.MouseDownBackColor : hot && !FlatAppearance.MouseOverBackColor.IsEmpty ?
                    FlatAppearance.MouseOverBackColor : face;
                using (var shape = MapStyle.Round(bounds, MapStyle.DevicePixels(this, CornerRadius)))
                using (var fill = new SolidBrush(color)) {
                    graphics.FillPath(fill, shape);
                    if (Focused && ShowFocusCues)
                        using (var edge = new Pen(SelectionEdge, Math.Max(1f, MapStyle.DevicePixels(this, 1f))))
                            graphics.DrawPath(edge, shape);
                }
                if (Text.Length == 0) return;
                int inset = Math.Min((Width - 1) / 2, MapStyle.Pixels(this, 4));
                TextRenderer.DrawText(graphics, Text, Font, Rectangle.Inflate(ClientRectangle, -inset, 0),
                    Enabled ? ForeColor : MapStyle.SoftInk, SingleLine | TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping |
                    TextFormatFlags.PreserveGraphicsTranslateTransform);
            }

            protected override void OnMouseEnter(EventArgs args) { hot = true; Invalidate(); base.OnMouseEnter(args); }
            protected override void OnMouseLeave(EventArgs args) { hot = pressed = false; Invalidate(); base.OnMouseLeave(args); }
            protected override void OnMouseDown(MouseEventArgs args) { pressed = args.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(args); }
            protected override void OnMouseUp(MouseEventArgs args) { pressed = false; Invalidate(); base.OnMouseUp(args); }
        }

        private static void RoundControl(Control control, float radius)
        {
            var action = control as FamilyActionButton;
            if (action != null)
            {
                action.CornerRadius = radius;
                return;
            }
            control.SizeChanged += (sender, args) =>
            {
                if (control.Width <= 1 || control.Height <= 1) return;
                using (var shape = MapStyle.Round(control.ClientRectangle,
                    Math.Min(MapStyle.DevicePixels(control, radius), control.Height / 2f)))
                {
                    Region previous = control.Region;
                    control.Region = new Region(shape);
                    if (previous != null) previous.Dispose();
                }
            };
        }

        private static string ShowValue(string value) { return String.IsNullOrWhiteSpace(value) ? L("미확인", "Unknown") : value; }
        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }

        internal sealed class DoorPanel : Panel
        {
            private readonly Color? surface;
            internal float CornerRadius { get { return MapStyle.DevicePixels(this, 24); } }

            public DoorPanel(Color? surface = null)
            {
                this.surface = surface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
                BackColor = surface ?? White;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width <= 2 || Height <= 2) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = MapStyle.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), CornerRadius))
                using (Brush fill = surface.HasValue ? (Brush)new SolidBrush(surface.Value) :
                    new LinearGradientBrush(ClientRectangle, Color.White, Color.FromArgb(246, 247, 248), LinearGradientMode.Vertical))
                using (var edge = new Pen(Line, Math.Max(1f, MapStyle.DevicePixels(this, .85f))))
                {
                    e.Graphics.FillPath(fill, shape);
                    e.Graphics.DrawPath(edge, shape);
                }
                base.OnPaint(e);
            }
        }

        private sealed class PhotoSurface : Control
        {
            private readonly PhotoCache photos;
            private Font small;
            public string Path;
            public bool Individual;

            public PhotoSurface(PhotoCache photos, Font small)
            {
                this.photos = photos;
                this.small = small;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.Opaque, false);
                BackColor = Color.Transparent;
            }

            public void SetFont(Font value) { small = value; Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 3 || Height < 3) return;
                Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);
                var image = photos.Get(Path);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = MapStyle.Round(bounds, MapStyle.DevicePixels(this, 15)))
                using (var fill = new SolidBrush(White))
                using (var border = new Pen(Line, Math.Max(1f, MapStyle.DevicePixels(this, .75f))))
                {
                    e.Graphics.FillPath(fill, shape);
                    if (image != null) DrawPhoto(e.Graphics, image, bounds, shape, false);
                    else
                    {
                        string message = photos.IsLoading(Path) ? L("사진 불러오는 중", "Loading photo") :
                            Individual ? L("개별 사진 없음", "No Sim photo") : L("가족 사진 없음", "No household photo");
                        TextRenderer.DrawText(e.Graphics, message, small, bounds, MapStyle.SoftInk, SingleLine | TextFormatFlags.HorizontalCenter);
                    }
                    e.Graphics.DrawPath(border, shape);
                }
            }
        }

        private static void DrawPhoto(Graphics graphics, Image image, Rectangle box, GraphicsPath clip, bool cover)
        {
            UiPaint.DrawPhoto(graphics, image, box, clip, !cover);
        }

        private sealed class FamilyGrid : Control
        {
            private const int Columns = 3;
            private readonly VScrollBar bar = new VScrollBar { TabStop = false };
            private readonly PhotoCache photos;
            private Font small, emphasis;
            private List<FamilyWorkspaceTile> rows = new List<FamilyWorkspaceTile>();
            private string selected;
            private int cursor = -1;
            private int scrolling;
            private int labelLine, badgeLine, layoutDpi = MapStyle.LogicalDpi;
            public event Action<string> Activated;
            public event Action<int, int, int> VisibleRangeChanged;

            public FamilyGrid(PhotoCache photos, Font small, Font emphasis)
            {
                this.photos = photos;
                this.small = small;
                this.emphasis = emphasis;
                badgeLine = small.Height;
                labelLine = Math.Max(badgeLine, emphasis.Height);
                TabStop = true;
                BackColor = White;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw |
                    ControlStyles.Selectable, true);
                bar.ValueChanged += (sender, args) => { scrolling = bar.Value; Report(); Invalidate(); };
                Controls.Add(bar);
            }

            private int Px(int logical) { return MapStyle.PixelsAtDpi(logical, layoutDpi); }
            private int Gap { get { return Px(6); } }
            private int TileWidth { get { return Math.Max(1, (Width - Px(19) - Gap * (Columns - 1)) / Columns); } }
            private int PhotoHeight { get { return Math.Max(Px(24), (int)(TileWidth * 0.59)); } }
            private int RowHeight { get { return PhotoHeight + labelLine * 2 + Px(8); } }
            private int RowCount { get { return (rows.Count + Columns - 1) / Columns; } }
            public int ScrollOffset { get { return scrolling; } set { SetScroll(value); } }
            public bool IsSelectionInView
            {
                get
                {
                    if (String.IsNullOrEmpty(selected)) return false;
                    int index = rows.FindIndex(item => item.Key == selected);
                    return index >= 0 && BoundsFor(index).IntersectsWith(ClientRectangle);
                }
            }

            public void SetFonts(Font text, Font selectedText) { small = text; emphasis = selectedText; ResizeBar(); Invalidate(); }

            public void SetMetrics(int dpi, int regular, int bold)
            {
                int next = Math.Max(regular, bold);
                if (layoutDpi == dpi && badgeLine == regular && labelLine == next) return;
                int firstRow = scrolling / RowHeight;
                layoutDpi = dpi;
                badgeLine = regular;
                labelLine = next;
                scrolling = firstRow * RowHeight;
                ResizeBar();
            }

            public void LoadRows(List<FamilyWorkspaceTile> items, string selection, bool reset)
            {
                rows = items;
                selected = selection;
                int found = rows.FindIndex(item => item.Key == selection);
                cursor = found >= 0 ? found : (items.Count > 0 ? 0 : -1);
                if (reset) scrolling = 0;
                ResizeBar();
                Invalidate();
            }

            public void Select(string key, bool scroll)
            {
                selected = key;
                int index = rows.FindIndex(item => item.Key == key);
                if (index >= 0)
                {
                    cursor = index;
                    if (scroll) BringIndexIntoView();
                }
                Invalidate();
            }

            public void ActivateFirst()
            {
                if (rows.Count > 0) Activate(0);
            }

            protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); ResizeBar(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override bool IsInputKey(Keys keyData)
            {
                Keys code = keyData & Keys.KeyCode;
                return code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down ||
                    code == Keys.PageUp || code == Keys.PageDown || code == Keys.Enter || code == Keys.Home || code == Keys.End ||
                    base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (rows.Count == 0) return;
                int next = cursor;
                switch (e.KeyCode)
                {
                    case Keys.Left: next--; break;
                    case Keys.Right: next++; break;
                    case Keys.Up: next -= Columns; break;
                    case Keys.Down: next += Columns; break;
                    case Keys.Home: next = 0; break;
                    case Keys.End: next = rows.Count - 1; break;
                    case Keys.PageUp: next -= Columns * Math.Max(1, Height / RowHeight); break;
                    case Keys.PageDown: next += Columns * Math.Max(1, Height / RowHeight); break;
                    case Keys.Space:
                    case Keys.Enter:
                        Activate(Math.Max(0, cursor)); e.SuppressKeyPress = true; return;
                    default: return;
                }
                cursor = Math.Max(0, Math.Min(rows.Count - 1, next));
                AccessibleDescription = rows[cursor].Name;
                BringIndexIntoView();
                e.SuppressKeyPress = true;
                Invalidate();
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                SetScroll(scrolling - (e.Delta * RowHeight / 120));
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || e.X >= Width - Px(16)) return;
                int col = e.X / (TileWidth + Gap), row = (e.Y + scrolling) / RowHeight;
                int index = row * Columns + col;
                if (col >= Columns || index < 0 || index >= rows.Count || !BoundsFor(index).Contains(e.Location)) return;
                Focus();
                Activate(index);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (TileWidth < 18) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (rows.Count == 0)
                {
                    TextRenderer.DrawText(e.Graphics, L("일치하는 가족 없음", "No matching households"), small,
                        ClientRectangle, MapStyle.SoftInk, SingleLine | TextFormatFlags.HorizontalCenter);
                    return;
                }
                int first = Math.Max(0, (scrolling + e.ClipRectangle.Top) / RowHeight) * Columns;
                int last = Math.Min(rows.Count, ((scrolling + e.ClipRectangle.Bottom) / RowHeight + 1) * Columns);
                for (int i = first; i < last; i++) DrawTile(e.Graphics, i);
            }

            private void DrawTile(Graphics graphics, int index)
            {
                FamilyWorkspaceTile item = rows[index];
                Rectangle tile = BoundsFor(index);
                int inset = Px(3);
                Rectangle photo = new Rectangle(tile.X + inset, tile.Y + inset, tile.Width - inset * 2, PhotoHeight);
                bool active = item.Key == selected, focus = Focused && cursor == index;
                using (var tileShape = MapStyle.Round(RectangleF.Inflate(tile, -.5f, -.5f), Px(12)))
                using (var photoShape = MapStyle.Round(photo, Px(9)))
                using (var backing = new SolidBrush(active ? Pale : White))
                using (var photoFill = new SolidBrush(Pale))
                {
                    graphics.FillPath(backing, tileShape);
                    graphics.FillPath(photoFill, photoShape);
                    Image image = photos.Get(item.ThumbnailPath);
                    if (image != null) DrawPhoto(graphics, image, photo, photoShape, true);
                    if (active || focus)
                    {
                        using (var edge = new Pen(SelectionEdge, Math.Max(1f, MapStyle.DevicePixels(this, .8f))))
                        {
                            if (focus && !active) edge.DashStyle = DashStyle.Dot;
                            graphics.DrawPath(edge, tileShape);
                        }
                    }
                }
                string count = String.Format(L("{0}명", "{0}"), item.MemberCount);
                int badgeWidth = Measure(graphics, count, small, Size.Empty, SingleLine).Width + Px(5);
                Rectangle badge = new Rectangle(photo.Right - badgeWidth - Px(4), photo.Y + inset, badgeWidth, badgeLine + Px(2));
                using (var shape = MapStyle.Round(badge, 8f))
                using (var fill = new SolidBrush(Color.FromArgb(238, 255, 255, 255))) graphics.FillPath(fill, shape);
                TextRenderer.DrawText(graphics, count, small, badge, MapStyle.Ink, SingleLine | TextFormatFlags.HorizontalCenter);
                Rectangle label = new Rectangle(tile.X + 3, photo.Bottom + 2, tile.Width - 6, tile.Bottom - photo.Bottom - 2);
                TextRenderer.DrawText(graphics, item.Name ?? String.Empty, active ? emphasis : small, label, MapStyle.Ink, Wrapped);
            }

            private Rectangle BoundsFor(int index)
            {
                return new Rectangle((index % Columns) * (TileWidth + Gap), index / Columns * RowHeight - scrolling,
                    TileWidth, RowHeight - Px(3));
            }

            private void Activate(int index)
            {
                cursor = index;
                AccessibleDescription = rows[index].Name;
                if (Activated != null) Activated(rows[index].Key);
            }

            private void BringIndexIntoView()
            {
                if (cursor < 0) return;
                int y = cursor / Columns * RowHeight;
                if (y < scrolling) SetScroll(y);
                else if (y + RowHeight > scrolling + Height) SetScroll(y + RowHeight - Height);
            }

            private void ResizeBar()
            {
                int height = Math.Max(1, Height);
                int bodyHeight = RowCount * RowHeight;
                int barWidth = Px(14);
                bar.SetBounds(Math.Max(0, Width - barWidth), 0, barWidth, height);
                bar.Visible = bodyHeight > height;
                bar.LargeChange = height;
                bar.SmallChange = RowHeight;
                bar.Maximum = Math.Max(0, bodyHeight - 1);
                SetScroll(scrolling);
                Report();
            }

            private void SetScroll(int value)
            {
                int next = Math.Max(0, Math.Min(Math.Max(0, RowCount * RowHeight - Math.Max(1, Height)), value));
                scrolling = next;
                if (bar.Value != next) bar.Value = next;
                Report();
                Invalidate();
            }

            private void Report()
            {
                if (VisibleRangeChanged == null) return;
                int first = rows.Count == 0 ? 0 : Math.Min(rows.Count, scrolling / RowHeight * Columns + 1);
                int last = Math.Min(rows.Count, ((scrolling + Math.Max(1, Height) - 1) / RowHeight + 1) * Columns);
                VisibleRangeChanged(first, last, rows.Count);
            }
        }

        internal sealed class PhotoCache : IDisposable
        {
            private sealed class Entry
            {
                public string Path;
                public Image Image, PendingImage;
                public int Tick;
                public bool Complete;
            }

            private readonly Control owner;
            private readonly Action<string> onLoaded;
            private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            private readonly Queue<Entry> queue = new Queue<Entry>();
            private int active, clock;
            private volatile bool disposed;

            public PhotoCache(FamilyWorkspaceView owner)
                : this(owner, path => {
                    owner.grid.Invalidate();
                    if (String.Equals(owner.portrait.Path, path, StringComparison.OrdinalIgnoreCase)) owner.portrait.Invalidate();
                    owner.InvalidateMemberPhotos();
                }) { }

            public PhotoCache(Control owner, Action<string> onLoaded)
            {
                this.owner = owner;
                this.onLoaded = onLoaded;
            }

            public bool IsLoading(string path)
            {
                Entry entry;
                return !String.IsNullOrWhiteSpace(path) && entries.TryGetValue(path, out entry) && !entry.Complete;
            }

            public Image Get(string path)
            {
                if (String.IsNullOrWhiteSpace(path) || disposed) return null;
                Entry entry;
                if (!entries.TryGetValue(path, out entry))
                {
                    if (queue.Count >= 42 || !owner.IsHandleCreated) return null;
                    entry = new Entry { Path = path };
                    entries.Add(path, entry);
                    queue.Enqueue(entry);
                    Pump();
                }
                entry.Tick = ++clock;
                return entry.Image;
            }

            private void Pump()
            {
                while (!disposed && active < 4 && queue.Count > 0)
                {
                    Entry next = queue.Dequeue();
                    active++;
                    ThreadPool.QueueUserWorkItem(state => Decode(next));
                }
            }

            private void Decode(Entry entry)
            {
                Interlocked.Exchange(ref entry.PendingImage, disposed ? null : TrayLibrary.ReadThumbnail(entry.Path));
                if (!disposed)
                {
                    try
                    {
                        owner.BeginInvoke(new Action(() => Install(entry)));
                        return;
                    }
                    catch (InvalidOperationException) { }
                }
                DisposePending(entry);
            }

            private static void DisposePending(Entry entry)
            {
                var image = Interlocked.Exchange(ref entry.PendingImage, null);
                if (image != null) image.Dispose();
            }

            private void Install(Entry entry)
            {
                var image = Interlocked.Exchange(ref entry.PendingImage, null);
                if (disposed)
                {
                    if (image != null) image.Dispose();
                    return;
                }
                active--;
                entry.Image = image;
                entry.Complete = true;
                if (entries.Count > 46)
                {
                    var stale = entries.Values.Where(item => item.Complete && item != entry).OrderBy(item => item.Tick)
                        .Take(entries.Count - 46).ToArray();
                    foreach (Entry old in stale)
                    {
                        if (old.Image != null) old.Image.Dispose();
                        entries.Remove(old.Path);
                    }
                }
                Pump();
                if (owner.Visible) onLoaded(entry.Path);
            }

            public void Dispose()
            {
                disposed = true;
                queue.Clear();
                foreach (Entry entry in entries.Values) {
                    if (entry.Image != null) entry.Image.Dispose();
                    DisposePending(entry);
                }
                entries.Clear();
            }
        }
    }
}
