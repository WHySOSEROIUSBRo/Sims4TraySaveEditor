using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal enum FamilyAuditStatus { Available, Missing, Unverified, Information }

    internal sealed class FamilyAuditRow
    {
        internal FamilyAuditRow(string item, FamilyAuditStatus status, string details)
        {
            Item = item ?? String.Empty;
            Status = status;
            Details = details ?? String.Empty;
        }

        internal string Item { get; private set; }
        internal FamilyAuditStatus Status { get; private set; }
        internal string Details { get; private set; }
    }

    internal sealed class FamilyAuditView : Form
    {
        private static readonly Color Surface = Color.FromArgb(250, 253, 254);
        private static readonly Color Hairline = Color.FromArgb(209, 226, 234);
        private static readonly Color Card = Color.FromArgb(243, 249, 252);
        private static readonly Color Accent = Color.FromArgb(33, 85, 119);
        private static readonly Color Missing = Color.FromArgb(255, 230, 199);
        private static readonly Color Unverified = Color.FromArgb(227, 235, 242);
        private static readonly Color Available = Color.FromArgb(220, 237, 248);
        private readonly Font bodyFont = MapStyle.CreateFont(10F, FontStyle.Regular);
        private readonly Font labelFont = MapStyle.CreateFont(10F, FontStyle.Bold);
        private readonly Font sectionFont = MapStyle.CreateFont(14F, FontStyle.Bold);
        private readonly Font titleFont = MapStyle.CreateFont(21F, FontStyle.Bold);
        private readonly string reportText, fileName;
        private readonly Label exportStatus;

        internal FamilyAuditView(string householdName, string ccSummary, IEnumerable<FamilyAuditRow> ccRows,
            string dlcSummary, IEnumerable<FamilyAuditRow> dlcRows, string reportText,
            string suggestedFileName = null, string scopeText = null, bool pending = false)
        {
            if (reportText == null) throw new ArgumentNullException("reportText");
            this.reportText = reportText;
            fileName = ReportName(suggestedFileName, householdName);
            Text = L("CC · DLC 검사 상세", "CC and DLC audit details");
            AccessibleName = Text;
            Size = new Size(1060, 730);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Surface;
            ForeColor = MapStyle.Ink;
            Font = bodyFont;
            Padding = new Padding(37, 23, 37, 21);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1, RowCount = 3 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));

            var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = Padding.Empty };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            head.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            head.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            head.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            head.Controls.Add(Caption(Text, titleFont, MapStyle.Ink), 0, 0);
            var close = ActionButton("\u00d7", false);
            close.AccessibleName = L("검사 상세 닫기", "Close audit details");
            close.Margin = new Padding(3, 2, 1, 6);
            close.DialogResult = DialogResult.Cancel;
            head.Controls.Add(close, 1, 0);
            var subtitle = Caption(String.IsNullOrWhiteSpace(householdName) ? L("선택한 가구", "Selected household") : householdName,
                bodyFont, MapStyle.SoftInk);
            head.Controls.Add(subtitle, 0, 1);
            head.SetColumnSpan(subtitle, 2);
            var headerLine = new Panel { Dock = DockStyle.Fill, BackColor = Hairline, Margin = Padding.Empty };
            head.Controls.Add(headerLine, 0, 2);
            head.SetColumnSpan(headerLine, 2);
            root.Controls.Add(head, 0, 0);

            bool showScope = !String.IsNullOrWhiteSpace(scopeText);
            var sections = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = showScope ? 3 : 2,
                Margin = new Padding(0, 14, 0, 14) };
            sections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            sections.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            sections.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            if (showScope) sections.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            sections.Controls.Add(Section(L("CC 패키지", "CC packages"), ccSummary, ccRows, false), 0, 0);
            sections.Controls.Add(Section(L("DLC 팩", "DLC packs"), dlcSummary, dlcRows, true), 0, 1);
            if (showScope)
            {
                var scope = Caption(scopeText, bodyFont, MapStyle.SoftInk);
                scope.BackColor = Card;
                scope.Padding = new Padding(12, 0, 12, 0);
                sections.Controls.Add(scope, 0, 2);
            }
            if (!pending) root.Controls.Add(sections, 0, 1);
            else {
                var progress = new TableLayoutPanel { Dock = DockStyle.Top, Height = 125, RowCount = 3, Padding = new Padding(0, 16, 0, 9) };
                progress.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
                progress.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
                progress.RowStyles.Add(new RowStyle(SizeType.Absolute, 17));
                progress.Controls.Add(Caption(L("선택한 가족의 콘텐츠를 확인하는 중", "Checking the selected household’s content"), sectionFont, MapStyle.Ink), 0, 0);
                progress.Controls.Add(Caption(L("첫 검사에서는 Mods와 설치된 게임의 패키지 목록을 읽습니다.",
                    "The first check indexes packages from Mods and the installed game."), bodyFont, MapStyle.SoftInk), 0, 1);
                progress.Controls.Add(new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 36 }, 0, 2);
                root.Controls.Add(progress, 0, 1);
            }

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, Margin = Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 222));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var footerLine = new Panel { Dock = DockStyle.Fill, BackColor = Hairline, Margin = Padding.Empty };
            footer.Controls.Add(footerLine, 0, 0);
            footer.SetColumnSpan(footerLine, 3);
            exportStatus = Caption(L("보고서 형식  UTF-8 .txt", "Report format  UTF-8 .txt"), bodyFont, MapStyle.SoftInk);
            footer.Controls.Add(exportStatus, 0, 1);
            var back = ActionButton(pending ? L("검사 취소", "Cancel check") : L("돌아가기", "Back"), false);
            back.DialogResult = DialogResult.Cancel;
            footer.Controls.Add(back, 1, 1);
            var export = ActionButton(L("다른 이름으로 저장하기", "Save report as…"), true);
            export.Enabled = !pending;
            exportStatus.Visible = !pending;
            export.Click += SaveAs;
            footer.Controls.Add(export, 2, 1);
            root.Controls.Add(footer, 0, 2);

            Controls.Add(root);
            CancelButton = back;
            ActiveControl = back;
        }

        protected override void OnLoad(EventArgs e)
        {
            var working = Screen.FromControl(Owner ?? this).WorkingArea;
            var available = Owner == null ? working : Rectangle.Intersect(working, Owner.Bounds);
            if (available.Width < 480 || available.Height < 430) available = working;
            int width = Math.Max(1, Math.Min(1440, available.Width - 32));
            int height = Math.Max(1, available.Height - 30);
            Bounds = new Rectangle(available.Left + (available.Width - width) / 2,
                available.Top + (available.Height - height) / 2, width, height);
            base.OnLoad(e);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (ClientSize.Width < 2 || ClientSize.Height < 2) return;
            using (var outline = MapStyle.Round(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 25F))
            {
                Region prior = Region;
                Region = new Region(outline);
                if (prior != null) prior.Dispose();
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var outline = MapStyle.Round(new RectangleF(1, 1, ClientSize.Width - 2, ClientSize.Height - 2), 24F))
            using (var pen = new Pen(Hairline, 1.5F)) e.Graphics.DrawPath(pen, outline);
        }

        private Control Section(string title, string summary, IEnumerable<FamilyAuditRow> rows, bool dlc)
        {
            bool showSummary = !String.IsNullOrWhiteSpace(summary);
            var section = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 0, 0, 10) };
            section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            section.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            section.RowStyles.Add(new RowStyle(SizeType.Absolute, showSummary ? 25 : 0));
            section.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            section.Controls.Add(Caption(title, sectionFont, MapStyle.Ink), 0, 0);
            if (showSummary) section.Controls.Add(Caption(summary, bodyFont, MapStyle.SoftInk), 0, 1);
            FamilyAuditRow[] contents = rows == null ? new FamilyAuditRow[0] : rows.Where(row => row != null).ToArray();
            if (contents.Length == 0)
            {
                var empty = Caption(L("표시할 항목이 없습니다.", "There are no items to show."), bodyFont, MapStyle.SoftInk);
                empty.Padding = new Padding(13, 0, 9, 0);
                empty.BackColor = Card;
                section.Controls.Add(empty, 0, 2);
            }
            else section.Controls.Add(RowList(title, contents, dlc), 0, 2);
            return section;
        }

        private DataGridView RowList(string title, FamilyAuditRow[] rows, bool dlc)
        {
            var grid = new DataGridView {
                Dock = DockStyle.Fill, AccessibleName = title, BackgroundColor = Card,
                BorderStyle = BorderStyle.None, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, AllowUserToResizeColumns = false, RowHeadersVisible = false,
                ColumnHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders, ScrollBars = ScrollBars.Vertical,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, EditMode = DataGridViewEditMode.EditProgrammatically,
                ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText, GridColor = Hairline,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, Margin = Padding.Empty
            };
            grid.RowTemplate.MinimumHeight = 44;
            grid.DefaultCellStyle = new DataGridViewCellStyle {
                BackColor = Card, ForeColor = MapStyle.Ink, SelectionBackColor = Color.FromArgb(222, 238, 248),
                SelectionForeColor = MapStyle.Ink, Font = bodyFont, WrapMode = DataGridViewTriState.True,
                Padding = new Padding(9, 6, 9, 6)
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "status", HeaderText = L("상태", "Status"), MinimumWidth = 118, Width = 118,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter, Font = labelFont }
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "item", HeaderText = L("항목", "Item"), FillWeight = 44, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { Font = labelFont }
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "details", HeaderText = L("근거", "Details"), FillWeight = 56, SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = new DataGridViewCellStyle { ForeColor = MapStyle.SoftInk }
            });
            foreach (FamilyAuditRow row in rows)
            {
                DataGridViewRow item = grid.Rows[grid.Rows.Add(StatusText(row.Status, dlc), row.Item, row.Details)];
                item.Tag = row.Status;
                item.Cells[1].ToolTipText = row.Item;
                item.Cells[2].ToolTipText = row.Details;
            }
            grid.CellPainting += PaintStatus;
            return grid;
        }

        private static void PaintStatus(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex != 0 || e.RowIndex < 0) return;
            var grid = (DataGridView)sender;
            object tag = grid.Rows[e.RowIndex].Tag;
            if (!(tag is FamilyAuditStatus)) return;
            var badge = (FamilyAuditStatus)tag;
            Color fill = badge == FamilyAuditStatus.Missing ? Missing : badge == FamilyAuditStatus.Available ? Available : Unverified;
            Rectangle cell = e.CellBounds;
            if (cell.Width < 18 || cell.Height < 22) return;
            e.Paint(cell, e.PaintParts & ~(DataGridViewPaintParts.ContentForeground | DataGridViewPaintParts.Focus));
            var bounds = new Rectangle(cell.Left + 8, cell.Top + (cell.Height - 24) / 2, cell.Width - 16, 24);
            var smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = MapStyle.Round(bounds, 12F))
            using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, shape);
            e.Graphics.SmoothingMode = smoothing;
            TextRenderer.DrawText(e.Graphics, e.FormattedValue as string ?? "", e.CellStyle.Font, bounds, MapStyle.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            e.Handled = true;
        }

        private static string StatusText(FamilyAuditStatus status, bool dlc)
        {
            switch (status)
            {
                case FamilyAuditStatus.Available: return L("확인됨", "Verified");
                case FamilyAuditStatus.Missing: return dlc ? L("미설치", "Not installed") : L("누락", "Missing");
                case FamilyAuditStatus.Unverified: return L("미확인", "Unverified");
                default: return L("안내", "Note");
            }
        }

        private Button ActionButton(string text, bool primary)
        {
            var button = new Button {
                Dock = DockStyle.Fill, Margin = new Padding(6, 11, 0, 5), Text = text, Font = labelFont,
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, UseVisualStyleBackColor = false,
                BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : MapStyle.Ink
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Hairline;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(42, 103, 141) : Card;
            return button;
        }

        private static Label Caption(string text, Font font, Color color)
        {
            return new Label { Text = text, Font = font, ForeColor = color, Dock = DockStyle.Fill, Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        }

        private void SaveAs(object sender, EventArgs e)
        {
            using (var dialog = new SaveFileDialog {
                Title = L("CC · DLC 검사 보고서 저장", "Save the CC and DLC audit report"),
                Filter = L("텍스트 보고서 (*.txt)|*.txt", "Text report (*.txt)|*.txt"),
                FileName = fileName, DefaultExt = "txt", AddExtension = true, OverwritePrompt = true,
                CheckPathExists = true, RestoreDirectory = true, ValidateNames = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    WriteReport(dialog.FileName, reportText);
                    exportStatus.Text = L("저장했습니다 · ", "Saved · ") + Path.GetFileName(dialog.FileName);
                }
                catch (IOException error) { ReportError(error); }
                catch (UnauthorizedAccessException error) { ReportError(error); }
                catch (ArgumentException error) { ReportError(error); }
                catch (System.Security.SecurityException error) { ReportError(error); }
                catch (NotSupportedException error) { ReportError(error); }
            }
        }

        private void ReportError(Exception error)
        {
            exportStatus.Text = L("보고서를 저장하지 못했습니다.", "Could not save the report.");
            MessageBox.Show(this, error.Message, exportStatus.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        internal static void WriteReport(string path, string contents)
        {
            if (contents == null) throw new ArgumentNullException("contents");
            string destination = Path.GetFullPath(path);
            if (!String.Equals(Path.GetExtension(destination), ".txt", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(destination).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException(L(".txt 파일 경로를 선택하세요.", "Select a .txt file path."), "path");
            string temporary = Path.Combine(Path.GetDirectoryName(destination), ".audit-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsFile = false;
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file, new UTF8Encoding(true, true)))
                {
                    ownsFile = true;
                    writer.Write(contents);
                    writer.Flush();
                    file.Flush(true);
                }
                if (File.Exists(destination))
                {
                    if ((File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException(L("연결된 파일 대신 일반 .txt 파일을 선택하세요.", "Choose a regular .txt file instead of a linked file."));
                    File.Replace(temporary, destination, null);
                }
                else File.Move(temporary, destination);
                ownsFile = false;
            }
            finally { if (ownsFile) File.Delete(temporary); }
        }

        private static string ReportName(string suggested, string household)
        {
            string suffix = L("CC DLC 검사", "CC DLC audit");
            string value = String.IsNullOrWhiteSpace(suggested) ? household + " " + suffix : suggested;
            var invalid = Path.GetInvalidFileNameChars();
            value = new String(value.Select(ch => Char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray()).Trim(' ', '.');
            if (value.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) value = value.Substring(0, value.Length - 4);
            if (value.Length > 90) value = value.Substring(0, 90);
            return (value.Length == 0 ? suffix : value) + ".txt";
        }

        private static string L(string korean, string english) { return EditorLocale.Text(korean, english); }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            bodyFont.Dispose();
            labelFont.Dispose();
            sectionFont.Dispose();
            titleFont.Dispose();
        }
    }
}
