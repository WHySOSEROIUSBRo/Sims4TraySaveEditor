using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class LibraryManagerForm : Form
    {
        private static readonly Color Page = Color.FromArgb(244, 247, 245);
        private static readonly Color Surface = Color.White;
        private static readonly Color Ink = MapStyle.Ink;
        private static readonly Color Muted = MapStyle.SoftInk;
        private static readonly Color Line = Color.FromArgb(218, 230, 224);
        private static readonly Color Accent = Color.FromArgb(25, 113, 82);
        private static readonly Color Highlight = Color.FromArgb(222, 242, 231);

        private readonly string trayDirectory;
        private readonly List<TrayFamily> families = new List<TrayFamily>();
        private readonly TabControl tabs = new TabControl();
        private readonly TabPage trayPage = new TabPage(EditorLocale.Text("Tray에서 가져오기", "Import from Tray"));
        private readonly TabPage libraryPage = new TabPage(EditorLocale.Text("내 라이브러리", "My Library"));
        private readonly FamilyList trayList = new FamilyList();
        private readonly FamilyList libraryList = new FamilyList();
        private readonly TextBox search = new TextBox();
        private readonly PictureBox picture = new UiPhotoBox();
        private readonly Label familyName = new Label();
        private readonly Label familyMembers = new Label();
        private readonly Label familyStatus = new Label();
        private readonly Label selection = new Label();
        private readonly Label footerStatus = new Label();
        private readonly Button add = new Button();
        private readonly Button remove = new Button();
        private readonly Button undo = new Button();
        private readonly Stack<HashSet<string>> membershipHistory = new Stack<HashSet<string>>();
        private readonly Timer previewTimer = new Timer();
        private bool refreshing;
        private string picturePath;

        public HashSet<string> SelectedFiles { get; private set; }

        public LibraryManagerForm(string profile, IEnumerable<TrayFamily> trayFamilies, IEnumerable<string> selectedFiles)
        {
            if (String.IsNullOrWhiteSpace(profile))
                throw new ArgumentException(EditorLocale.Text("심즈 프로필 경로가 필요합니다.", "A Sims profile path is required."), "profile");
            trayDirectory = Path.Combine(Path.GetFullPath(profile), "Tray");
            SelectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (selectedFiles != null)
            {
                foreach (string name in selectedFiles)
                {
                    if (!String.IsNullOrWhiteSpace(name)) SelectedFiles.Add(name);
                }
            }
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (trayFamilies != null)
            {
                foreach (TrayFamily family in trayFamilies)
                {
                    if (family != null && !String.IsNullOrWhiteSpace(family.FileName) && known.Add(family.FileName)) families.Add(family);
                }
            }
            foreach (string file in SelectedFiles)
            {
                if (!known.Contains(file)) families.Add(new TrayFamily { FileName = file, Name = file, Status = "Missing" });
            }
            families.Sort(CompareFamilies);

            Text = EditorLocale.Text("심즈 4 · 라이브러리 관리", "The Sims 4 · Library Manager");
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            MinimumSize = new Size(875, 575);
            ClientSize = new Size(1090, 685);
            BackColor = Page;
            ForeColor = Ink;
            Font = MapStyle.Body;

            var page = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 16), RowCount = 3, ColumnCount = 1 };
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            Controls.Add(page);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = new Padding(0) };
            header.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            header.Controls.Add(new Label { Text = EditorLocale.Text("라이브러리 관리", "Library Manager"), Dock = DockStyle.Fill,
                Font = MapStyle.CreateFont(18F, FontStyle.Bold), ForeColor = Ink }, 0, 0);
            header.Controls.Add(new Label { Text = EditorLocale.Text("Tray 가족 중 이 앱에서 사용할 가족을 선택합니다.",
                "Choose the Tray households you want to use in this app."), Dock = DockStyle.Fill, ForeColor = Muted,
                TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
            page.Controls.Add(header, 0, 0);

            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            content.Controls.Add(BuildPreview(), 0, 0);
            content.Controls.Add(BuildLists(), 1, 0);
            page.Controls.Add(content, 0, 1);
            page.Controls.Add(BuildFooter(), 0, 2);

            previewTimer.Interval = 65;
            previewTimer.Tick += delegate { previewTimer.Stop(); RefreshPreview(); };
            search.TextChanged += delegate { RefreshLists(); };
            tabs.SelectedIndexChanged += delegate { RefreshPreview(); };
            trayList.SelectedIndexChanged += delegate { SchedulePreview(); };
            libraryList.SelectedIndexChanged += delegate { SchedulePreview(); };
            trayList.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                int at = trayList.IndexFromPoint(e.Location);
                if (e.Button == MouseButtons.Left && at >= 0) AddFamilies(new[] { (TrayFamily)trayList.Items[at] }, true);
            };
            trayList.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                AddFamilies(SelectedRows(trayList), false);
            };
            libraryList.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Delete) return;
                e.SuppressKeyPress = true;
                RemoveFamilies();
            };
            add.Click += delegate { AddFamilies(SelectedRows(trayList), false); };
            remove.Click += delegate { RemoveFamilies(); };
            undo.Click += delegate { UndoMembershipChange(); };
            RefreshLists();
            if (trayList.Items.Count > 0) trayList.SetSelected(0, true);
            else if (libraryList.Items.Count > 0)
            {
                tabs.SelectedTab = libraryPage;
                libraryList.SetSelected(0, true);
            }
            RefreshPreview();
        }

        private Control BuildPreview()
        {
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = new Padding(0, 0, 14, 0), Padding = new Padding(17), BackColor = Surface };
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 27));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            card.Controls.Add(new Label { Text = EditorLocale.Text("저장된 미리보기", "Saved preview"), Dock = DockStyle.Fill,
                ForeColor = Muted, TextAlign = ContentAlignment.TopLeft }, 0, 0);

            var frame = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Page };
            picture.Dock = DockStyle.Fill;
            picture.BackColor = Page;
            picture.Paint += delegate(object sender, PaintEventArgs args)
            {
                if (picture.Image != null) return;
                TextRenderer.DrawText(args.Graphics, picture.AccessibleDescription ?? EditorLocale.Text("저장된 사진 없음", "No saved preview"), Font,
                    picture.ClientRectangle, Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            frame.Controls.Add(picture);
            card.Controls.Add(frame, 0, 1);

            familyName.Dock = DockStyle.Fill;
            familyName.AutoEllipsis = true;
            familyName.Font = MapStyle.CreateFont(15F, FontStyle.Bold);
            familyName.ForeColor = Ink;
            familyName.TextAlign = ContentAlignment.MiddleLeft;
            familyMembers.Dock = DockStyle.Fill;
            familyMembers.AutoEllipsis = true;
            familyMembers.ForeColor = Muted;
            familyStatus.Dock = DockStyle.Fill;
            familyStatus.AutoEllipsis = true;
            familyStatus.ForeColor = Muted;
            card.Controls.Add(familyName, 0, 2);
            card.Controls.Add(familyMembers, 0, 3);
            card.Controls.Add(familyStatus, 0, 4);
            return card;
        }

        private Control BuildLists()
        {
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0), Padding = new Padding(15), BackColor = Surface };
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 47));

            var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 8) };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, EditorLocale.English ? 124 : 83));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            searchRow.Controls.Add(new Label { Text = EditorLocale.Text("가족 검색", "Search households"), Dock = DockStyle.Fill,
                ForeColor = Muted, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            search.Dock = DockStyle.Fill;
            search.AccessibleName = EditorLocale.Text("가족 또는 구성원 검색", "Search households or members");
            search.Margin = new Padding(0, 3, 0, 3);
            searchRow.Controls.Add(search, 1, 0);
            card.Controls.Add(searchRow, 0, 0);

            tabs.Dock = DockStyle.Fill;
            tabs.Margin = new Padding(0);
            trayList.AccessibleName = EditorLocale.Text("Tray 가족", "Tray households");
            libraryList.AccessibleName = EditorLocale.Text("내 라이브러리 가족", "My Library households");
            trayPage.Padding = new Padding(3);
            libraryPage.Padding = new Padding(3);
            trayPage.Controls.Add(trayList);
            libraryPage.Controls.Add(libraryList);
            tabs.TabPages.Add(trayPage);
            tabs.TabPages.Add(libraryPage);
            card.Controls.Add(tabs, 0, 1);

            var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 9, 0, 0) };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
            selection.Dock = DockStyle.Fill;
            selection.ForeColor = Muted;
            selection.TextAlign = ContentAlignment.MiddleLeft;
            ConfigureButton(add, EditorLocale.Text("선택 추가", "Add selected"), true);
            ConfigureButton(remove, EditorLocale.Text("선택 삭제", "Remove"), false);
            actions.Controls.Add(selection, 0, 0);
            actions.Controls.Add(add, 1, 0);
            actions.Controls.Add(remove, 2, 0);
            card.Controls.Add(actions, 0, 2);
            return card;
        }

        private Control BuildFooter()
        {
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0), Padding = new Padding(0, 14, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 143));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 134));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 94));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 111));
            var openTray = new Button();
            ConfigureButton(openTray, EditorLocale.Text("Tray 폴더 열기", "Open Tray folder"), false);
            openTray.Margin = new Padding(0);
            openTray.Click += delegate
            {
                try
                {
                    if (!Directory.Exists(trayDirectory))
                    {
                        footerStatus.Text = EditorLocale.Text("선택한 프로필에 Tray 폴더가 없습니다.", "The selected profile has no Tray folder.");
                        return;
                    }
                    Process.Start(new ProcessStartInfo(trayDirectory) { UseShellExecute = true });
                }
                catch (System.ComponentModel.Win32Exception error)
                {
                    footerStatus.Text = EditorLocale.Format("Tray 폴더를 열 수 없습니다. Windows 오류 {0}.",
                        "Could not open the Tray folder. Windows error {0}.", error.NativeErrorCode);
                }
                catch (InvalidOperationException)
                {
                    footerStatus.Text = EditorLocale.Text("Tray 폴더를 열 수 없습니다.", "Could not open the Tray folder.");
                }
            };
            footer.Controls.Add(openTray, 0, 0);

            footerStatus.Dock = DockStyle.Fill;
            footerStatus.Padding = new Padding(12, 0, 0, 0);
            footerStatus.TextAlign = ContentAlignment.MiddleLeft;
            footerStatus.ForeColor = Muted;
            footerStatus.AutoEllipsis = true;
            footerStatus.Text = EditorLocale.Text("선택 삭제는 이 앱의 라이브러리 목록에만 적용됩니다.", "Remove updates this app’s library list only.");
            footer.Controls.Add(footerStatus, 1, 0);

            ConfigureButton(undo, EditorLocale.Text("최근 변경 취소", "Undo last change"), false);
            footer.Controls.Add(undo, 2, 0);
            var cancel = new Button { DialogResult = DialogResult.Cancel };
            ConfigureButton(cancel, EditorLocale.Text("취소", "Cancel"), false);
            footer.Controls.Add(cancel, 3, 0);
            CancelButton = cancel;
            var done = new Button { DialogResult = DialogResult.OK };
            ConfigureButton(done, EditorLocale.Text("완료", "Done"), true);
            footer.Controls.Add(done, 4, 0);
            AcceptButton = done;
            return footer;
        }

        private static void ConfigureButton(Button button, string label, bool primary)
        {
            button.Text = label;
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(6, 0, 0, 0);
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.ForeColor = primary ? Surface : Ink;
            button.BackColor = primary ? Accent : Surface;
            button.FlatAppearance.BorderColor = primary ? Accent : Line;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(19, 91, 65) : Highlight;
            if (primary) button.EnabledChanged += delegate
            {
                button.ForeColor = button.Enabled ? Surface : Muted;
                button.BackColor = button.Enabled ? Accent : Page;
                button.FlatAppearance.BorderColor = button.Enabled ? Accent : Line;
            };
        }

        private void RefreshLists()
        {
            refreshing = true;
            try
            {
                string query = search.Text.Trim();
                var available = new List<TrayFamily>();
                var selected = new List<TrayFamily>();
                int totalAvailable = 0;
                foreach (TrayFamily family in families)
                {
                    if (SelectedFiles.Contains(family.FileName))
                    {
                        if (Matches(family, query)) selected.Add(family);
                    }
                    else if (CanAdd(family))
                    {
                        totalAvailable++;
                        if (Matches(family, query)) available.Add(family);
                    }
                }
                trayList.SetFamilies(available);
                libraryList.SetFamilies(selected);
                trayPage.Text = EditorLocale.Format("Tray에서 가져오기 ({0})", "Import from Tray ({0})", totalAvailable);
                libraryPage.Text = EditorLocale.Format("내 라이브러리 ({0})", "My Library ({0})", SelectedFiles.Count);
            }
            finally { refreshing = false; }
            RefreshPreview();
        }

        private void AddFamilies(IEnumerable<TrayFamily> rows, bool showLibrary)
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TrayFamily family in rows)
            {
                if (CanAdd(family) && !SelectedFiles.Contains(family.FileName)) added.Add(family.FileName);
            }
            if (added.Count == 0) return;
            membershipHistory.Push(new HashSet<string>(SelectedFiles, SelectedFiles.Comparer));
            SelectedFiles.UnionWith(added);
            footerStatus.Text = EditorLocale.Format("가족 {0}개를 선택 목록에 추가했습니다.", "Added {0} to My Library.", added.Count);
            RefreshLists();
            if (showLibrary) tabs.SelectedTab = libraryPage;
            libraryList.SelectFiles(added);
            if (showLibrary) libraryList.Focus();
            RefreshPreview();
        }

        private void RemoveFamilies()
        {
            var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TrayFamily family in SelectedRows(libraryList))
            {
                if (SelectedFiles.Contains(family.FileName)) removed.Add(family.FileName);
            }
            if (removed.Count == 0) return;
            membershipHistory.Push(new HashSet<string>(SelectedFiles, SelectedFiles.Comparer));
            SelectedFiles.ExceptWith(removed);
            footerStatus.Text = EditorLocale.Format("가족 {0}개를 이 앱의 목록에서 삭제했습니다.", "Removed {0} from My Library.", removed.Count);
            RefreshLists();
        }

        private void UndoMembershipChange()
        {
            if (membershipHistory.Count == 0) return;
            SelectedFiles = membershipHistory.Pop();
            footerStatus.Text = EditorLocale.Text("최근 라이브러리 변경을 취소했습니다.", "Undid the last library change.");
            RefreshLists();
        }

        private static List<TrayFamily> SelectedRows(FamilyList list)
        {
            var result = new List<TrayFamily>();
            foreach (TrayFamily family in list.SelectedItems) result.Add(family);
            return result;
        }

        private static bool CanAdd(TrayFamily family)
        {
            return family != null && family.Status != "Missing" && family.Status != "Invalid";
        }

        private static bool Matches(TrayFamily family, string query)
        {
            if (query.Length == 0 || Contains(family.Name, query) || Contains(family.SourceGroup, query) || Contains(family.FileName, query)) return true;
            foreach (string member in family.Members)
            {
                if (Contains(member, query)) return true;
            }
            return false;
        }

        private static bool Contains(string candidate, string query)
        {
            return !String.IsNullOrEmpty(candidate) && candidate.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private static int CompareFamilies(TrayFamily left, TrayFamily right)
        {
            int byName = StringComparer.CurrentCultureIgnoreCase.Compare(DisplayName(left), DisplayName(right));
            return byName == 0 ? StringComparer.OrdinalIgnoreCase.Compare(left.FileName, right.FileName) : byName;
        }

        private static string DisplayName(TrayFamily family)
        {
            return String.IsNullOrWhiteSpace(family.Name) ? family.FileName : family.Name;
        }

        private static string ShortIdentity(TrayFamily family)
        {
            string stem = Path.GetFileNameWithoutExtension(family.FileName);
            int separator = stem.LastIndexOf('!');
            string id = separator < 0 ? stem : stem.Substring(separator + 1);
            return id.Length <= 8 ? id : id.Substring(id.Length - 8);
        }

        private void SchedulePreview()
        {
            if (refreshing || IsDisposed) return;
            previewTimer.Stop();
            previewTimer.Start();
        }

        private void RefreshPreview()
        {
            if (refreshing || IsDisposed) return;
            previewTimer.Stop();
            bool inLibrary = tabs.SelectedTab == libraryPage;
            FamilyList list = inLibrary ? libraryList : trayList;
            TrayFamily family = list.PreviewFamily();
            int count = list.SelectedItems.Count;
            selection.Text = count == 0 ? EditorLocale.Text("드래그 또는 Ctrl·Shift로 여러 가족 선택", "Drag or use Ctrl or Shift to select multiple households") :
                EditorLocale.Format("{0}개 가족 선택", "{0} selected", count);
            add.Enabled = !inLibrary && count > 0;
            remove.Enabled = inLibrary && count > 0;
            undo.Enabled = membershipHistory.Count > 0;
            familyName.Text = family == null ? EditorLocale.Text("가족 미선택", "No household selected") : DisplayName(family);
            familyMembers.Text = family == null || family.Members.Count == 0 ? String.Empty : String.Join(" · ", family.Members);
            familyStatus.Text = family == null ? String.Empty : FamilyStatus(family);
            string nextPath = family == null ? null : family.ThumbnailPath;
            if (!String.Equals(nextPath, picturePath, StringComparison.OrdinalIgnoreCase))
            {
                Image previous = picture.Image;
                picture.Image = TrayLibrary.ReadThumbnail(nextPath);
                picturePath = nextPath;
                if (previous != null) previous.Dispose();
            }
            picture.AccessibleDescription = family == null ? EditorLocale.Text("가족을 선택하면 사진이 표시됩니다", "Select a household to see its preview") :
                picture.Image == null ? EditorLocale.Text("저장된 사진 없음", "No saved preview") : EditorLocale.Text("저장된 미리보기", "Saved household preview");
            if (picture.Image == null) picture.Invalidate();
        }

        private string FamilyStatus(TrayFamily family)
        {
            if (family.Status == "Missing") return EditorLocale.Text("Tray 파일을 찾을 수 없음", "Tray file not found");
            if (family.Status == "Invalid") return EditorLocale.Text("Tray 파일을 읽을 수 없음", "Could not read the Tray file");
            if (family.Status == "Changed") return EditorLocale.Text("최근 가져온 목록과 파일 내용이 다름", "Tray file changed since import");
            string location = SelectedFiles.Contains(family.FileName) ? EditorLocale.Text("내 라이브러리에 선택됨", "In My Library") :
                family.Added ? EditorLocale.Text("최근 정리한 Tray 가족", "Recently organized Tray household") : EditorLocale.Text("Tray 가족", "Tray household");
            return location + " · " + ShortIdentity(family);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Z) && !search.Focused && undo.Enabled)
            {
                UndoMembershipChange();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                previewTimer.Dispose();
                Image current = picture.Image;
                picture.Image = null;
                if (current != null) current.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class FamilyList : ListBox
        {
            private int anchor = -1;
            private int end = -1;
            private int startY;
            private int previewAt = -1;
            private bool dragging;
            private Font titleFont;
            private readonly Dictionary<string, int> nameCounts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);

            public FamilyList()
            {
                Dock = DockStyle.Fill;
                BorderStyle = BorderStyle.None;
                BackColor = Surface;
                ForeColor = Ink;
                IntegralHeight = false;
                SelectionMode = SelectionMode.MultiExtended;
                DrawMode = DrawMode.OwnerDrawFixed;
                DisplayMember = "Name";
                ItemHeight = 48;
            }

            public TrayFamily PreviewFamily()
            {
                int at = previewAt >= 0 && previewAt < Items.Count && GetSelected(previewAt) ? previewAt : SelectedIndex;
                return at < 0 ? null : (TrayFamily)Items[at];
            }

            public void SetFamilies(List<TrayFamily> rows)
            {
                var previous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (TrayFamily family in SelectedItems) previous.Add(family.FileName);
                previewAt = -1;
                anchor = -1;
                end = -1;
                if (dragging && Capture) Capture = false;
                dragging = false;
                nameCounts.Clear();
                foreach (TrayFamily family in rows)
                {
                    string name = DisplayName(family);
                    int count;
                    nameCounts.TryGetValue(name, out count);
                    nameCounts[name] = count + 1;
                }
                BeginUpdate();
                try
                {
                    Items.Clear();
                    Items.AddRange(rows.ToArray());
                    for (int i = 0; i < Items.Count; i++)
                    {
                        if (previous.Contains(rows[i].FileName)) SetSelected(i, true);
                    }
                }
                finally { EndUpdate(); }
            }

            public void SelectFiles(HashSet<string> files)
            {
                int first = -1;
                BeginUpdate();
                try
                {
                    ClearSelected();
                    for (int i = 0; i < Items.Count; i++)
                    {
                        if (!files.Contains(((TrayFamily)Items[i]).FileName)) continue;
                        SetSelected(i, true);
                        if (first < 0) first = i;
                    }
                    if (first >= 0)
                    {
                        previewAt = first;
                        TopIndex = first;
                    }
                }
                finally { EndUpdate(); }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    previewAt = IndexFromPoint(e.Location);
                    anchor = (ModifierKeys & (Keys.Shift | Keys.Control)) == 0 ? previewAt : -1;
                    end = anchor;
                    dragging = false;
                    startY = e.Y;
                }
                base.OnMouseDown(e);
            }

            protected override bool IsInputKey(Keys keyData)
            {
                return (keyData & Keys.KeyCode) == Keys.Enter || base.IsInputKey(keyData);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (anchor < 0 || e.Button != MouseButtons.Left || (!dragging && Math.Abs(e.Y - startY) < 4)) return;
                int x = Math.Max(0, Math.Min(e.X, ClientSize.Width - 1));
                int at = IndexFromPoint(new Point(x, e.Y));
                if (at < 0)
                {
                    if (Items.Count == 0) return;
                    if (e.Y < 0) TopIndex = Math.Max(0, TopIndex - 1);
                    else if (e.Y >= ClientSize.Height) TopIndex = Math.Min(Items.Count - 1, TopIndex + 1);
                    int lastVisible = Math.Max(0, ClientSize.Height / ItemHeight - 1);
                    at = e.Y < 0 ? TopIndex : Math.Min(Items.Count - 1, TopIndex + lastVisible);
                }
                if (!dragging) Capture = true;
                dragging = true;
                end = at;
                previewAt = at;
                ApplyRange(anchor, end);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (dragging && anchor >= 0 && end >= 0) ApplyRange(anchor, end);
                if (dragging && Capture) Capture = false;
                anchor = -1;
                dragging = false;
            }

            private void ApplyRange(int first, int last)
            {
                int min = Math.Min(first, last);
                int max = Math.Max(first, last);
                BeginUpdate();
                try
                {
                    for (int i = 0; i < Items.Count; i++)
                    {
                        bool active = i >= min && i <= max;
                        if (GetSelected(i) != active) SetSelected(i, active);
                    }
                }
                finally { EndUpdate(); }
            }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                TrayFamily family = (TrayFamily)Items[e.Index];
                titleFont = titleFont ?? new Font(Font, FontStyle.Bold);
                using (var background = new SolidBrush(selected ? Highlight : Surface)) e.Graphics.FillRectangle(background, e.Bounds);
                if (selected)
                {
                    using (var marker = new SolidBrush(Accent)) e.Graphics.FillRectangle(marker, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
                }
                using (var divider = new Pen(Line)) e.Graphics.DrawLine(divider, e.Bounds.Left + 10, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                var title = new Rectangle(e.Bounds.Left + 12, e.Bounds.Top + 3, Math.Max(0, e.Bounds.Width - 20), 20);
                var details = new Rectangle(title.Left, title.Bottom, title.Width, 19);
                const TextFormatFlags format = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(e.Graphics, DisplayName(family), titleFont, title, Ink, format);
                int count = family.Members.Count;
                string info = family.Status == "Missing" ? EditorLocale.Text("Tray 파일을 찾을 수 없음", "Tray file not found") :
                    EditorLocale.Format("{0}명 · {1}", count == 1 ? "{0} Sim · {1}" : "{0} Sims · {1}", count, String.Join(" · ", family.Members));
                int duplicates;
                if (nameCounts.TryGetValue(DisplayName(family), out duplicates) && duplicates > 1) info = ShortIdentity(family) + " · " + info;
                TextRenderer.DrawText(e.Graphics, info, Font, details, Muted, format);
                e.DrawFocusRectangle();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && titleFont != null) titleFont.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
