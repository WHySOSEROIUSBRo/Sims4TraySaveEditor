using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class LotDetailsCard : UserControl
    {
        private readonly Label title = TextLabel(MapStyle.Ink, 13F, FontStyle.Bold);
        private readonly Label facts = TextLabel(MapStyle.SoftInk, 10F, FontStyle.Regular);
        private readonly LinkLabel resident = new LinkLabel { Dock = DockStyle.Fill, Margin = Padding.Empty,
            TextAlign = ContentAlignment.MiddleLeft, Font = MapStyle.CreateFont(11F, FontStyle.Bold), LinkColor = MapStyle.Ink,
            ActiveLinkColor = MapStyle.Ink, VisitedLinkColor = MapStyle.Ink, LinkBehavior = LinkBehavior.HoverUnderline, UseMnemonic = false };
        private readonly Label funds = TextLabel(MapStyle.SoftInk, 10F, FontStyle.Regular);
        private readonly Label scheduledAmount = TextLabel(Color.FromArgb(132, 47, 65), 11F, FontStyle.Bold);
        private readonly Label previousAmount = TextLabel(MapStyle.SoftInk, 8.5F, FontStyle.Strikeout);
        private readonly LinkLabel undoEviction = new LinkLabel { Margin = Padding.Empty, UseMnemonic = false,
            TextAlign = ContentAlignment.MiddleLeft, Font = MapStyle.CreateFont(9.5F, FontStyle.Regular),
            LinkColor = MapStyle.Ink, ActiveLinkColor = MapStyle.Ink, LinkBehavior = LinkBehavior.HoverUnderline };
        private readonly Label missingPicture = TextLabel(MapStyle.SoftInk, 8.5F, FontStyle.Regular);
        private readonly Panel preview = new Panel { Margin = Padding.Empty };
        private readonly Label status = TextLabel(MapStyle.SoftInk, 9.5F, FontStyle.Regular);
        private readonly PictureBox picture = new UiPhotoBox {
            Dock = DockStyle.Fill, Margin = Padding.Empty, CornerRadius = 8,
            PhotoBackground = Color.FromArgb(233, 242, 249), PhotoBorder = Color.FromArgb(207, 224, 229)
        };
        private readonly Panel viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        private readonly Panel panel = new Panel { Margin = Padding.Empty };
        private readonly Button library, direct, saved, addMember, remove, close;
        private readonly ResidentKickButton kick = new ResidentKickButton { Visible = false };
        private readonly PlaySelectionButton playSelection = new PlaySelectionButton { Visible = false };
        private int pointerX = 125;
        private int tail = 10;
        private bool pointerUp, showTrayActions, showSavedAction, showMemberAction, showRemoveAction, showKick, showEvictionUndo, showPlaySelection, ready, arranging;
        private bool englishFonts = EditorLocale.English;
        private string fundsText = String.Empty;
        private ulong? pendingFunds, baselineFunds;

        public event Action Dismissed, PickLibrary, PickDirect, PickSaved, AddMember, RemovePlacement, OpenFamily, KickResident;
        internal event Action PlaySelectionRequested;

        public LotDetailsCard()
        {
            BackColor = Color.FromArgb(251, 254, 255);
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(14, 7, 14, tail + 7);
            close = CardButton("", false, MapIcon.Close);
            close.AccessibleName = EditorLocale.Text("부지 상세 닫기", "Close lot details");
            close.Margin = new Padding(2, 0, 0, 0);
            close.Click += (sender, args) => Raise(Dismissed);
            playSelection.Click += (sender, args) => Raise(PlaySelectionRequested);

            library = CardButton("라이브러리에서 입주", false, MapIcon.People);
            direct = CardButton("Tray에서 즉시 입주", true, MapIcon.Home);
            ((GelButton)direct).LeadingArt = MapStyle.IconArtwork("move");
            saved = CardButton("세이브의 미입주 가구", false, MapIcon.Home);
            addMember = CardButton("구성원 추가", true, MapIcon.People);
            remove = CardButton("배치 예약 취소", false, MapIcon.Close);
            resident.LinkClicked += (sender, args) => Raise(OpenFamily);
            kick.Click += (sender, args) => { if (showKick) Raise(KickResident); };
            undoEviction.LinkClicked += (sender, args) => { if (showEvictionUndo) Raise(KickResident); };
            picture.Click += (sender, args) => Raise(OpenFamily);
            missingPicture.Click += (sender, args) => Raise(OpenFamily);
            picture.Cursor = resident.Cursor = missingPicture.Cursor = Cursors.Hand;
            missingPicture.TextAlign = ContentAlignment.MiddleCenter;
            missingPicture.BackColor = Color.FromArgb(233, 242, 249);
            missingPicture.Dock = DockStyle.Fill;
            preview.Controls.Add(missingPicture);
            preview.Controls.Add(picture);

            library.Click += (sender, args) => Raise(PickLibrary);
            direct.Click += (sender, args) => Raise(PickDirect);
            saved.Click += (sender, args) => Raise(PickSaved);
            addMember.Click += (sender, args) => Raise(AddMember);
            remove.Click += (sender, args) => Raise(RemovePlacement);

            previousAmount.TextAlign = ContentAlignment.MiddleRight;
            panel.Controls.AddRange(new Control[] { title, playSelection, close, facts, resident, kick, funds, scheduledAmount,
                previousAmount, preview, status, undoEviction, library, direct, saved, addMember, remove });
            foreach (Control control in panel.Controls) control.Dock = DockStyle.None;
            viewport.Controls.Add(panel);
            Controls.Add(viewport);
            ready = true;
        }

        public int PreferredBubbleHeight
        {
            get { return PreferredBubbleHeightFor(Width); }
        }

        public int PreferredBubbleHeightFor(int width)
        {
            using (Graphics graphics = CreateGraphics())
            {
                float scale = MapStyle.DpiScale(this);
                int body = Math.Max(1, width - ScalePixels(14, scale) * 2);
                return ScalePixels(10, scale) + ScalePixels(7, scale) * 2 + LayoutContent(graphics, body, scale, false);
            }
        }

        public void PointAt(int x, bool above)
        {
            pointerX = x;
            pointerUp = above;
            ApplyContentLayout();
            RefreshShape();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); ApplyContentLayout(); RefreshShape(); }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            RelayoutForDpi();
        }

        internal void RelayoutForDpi()
        {
            ApplyContentLayout();
            RefreshShape();
        }

        private void RefreshShape()
        {
            if (Width < 50 || Height < 40) return;
            using (var path = Bubble(0, 0))
            {
                var previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
            Invalidate();
        }

        private GraphicsPath Bubble(float inset, float offset)
        {
            var path = new GraphicsPath();
            float left = inset, right = Width - 1 - inset;
            float top = (pointerUp ? tail : 0) + inset + offset;
            float bottom = Height - 1 - (pointerUp ? 0 : tail) - inset + offset;
            float scale = MapStyle.DpiScale(this);
            float diameter = Math.Min(25 * scale, Math.Max(1, Math.Min(right - left, bottom - top)));
            float tailHalf = 9 * scale;
            float safeTip = Math.Min(Width * .5f, 24 * scale);
            float tipX = Math.Max(safeTip, Math.Min(Width - safeTip, pointerX));
            path.AddArc(left, top, diameter, diameter, 180, 90);
            if (pointerUp)
            {
                path.AddLine(tipX - tailHalf, top, tipX, inset + offset);
                path.AddLine(tipX, inset + offset, tipX + tailHalf, top);
            }
            path.AddArc(right - diameter, top, diameter, diameter, 270, 90);
            path.AddArc(right - diameter, bottom - diameter, diameter, diameter, 0, 90);
            if (!pointerUp)
            {
                path.AddLine(tipX + tailHalf, bottom, tipX, Height - 1 - inset + offset);
                path.AddLine(tipX, Height - 1 - inset + offset, tipX - tailHalf, bottom);
            }
            path.AddArc(left, bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 50 || Height < 40) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var chrome = Bubble(MapStyle.DevicePixels(this, 1), 0))
            using (var face = new SolidBrush(BackColor))
            using (var rim = new Pen(Color.FromArgb(88, 163, 181), MapStyle.DevicePixels(this, 1.35f)))
            {
                e.Graphics.FillPath(face, chrome);
                e.Graphics.DrawPath(rim, chrome);
            }
        }

        public void Present(string name, string info, string familyInfo, Image approvedPhoto, string state,
            bool showTray, bool canPickLibrary, bool canPickDirect, bool canPickSaved, bool canRemove,
            bool hasVerifiedResident = false, bool canKickResident = true, bool evictionQueued = false,
            ulong? scheduledFunds = null, ulong? previousFunds = null, bool canAddMember = false)
        {
            string[] familyLines = (familyInfo ?? String.Empty).Replace("\r\n", "\n").Split(new[] { '\n', '\r' }, 2);
            bool newContext = title.Text != (name ?? String.Empty) || resident.Text != familyLines[0];
            SuspendLayout();
            ApplyLanguageFonts();
            title.Text = name ?? String.Empty;
            facts.Text = info ?? String.Empty;
            resident.Text = familyLines[0];
            resident.LinkArea = new LinkArea(0, resident.Text.Length);
            showKick = hasVerifiedResident && !evictionQueued && resident.Text.Length != 0;
            showEvictionUndo = hasVerifiedResident && evictionQueued;
            kick.Enabled = showKick && canKickResident;
            undoEviction.Enabled = showEvictionUndo && canKickResident;
            undoEviction.Text = EditorLocale.Text("퇴거 예약 취소", "Cancel move-out");
            undoEviction.LinkArea = new LinkArea(0, undoEviction.Text.Length);
            fundsText = familyLines.Length > 1 ? familyLines[1].Trim() : String.Empty;
            pendingFunds = scheduledFunds;
            bool vacantAfterEviction = evictionQueued && resident.Text.Length == 0;
            baselineFunds = scheduledFunds.HasValue && (scheduledFunds != previousFunds || vacantAfterEviction) ? previousFunds : null;
            status.Text = state ?? String.Empty;
            SetPicture(approvedPhoto);
            missingPicture.Text = EditorLocale.Text("확인된 사진 없음", "No verified photo");
            library.Text = EditorLocale.Text("라이브러리에서 입주", "Move in from Library");
            direct.Text = EditorLocale.Text("Tray에서 즉시 입주", "Move in from Tray");
            saved.Text = EditorLocale.Text("세이브의 미입주 가구", "Move in saved household");
            addMember.Text = EditorLocale.Text("구성원 추가", "Add member");
            remove.Text = EditorLocale.Text("배치 예약 취소", "Cancel this move-in");
            close.AccessibleName = EditorLocale.Text("부지 상세 닫기", "Close lot details");
            showTrayActions = showTray;
            showSavedAction = canPickSaved;
            showMemberAction = canAddMember;
            showRemoveAction = canRemove;
            library.Enabled = canPickLibrary;
            direct.Enabled = canPickDirect;
            ResumeLayout(true);
            ApplyContentLayout();
            if (newContext) viewport.AutoScrollPosition = Point.Empty;
            RefreshShape();
        }

        public void SetPicture(Image approved)
        {
            var old = picture.Image;
            if (Object.ReferenceEquals(old, approved)) return;
            picture.Image = approved;
            picture.Visible = approved != null;
            missingPicture.Visible = approved == null;
            if (old != null) old.Dispose();
        }

        internal void SetPlaySelection(bool visible, bool enabled, bool selected)
        {
            bool changed = showPlaySelection != visible;
            showPlaySelection = visible;
            playSelection.Present(enabled, selected);
            playSelection.Visible = visible;
            if (changed) ApplyContentLayout();
        }

        private void ApplyContentLayout()
        {
            if (!ready || arranging || Width < 3 || Height < 3) return;
            arranging = true;
            try
            {
                using (Graphics graphics = CreateGraphics())
                {
                    float scale = MapStyle.DpiScale(this);
                    tail = ScalePixels(10, scale);
                    int side = ScalePixels(14, scale), edge = ScalePixels(7, scale);
                    var padding = new Padding(side, pointerUp ? tail + edge : edge, side, pointerUp ? edge : tail + edge);
                    if (Padding != padding) Padding = padding;
                    int width = Math.Max(1, ClientSize.Width - Padding.Horizontal);
                    int wanted = LayoutContent(graphics, width, scale, false);
                    if (wanted > ClientSize.Height - Padding.Vertical)
                        width = Math.Max(1, width - MapStyle.VerticalScrollWidth(viewport));
                    int height = LayoutContent(graphics, width, scale, true);
                    viewport.AutoScrollMinSize = new Size(0, height);
                    panel.Size = new Size(width, height);
                }
            }
            finally { arranging = false; }
        }

        private int LayoutContent(Graphics graphics, int width, float scale, bool arrange)
        {
            int closeWidth = ScalePixels(33, scale), gap = ScalePixels(5, scale);
            int playWidth = showPlaySelection ? ScalePixels(32, scale) : 0;
            int closeX = Math.Max(0, width - closeWidth);
            int playX = closeX - gap - playWidth;
            int titleWidth = Math.Max(1, (showPlaySelection ? playX : closeX) - gap);
            int top = Math.Max(ScalePixels(34, scale), TextHeight(graphics, title.Text, title.Font, titleWidth) + gap);
            if (arrange)
            {
                title.SetBounds(0, 0, titleWidth, top);
                close.SetBounds(closeX, 0, closeWidth, ScalePixels(31, scale));
                if (showPlaySelection) playSelection.SetBounds(playX, 0, playWidth, ScalePixels(31, scale));
            }
            int factsHeight = TextHeight(graphics, facts.Text, facts.Font, width) + gap * 2;
            if (arrange) facts.SetBounds(0, top, width, factsHeight);
            int y = top + factsHeight;
            if (resident.Text.Length != 0) y = LayoutFamily(graphics, width, y, scale, arrange);
            else
            {
                if (arrange) resident.Visible = preview.Visible = false;
                y += LayoutFunds(graphics, width, y, scale, arrange);
            }
            if (arrange) kick.Visible = showKick;
            int statusHeight = status.Text.Length == 0 ? 0 : TextHeight(graphics, status.Text, status.Font, width) + gap * 2;
            if (arrange)
            {
                status.SetBounds(0, y, width, statusHeight);
                status.Visible = statusHeight != 0;
            }
            y += statusHeight;
            if (arrange) undoEviction.Visible = showEvictionUndo;
            if (showEvictionUndo)
            {
                int undoHeight = TextHeight(graphics, undoEviction.Text, undoEviction.Font, width) + gap;
                if (arrange) undoEviction.SetBounds(0, y, width, undoHeight);
                y += undoHeight;
            }
            y = LayoutAction(library, showTrayActions, width, y, scale, arrange);
            y = LayoutAction(direct, showTrayActions, width, y, scale, arrange);
            y = LayoutAction(saved, showSavedAction, width, y, scale, arrange);
            y = LayoutAction(addMember, showMemberAction, width, y, scale, arrange);
            return LayoutAction(remove, showRemoveAction, width, y, scale, arrange);
        }

        private int LayoutFamily(Graphics graphics, int width, int y, float scale, bool arrange)
        {
            int gap = ScalePixels(5, scale), photoHeight = ScalePixels(76, scale);
            bool hasPhoto = picture.Image != null;
            bool beside = hasPhoto && width >= ScalePixels(226, scale);
            int previewWidth = beside ? ScalePixels(103, scale) : width;
            int textWidth = beside ? width - previewWidth - gap * 2 : width;
            bool kickBesideFamily = showKick;
            int kickSize = kickBesideFamily ? Math.Min(ScalePixels(32, scale), Math.Max(1, textWidth / 3)) : 0;
            int nameWidth = textWidth;
            if (kickBesideFamily)
            {
                int measured = SingleLineWidth(graphics, resident.Text, resident.Font);
                nameWidth = Math.Max(1, Math.Min(textWidth - kickSize - gap, measured + ScalePixels(4, scale)));
            }
            int nameHeight = Math.Max(kickSize, TextHeight(graphics, resident.Text, resident.Font, nameWidth) + gap);
            int fundsHeight = LayoutFunds(graphics, textWidth, y + nameHeight, scale, arrange);
            int familyHeight = nameHeight + fundsHeight;
            int previewHeight = hasPhoto ? photoHeight : TextHeight(graphics, missingPicture.Text, missingPicture.Font,
                Math.Max(1, previewWidth - gap * 2)) + gap * 2;
            if (arrange)
            {
                resident.Visible = preview.Visible = true;
                resident.SetBounds(0, y, nameWidth, nameHeight);
                if (kickBesideFamily) kick.SetBounds(nameWidth + gap, y + (nameHeight - kickSize) / 2, kickSize, kickSize);
                preview.SetBounds(beside ? width - previewWidth : 0, beside ? y : y + familyHeight + gap, previewWidth, previewHeight);
                missingPicture.Padding = new Padding(gap, 0, gap, 0);
                missingPicture.Visible = !hasPhoto;
                picture.Visible = hasPhoto;
            }
            return y + (beside ? Math.Max(familyHeight, previewHeight) : familyHeight + gap + previewHeight) + gap;
        }

        private int LayoutFunds(Graphics graphics, int width, int y, float scale, bool arrange)
        {
            int gap = ScalePixels(4, scale);
            if (!pendingFunds.HasValue)
            {
                string amount = WrapFunds(graphics, width);
                int height = amount.Length == 0 ? 0 : TextHeight(graphics, amount, funds.Font, width) + gap;
                if (arrange)
                {
                    funds.Text = amount;
                    funds.Visible = height > 0;
                    funds.SetBounds(0, y, width, height);
                    scheduledAmount.Visible = previousAmount.Visible = false;
                }
                return height;
            }

            string caption = EditorLocale.Text("가구 자금", "Household funds");
            string next = "§" + pendingFunds.Value.ToString("N0");
            string prior = baselineFunds.HasValue ? "§" + baselineFunds.Value.ToString("N0") : String.Empty;
            int captionWidth = Math.Min(width, SingleLineWidth(graphics, caption, funds.Font));
            int nextWidth = Math.Min(width, SingleLineWidth(graphics, next, scheduledAmount.Font));
            int priorWidth = prior.Length == 0 ? 0 : Math.Min(width, SingleLineWidth(graphics, prior, previousAmount.Font));
            int captionHeight = TextHeight(graphics, caption, funds.Font, captionWidth) + gap;
            int nextHeight = TextHeight(graphics, next, scheduledAmount.Font, nextWidth) + gap;
            int priorHeight = TextHeight(graphics, prior, previousAmount.Font, priorWidth) + gap;
            bool nextBeside = captionWidth + gap + nextWidth <= width;
            int nextX = nextBeside ? captionWidth + gap : 0;
            int nextY = nextBeside ? y : y + captionHeight;
            int newBottom = nextBeside ? y + Math.Max(captionHeight, nextHeight) : nextY + nextHeight;
            bool priorBeside = priorWidth > 0 && nextX + nextWidth + gap + priorWidth <= width;
            int priorY = priorBeside ? nextY : newBottom;
            int bottom = priorWidth == 0 ? newBottom : Math.Max(newBottom, priorY + priorHeight);
            if (arrange)
            {
                funds.Text = caption;
                funds.Visible = scheduledAmount.Visible = true;
                previousAmount.Visible = priorWidth > 0;
                scheduledAmount.Text = next;
                scheduledAmount.AccessibleName = EditorLocale.Format("변경 예정 자금 {0}", "Pending funds {0}", next);
                previousAmount.Text = prior;
                previousAmount.AccessibleName = EditorLocale.Format("기존 자금 {0}", "Previous funds {0}", prior);
                int captionRow = nextBeside ? newBottom - y : captionHeight;
                int valueRow = newBottom - nextY;
                funds.SetBounds(0, y, captionWidth, captionRow);
                scheduledAmount.SetBounds(nextX, nextY, nextWidth, valueRow);
                if (priorWidth > 0)
                    previousAmount.SetBounds(width - priorWidth, priorY, priorWidth, priorBeside ? valueRow : priorHeight);
            }
            return bottom - y;
        }

        private static int SingleLineWidth(Graphics graphics, string value, Font font)
        {
            return TextRenderer.MeasureText(graphics, value, font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
        }

        private string WrapFunds(Graphics graphics, int width)
        {
            int symbol = fundsText.IndexOf('§');
            if (symbol < 1 || SingleLineWidth(graphics, fundsText, funds.Font) <= width) return fundsText;
            return fundsText.Substring(0, symbol).TrimEnd() + Environment.NewLine + fundsText.Substring(symbol);
        }

        private static int TextHeight(Graphics graphics, string value, Font font, int width)
        {
            if (String.IsNullOrEmpty(value)) return 0;
            return TextRenderer.MeasureText(graphics, value, font, new Size(Math.Max(1, width), 32767),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
        }

        private static int LayoutAction(Button button, bool visible, int width, int y, float scale, bool arrange)
        {
            if (arrange) button.Visible = visible;
            if (!visible) return y;
            int height = ScalePixels(34, scale), space = ScalePixels(3, scale);
            if (arrange) button.SetBounds(0, y + space, width, height);
            return y + space + height;
        }

        private static int ScalePixels(int value, float scale) { return MapStyle.RoundPixels(value * scale); }

        private void ApplyLanguageFonts()
        {
            if (englishFonts == EditorLocale.English) return;
            englishFonts = EditorLocale.English;
            foreach (var label in new Control[] { title, facts, resident, funds, scheduledAmount, previousAmount,
                missingPicture, status, undoEviction })
            {
                Font old = label.Font;
                Font replacement = MapStyle.CreateFont(old.SizeInPoints, old.Style);
                if (old.Equals(replacement)) replacement.Dispose();
                else
                {
                    label.Font = replacement;
                    old.Dispose();
                }
            }
            foreach (Button button in new[] { library, direct, saved, remove, close }) button.Font = MapStyle.Button;
        }

        private static Label TextLabel(Color color, float size, FontStyle style)
        {
            return new Label { Dock = DockStyle.Fill, UseMnemonic = false, Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = color, Font = MapStyle.CreateFont(size, style) };
        }

        private static Button CardButton(string text, bool primary, MapIcon icon)
        {
            return new GelButton { Text = text, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2),
                Highlighted = primary, Symbol = icon };
        }

        private static void Raise(Action action) { if (action != null) action(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SetPicture(null);
                title.Font.Dispose();
                facts.Font.Dispose();
                resident.Font.Dispose();
                funds.Font.Dispose();
                scheduledAmount.Font.Dispose();
                previousAmount.Font.Dispose();
                undoEviction.Font.Dispose();
                missingPicture.Font.Dispose();
                status.Font.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class PlaySelectionButton : UiShapeButton
    {
        private readonly ToolTip tip = new ToolTip { InitialDelay = 350 };
        private bool hot, selected;

        internal PlaySelectionButton()
        {
            AccessibleRole = AccessibleRole.PushButton;
        }

        internal void Present(bool enabled, bool isSelected)
        {
            Enabled = enabled;
            selected = isSelected;
            Cursor = enabled ? Cursors.Hand : Cursors.Default;
            AccessibleName = selected ? EditorLocale.Text("플레이 가구 지정 해제", "Clear play household") :
                EditorLocale.Text("플레이 가구 지정", "Set as play household");
            AccessibleDescription = !enabled ? EditorLocale.Text("이 가구는 현재 지정할 수 없습니다.", "This household cannot currently be selected.") :
                selected ? EditorLocale.Text("현재 시작 가구입니다. 다시 누르면 지정이 해제됩니다.", "This household is selected. Press again to clear it.") :
                EditorLocale.Text("이 가구로 이어하기를 지정합니다.", "Set this household as the starting household.");
            tip.SetToolTip(this, AccessibleName);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var circle = UiPaint.CenteredCircle(ClientSize, MapStyle.DevicePixels(this, 1.5f));
            float diameter = circle.Width;
            if (diameter <= 0) return;
            Color face = selected ? (hot ? Color.FromArgb(214, 244, 201) : Color.FromArgb(234, 249, 226)) :
                (hot ? Color.FromArgb(226, 237, 241) : Color.FromArgb(242, 247, 248));
            Color edge = selected ? Color.FromArgb(129, 185, 115) : Color.FromArgb(177, 194, 199);
            using (var fill = new SolidBrush(face)) graphics.FillEllipse(fill, circle);
            using (var border = new Pen(edge, Math.Max(1f, MapStyle.DevicePixels(this, .8f)))) graphics.DrawEllipse(border, circle);

            float middleX = Width / 2f, middleY = Height / 2f;
            float halfHeight = diameter * .42f, halfWidth = diameter * .234f;
            var top = new PointF(middleX, middleY - halfHeight);
            var left = new PointF(middleX - halfWidth, middleY + diameter * .025f);
            var right = new PointF(middleX + halfWidth, left.Y);
            var bottom = new PointF(middleX, middleY + halfHeight);
            var ridge = new PointF(middleX + halfWidth * .25f, left.Y);
            FillFacet(graphics, selected ? Color.FromArgb(179, 232, 105) : Color.FromArgb(181, 193, 198), top, left, ridge);
            FillFacet(graphics, selected ? Color.FromArgb(83, 173, 39) : Color.FromArgb(144, 156, 163), top, ridge, right);
            FillFacet(graphics, selected ? Color.FromArgb(92, 196, 44) : Color.FromArgb(158, 169, 176), left, ridge, bottom);
            FillFacet(graphics, selected ? Color.FromArgb(35, 124, 53) : Color.FromArgb(101, 116, 124), ridge, right, bottom);
            using (var outline = new Pen(selected ? Color.FromArgb(49, 119, 49) : Color.FromArgb(107, 119, 126),
                MapStyle.DevicePixels(this, .8f)))
                graphics.DrawPolygon(outline, new[] { top, left, bottom, right });
            if (Focused && ShowFocusCues)
            {
                using (var ring = new Pen(edge, Math.Max(1f, MapStyle.DevicePixels(this, 1f))) { DashStyle = DashStyle.Dot })
                    graphics.DrawEllipse(ring, circle);
            }
        }

        private static void FillFacet(Graphics graphics, Color color, PointF a, PointF b, PointF c)
        {
            using (var brush = new SolidBrush(color)) graphics.FillPolygon(brush, new[] { a, b, c });
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hot = Enabled;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hot = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class ResidentKickButton : UiShapeButton
    {
        private readonly ToolTip tip = new ToolTip { InitialDelay = 350 };
        private bool hot, pressed, evictionQueued;

        public ResidentKickButton()
        {
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
            Present(false);
        }

        public void Present(bool queued)
        {
            evictionQueued = queued;
            AccessibleName = queued ? EditorLocale.Text("퇴거 예약 취소", "Cancel queued move-out") :
                EditorLocale.Text("현재 가족 퇴거", "Move out current household");
            AccessibleDescription = queued ? AccessibleName :
                EditorLocale.Text("현재 거주 가족을 부지에서 내보내기", "Move the current residents out of this lot");
            tip.SetToolTip(this, AccessibleDescription);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 4 || Height < 4) return;
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var circle = UiPaint.CenteredCircle(ClientSize, MapStyle.DevicePixels(this, 1.5f));
            float size = circle.Width;
            if (size <= 0) return;
            Color face = !Enabled ? Color.FromArgb(239, 241, 240) : evictionQueued ?
                (hot ? Color.FromArgb(220, 233, 224) : Color.FromArgb(236, 242, 238)) :
                pressed ? Color.FromArgb(197, 230, 206) : hot ? Color.FromArgb(210, 238, 216) : Color.FromArgb(230, 245, 233);
            Color ink = !Enabled ? Color.FromArgb(119, 130, 122) : evictionQueued ? Color.FromArgb(76, 112, 88) : Color.FromArgb(24, 104, 56);
            using (var fill = new SolidBrush(face)) graphics.FillEllipse(fill, circle);
            if (evictionQueued)
            {
                using (var border = new Pen(Color.FromArgb(160, 182, 168), Math.Max(1f, MapStyle.DevicePixels(this, .8f))))
                    graphics.DrawEllipse(border, circle);
            }
            if (Focused && ShowFocusCues)
            {
                using (var ring = new Pen(ink, 1f) { DashStyle = DashStyle.Dot }) graphics.DrawEllipse(ring, circle);
            }

            GraphicsState state = graphics.Save();
            float mark = size * 0.68f;
            graphics.TranslateTransform((Width - mark) / 2f, (Height - mark) / 2f);
            graphics.ScaleTransform(mark / 24f, mark / 24f);
            using (var pen = new Pen(ink, 1.85f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var boot = new GraphicsPath())
            {
                boot.AddLines(new[] { new PointF(3, 6), new PointF(9, 6), new PointF(10, 13), new PointF(15, 14) });
                boot.AddBezier(15, 14, 18.5f, 14.5f, 19, 18.5f, 15, 19);
                boot.AddLines(new[] { new PointF(15, 19), new PointF(4, 19), new PointF(3, 6) });
                boot.CloseFigure();
                graphics.DrawPath(pen, boot);
                if (evictionQueued)
                {
                    graphics.DrawArc(pen, 14, 4, 8, 8, 185, 205);
                    graphics.DrawLines(pen, new[] { new PointF(14, 5), new PointF(14, 9), new PointF(18, 9) });
                }
                else
                {
                    graphics.DrawLine(pen, 15, 11, 22, 4);
                    graphics.DrawLines(pen, new[] { new PointF(17, 4), new PointF(22, 4), new PointF(22, 9) });
                }
            }
            graphics.Restore(state);
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed class ResidentSkillRow
    {
        public ulong Id;
        public string Name;
        public float? Experience;
        public float? Maximum;
    }

    internal sealed class ResidentSimRow
    {
        public ulong Id, SpouseId;
        public string Name, FirstName, LastName;
        public bool CanRename;
        public ulong? Age;
        public readonly List<ResidentSkillRow> Skills = new List<ResidentSkillRow>();
        public readonly List<ResidentRelationRow> Relations = new List<ResidentRelationRow>();
        public override string ToString() { return Name; }
    }

    internal sealed class ResidentRelationRow
    {
        public ulong TargetId;
        public ulong? Type;
        public string Name, Label;
        public override string ToString() { return Label + " · " + Name; }
    }

    internal enum HouseholdEditorSection { Funds, Skills }

    internal sealed class HouseholdEditorForm : PlacementDialog
    {
        private const int BeforeLevelColumn = 1, AfterLevelColumn = 2;
        private static readonly Color PendingSkill = Color.FromArgb(132, 47, 65);
        private readonly ExistingFamily family;
        private readonly List<ResidentSimRow> roster;
        private readonly bool canEdit;
        private readonly bool skillEditing;
        private readonly bool isTray;
        private readonly HouseholdEditorSection section;
        private readonly TextBox familyName, description, funds;
        private readonly TextBox firstName, lastName;
        private readonly ComboBox sims;
        private readonly DataGridView skills;
        private readonly Button toggleSkill;
        private readonly Label nameStatus;
        private readonly Label status = Caption(String.Empty);
        private readonly Dictionary<Tuple<ulong, ulong>, EditorSaveChange> changedSkills;
        private readonly Dictionary<ulong, EditorSaveChange> changedNames;
        private bool filling;
        public List<EditorSaveChange> Changes { get; private set; }
        public event Action EditsConfirmed;
        public event Action EditCancelled;

        public HouseholdEditorForm(ExistingFamily resident, List<ResidentSimRow> members,
            List<EditorSaveChange> pending, HouseholdEditorSection section, bool canWrite, bool canEditSkills,
            ulong? selectedSimId = null, bool tray = false)
            : base(SectionTitle(section), 690, 518)
        {
            family = resident;
            roster = members;
            canEdit = canWrite;
            skillEditing = canWrite && canEditSkills;
            isTray = tray;
            this.section = section;
            bool showSkills = section == HouseholdEditorSection.Skills;
            var edits = pending.Where(item => item.HouseholdId == family.Id && IsSectionEdit(item, section)).ToList();
            var body = showSkills ? LayoutRows(35, 32, 0, 27, 47) : LayoutRows(35, 0, 27, 47);
            body.Controls.Add(Caption(SectionTitle(section), true), 0, 0);
            int contentRow = showSkills ? 2 : 1;
            if (showSkills) {
                firstName = new TextBox { Dock = DockStyle.Fill, MaxLength = 64 };
                lastName = new TextBox { Dock = DockStyle.Fill, MaxLength = 64 };
                sims = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                    Margin = new Padding(0, 4, 0, 4) };
                skills = Grid(T("기술", "Skill"), T("현재 레벨", "Current level"), T("설정할 레벨", "Set level"));
                toggleSkill = ActionButton(String.Empty, 170);
                nameStatus = Caption(String.Empty);
                changedSkills = new Dictionary<Tuple<ulong, ulong>, EditorSaveChange>();
                changedNames = new Dictionary<ulong, EditorSaveChange>();
                foreach (var edit in edits) {
                    if (edit.SkillId.HasValue) changedSkills[Tuple.Create(edit.SimId.Value, edit.SkillId.Value)] = edit;
                    if (edit.FirstName != null || edit.LastName != null) changedNames[edit.SimId.Value] = edit;
                }
                foreach (var sim in roster) sims.Items.Add(sim);
                sims.Enabled = roster.Count > 0;
                body.Controls.Add(sims, 0, 1);
                body.Controls.Add(BuildSkillsSection(), 0, contentRow);
                sims.SelectedIndexChanged += (sender, args) => FillSim();
                firstName.TextChanged += (sender, args) => RememberSimName();
                lastName.TextChanged += (sender, args) => RememberSimName();
                if (sims.Items.Count > 0) sims.SelectedIndex = Math.Max(0, roster.FindIndex(sim => sim.Id == selectedSimId));
                else FillSim();
            }
            else {
                familyName = new TextBox { Dock = DockStyle.Fill, MaxLength = 64, Margin = new Padding(0, 5, 0, 3) };
                description = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical,
                    MaxLength = 1024, Margin = new Padding(0, 4, 0, 4) };
                funds = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 0) };
                var pendingFunds = edits.LastOrDefault(item => item.Funds.HasValue);
                var pendingName = edits.LastOrDefault(item => item.HouseholdName != null);
                var pendingDescription = edits.LastOrDefault(item => item.Description != null);
                if (pendingFunds != null) funds.Text = pendingFunds.Funds.Value.ToString(CultureInfo.InvariantCulture);
                familyName.Text = pendingName == null ? family.Name : pendingName.HouseholdName;
                description.Text = pendingDescription == null ? family.Description : pendingDescription.Description;
                body.Controls.Add(BuildFundsSection(), 0, contentRow);
            }
            body.Controls.Add(status, 0, contentRow + 1);
            var accept = ActionButton(T("✓ 편집 적용", "✓ Apply edits"), 143, true);
            accept.Enabled = canEdit;
            var close = ActionButton(T("취소", "Cancel"), 80);
            close.Click += (sender, args) => { if (EditCancelled != null) EditCancelled(); };
            accept.Click += (sender, args) => SaveChanges();
            body.Controls.Add(Footer(accept, close), 0, contentRow + 2);
        }

        private static string T(string ko, string en) { return EditorLocale.Text(ko, en); }

        private static string SectionTitle(HouseholdEditorSection section)
        {
            return section == HouseholdEditorSection.Skills ? T("심·기술", "Sims & skills") : T("가구·자금", "Household & funds");
        }

        internal static bool IsSectionEdit(EditorSaveChange edit, HouseholdEditorSection section)
        {
            if (edit.ZoneId.HasValue || edit.EvictZoneId.HasValue || edit.Social != null || edit.RelationEdit != SimRelationEdit.None)
                return false;
            return section == HouseholdEditorSection.Skills
                ? edit.SimId.HasValue && (edit.SkillId.HasValue || edit.FirstName != null || edit.LastName != null)
                : !edit.SimId.HasValue && (edit.Funds.HasValue || edit.HouseholdName != null || edit.Description != null);
        }

        private static TableLayoutPanel EditorLayout(params float[] heights)
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = heights.Length,
                Padding = new Padding(12, 7, 12, 7) };
            foreach (var height in heights)
                table.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            return table;
        }

        private Control BuildFundsSection()
        {
            var table = EditorLayout(33, 33, 31, 31, 27, 56, 0);
            string formatted = family.Funds.HasValue ? "§" + family.Funds.Value.ToString("N0") : T("확인 필요", "Unknown");
            table.Controls.Add(Caption(T("현재 가구 자금  ", "Current funds  ") + formatted), 0, 0);
            var edit = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            edit.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            edit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            edit.Controls.Add(Caption(T("새 자금", "New funds")), 0, 0);
            funds.Enabled = canEdit && (isTray || family.Funds.HasValue);
            edit.Controls.Add(funds, 1, 0);
            table.Controls.Add(edit, 0, 1);
            var rename = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rename.Controls.Add(Caption(T("가족 이름", "Family name")), 0, 0);
            familyName.Enabled = canEdit;
            rename.Controls.Add(familyName, 1, 0);
            table.Controls.Add(rename, 0, 2);
            table.Controls.Add(Caption(T("금액을 비워 두면 현재 세이브 값을 사용합니다.", "Leave the amount blank to keep the current funds.")), 0, 3);
            table.Controls.Add(Caption(T("가구 설명", "Household description")), 0, 4);
            description.Enabled = canEdit;
            table.Controls.Add(description, 0, 5);
            var names = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
            foreach (ResidentSimRow sim in roster) names.Items.Add(sim.Name);
            if (roster.Count == 0) names.Items.Add(T("가구원 이름을 읽지 못했습니다.", "Household members could not be read."));
            table.Controls.Add(names, 0, 6);
            return table;
        }

        private Control BuildSkillsSection()
        {
            var table = EditorLayout(35, 26, 28, 0, 44);
            var rename = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = Padding.Empty };
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, EditorLocale.English ? 67 : 43));
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, EditorLocale.English ? 67 : 34));
            rename.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            rename.Controls.Add(Caption(T("이름", "First name")), 0, 0);
            rename.Controls.Add(firstName, 1, 0);
            rename.Controls.Add(Caption(T("성", "Last name")), 2, 0);
            rename.Controls.Add(lastName, 3, 0);
            table.Controls.Add(rename, 0, 0);
            table.Controls.Add(nameStatus, 0, 1);
            table.Controls.Add(Caption(skillEditing
                ? T("설정할 레벨을 목록에서 선택하세요.", "Select the level from the list.")
                : T("기술 정보는 읽기 전용입니다.", "Skill information is read-only.")), 0, 2);
            skills.ReadOnly = !skillEditing;
            skills.SelectionMode = DataGridViewSelectionMode.CellSelect;
            skills.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            skills.Columns[0].ReadOnly = true;
            skills.Columns[BeforeLevelColumn].ReadOnly = true;
            skills.CellValueChanged += StoreSkillLevel;
            skills.CurrentCellDirtyStateChanged += (sender, args) => {
                if (skills.IsCurrentCellDirty && skills.CurrentCell is DataGridViewComboBoxCell)
                    skills.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            skills.CellClick += (sender, args) => {
                if (args.RowIndex < 0 || args.ColumnIndex != AfterLevelColumn ||
                    !(skills.CurrentCell is DataGridViewComboBoxCell) || !skills.BeginEdit(true)) return;
                var selector = skills.EditingControl as ComboBox;
                if (selector != null) selector.DroppedDown = true;
            };
            skills.SelectionChanged += (sender, args) => RefreshSkillAction();
            skills.KeyDown += (sender, args) => {
                if (args.KeyCode != Keys.Delete || skills.IsCurrentCellInEditMode || !toggleSkill.Enabled) return;
                ToggleSelectedSkill();
                args.Handled = args.SuppressKeyPress = true;
            };
            toggleSkill.Click += (sender, args) => ToggleSelectedSkill();
            table.Controls.Add(skills, 0, 3);
            table.Controls.Add(Footer(toggleSkill), 0, 4);
            return table;
        }

        private void FillSim()
        {
            filling = true;
            try
            {
                skills.Rows.Clear();
                var sim = sims.SelectedItem as ResidentSimRow;
                firstName.Enabled = lastName.Enabled = canEdit && sim != null && sim.CanRename;
                nameStatus.Visible = sim != null && !sim.CanRename;
                nameStatus.Text = T("이 심의 이름을 쓸 수 있는 저장 구조가 확인되지 않았습니다.", "This Sim’s name cannot be written safely.");
                EditorSaveChange nameEdit = null;
                if (sim != null) changedNames.TryGetValue(sim.Id, out nameEdit);
                firstName.Text = sim == null ? "" : nameEdit == null ? sim.FirstName : nameEdit.FirstName ?? sim.FirstName;
                lastName.Text = sim == null ? "" : nameEdit == null ? sim.LastName : nameEdit.LastName ?? sim.LastName;
                if (sim == null) return;
                foreach (ResidentSkillRow skill in sim.Skills) AddSkillRow(sim, skill);
            }
            finally { filling = false; RefreshSkillAction(); }
        }

        private void AddSkillRow(ResidentSimRow sim, ResidentSkillRow skill)
        {
            EditorSaveChange pending;
            changedSkills.TryGetValue(Tuple.Create(sim.Id, skill.Id), out pending);
            bool removed = pending != null && pending.RemoveSkill;
            float? targetXp = pending == null ? skill.Experience : pending.SkillXp;
            int currentLevel = 0, targetLevel = 0, maximum;
            bool currentKnown = skill.Experience.HasValue &&
                EditorLabels.TryGetSkillLevel(skill.Id, skill.Experience.Value, out currentLevel, out maximum);
            bool targetKnown = targetXp.HasValue &&
                EditorLabels.TryGetSkillLevel(skill.Id, targetXp.Value, out targetLevel, out maximum);
            string unknown = T("미확인", "Unknown");
            var row = skills.Rows[skills.Rows.Add(skill.Name, currentKnown ? currentLevel.ToString(CultureInfo.CurrentCulture) : unknown)];
            row.Tag = skill;
            int approvedLevel, catalogLevel;
            var after = row.Cells[AfterLevelColumn];
            if (skillEditing && currentKnown && targetKnown && skill.Maximum.HasValue &&
                EditorLabels.TryGetSkillLevel(skill.Id, skill.Maximum.Value, out approvedLevel, out catalogLevel) && targetLevel <= approvedLevel)
            {
                var selector = new DataGridViewComboBoxCell {
                    FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
                    ValueType = typeof(int),
                    ToolTipText = T("최대 레벨 ", "Maximum level ") + approvedLevel.ToString(CultureInfo.CurrentCulture)
                };
                for (int level = 0; level <= approvedLevel; level++) selector.Items.Add(level);
                row.Cells[AfterLevelColumn] = selector;
                after = selector;
                after.Value = targetLevel;
            }
            else
            {
                after.ReadOnly = true;
                after.Value = removed ? T("삭제 예정", "Removal queued") : targetKnown ? targetLevel.ToString(CultureInfo.CurrentCulture) : unknown;
                if (!removed) after.ToolTipText = T("읽기 전용 기술", "Read-only skill");
            }
            if (pending != null) after.Style.ForeColor = PendingSkill;
        }

        private void RefreshSkillAction()
        {
            var sim = sims.SelectedItem as ResidentSimRow;
            var skill = skills.CurrentRow == null ? null : skills.CurrentRow.Tag as ResidentSkillRow;
            EditorSaveChange current = null;
            if (sim != null && skill != null) changedSkills.TryGetValue(Tuple.Create(sim.Id, skill.Id), out current);
            toggleSkill.Enabled = skillEditing && sim != null && skill != null && skill.Maximum.HasValue && skill.Experience.HasValue;
            toggleSkill.Text = current != null && current.RemoveSkill ? T("삭제 예약 취소", "Undo removal") : T("선택 기술 삭제", "Remove selected skill");
        }

        private void ToggleSelectedSkill()
        {
            if (skills.IsCurrentCellInEditMode && !skills.EndEdit()) return;
            var sim = sims.SelectedItem as ResidentSimRow;
            var skill = skills.CurrentRow == null ? null : skills.CurrentRow.Tag as ResidentSkillRow;
            if (!toggleSkill.Enabled || sim == null || skill == null) return;
            int index = skills.CurrentRow.Index;
            var key = Tuple.Create(sim.Id, skill.Id);
            EditorSaveChange current;
            if (changedSkills.TryGetValue(key, out current) && current.RemoveSkill) changedSkills.Remove(key);
            else changedSkills[key] = new EditorSaveChange { HouseholdId = family.Id, SimId = sim.Id, SkillId = skill.Id, RemoveSkill = true };
            FillSim();
            skills.CurrentCell = skills.Rows[index].Cells[AfterLevelColumn];
            RefreshSkillAction();
        }

        private void StoreSkillLevel(object sender, DataGridViewCellEventArgs args)
        {
            if (filling || args.RowIndex < 0 || args.ColumnIndex != AfterLevelColumn) return;
            var row = skills.Rows[args.RowIndex];
            var skill = row.Tag as ResidentSkillRow;
            var sim = sims.SelectedItem as ResidentSimRow;
            var after = row.Cells[AfterLevelColumn] as DataGridViewComboBoxCell;
            int originalLevel, maximum;
            float xp;
            if (sim == null || skill == null || after == null || !(after.Value is int) ||
                !skillEditing || !skill.Maximum.HasValue || !skill.Experience.HasValue ||
                !EditorLabels.TryGetSkillLevel(skill.Id, skill.Experience.Value, out originalLevel, out maximum)) return;
            int level = (int)after.Value;
            if (!EditorLabels.TryGetSkillXpForLevel(skill.Id, level, out xp) || xp > skill.Maximum.Value) return;
            var key = Tuple.Create(sim.Id, skill.Id);
            EditorSaveChange pending;
            int pendingLevel;
            if (changedSkills.TryGetValue(key, out pending) && pending.SkillXp.HasValue &&
                EditorLabels.TryGetSkillLevel(skill.Id, pending.SkillXp.Value, out pendingLevel, out maximum) && pendingLevel == level) return;
            if (level == originalLevel) changedSkills.Remove(key);
            else changedSkills[key] = new EditorSaveChange { HouseholdId = family.Id, SimId = sim.Id, SkillId = skill.Id, SkillXp = xp };
            after.Style.ForeColor = level == originalLevel ? Color.Empty : PendingSkill;
        }

        private void RememberSimName()
        {
            if (filling) return;
            var sim = sims.SelectedItem as ResidentSimRow;
            if (sim == null || !sim.CanRename) return;
            string first = firstName.Text.Trim(), last = lastName.Text.Trim();
            if (first == sim.FirstName && last == sim.LastName) changedNames.Remove(sim.Id);
            else changedNames[sim.Id] = new EditorSaveChange { HouseholdId = family.Id, SimId = sim.Id,
                FirstName = first == sim.FirstName ? null : first, LastName = last == sim.LastName ? null : last };
        }

        private void SaveChanges()
        {
            if (section == HouseholdEditorSection.Skills) {
                if (skills.IsCurrentCellInEditMode && !skills.EndEdit()) return;
                var blankName = changedNames.Values.FirstOrDefault(item => item.FirstName == "");
                if (blankName != null) {
                    sims.SelectedIndex = roster.FindIndex(member => member.Id == blankName.SimId);
                    status.Text = T("심의 이름을 입력하세요.", "Enter the Sim's first name.");
                    firstName.Focus();
                    return;
                }
                Changes = changedSkills.Values.Concat(changedNames.Values).ToList();
            }
            else {
                var fundsChanges = ReadFundsChanges();
                if (fundsChanges == null) return;
                Changes = fundsChanges;
            }
            if (EditsConfirmed != null) EditsConfirmed();
        }

        private List<EditorSaveChange> ReadFundsChanges()
        {
            var result = new List<EditorSaveChange>();
            string newName = familyName.Text.Trim();
            if (newName.Length == 0)
            {
                status.Text = T("가족 이름을 입력하세요.", "Enter a household name.");
                familyName.Focus();
                return null;
            }
            if (!String.Equals(newName, family.Name, StringComparison.Ordinal))
                result.Add(new EditorSaveChange { HouseholdId = family.Id, HouseholdName = newName });
            ulong amount;
            string text = funds.Text.Trim();
            if (funds.Enabled && text.Length != 0)
            {
                if (!UInt64.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out amount))
                {
                    status.Text = T("자금은 0 이상의 정수로 입력하세요.", "Enter funds as a nonnegative whole number.");
                    funds.Focus();
                    return null;
                }
                if (amount != family.Funds) result.Add(new EditorSaveChange { HouseholdId = family.Id, Funds = amount });
            }
            if (!String.Equals(description.Text, family.Description ?? String.Empty, StringComparison.Ordinal))
                result.Add(new EditorSaveChange { HouseholdId = family.Id, Description = description.Text });
            return result;
        }
    }

    internal sealed class PickExistingFamilyForm : PlacementDialog
    {
        public ExistingFamily SelectedFamily { get; private set; }

        public PickExistingFamilyForm(string lotName, IEnumerable<ExistingFamily> candidates)
            : base(EditorLocale.Text("세이브의 미입주 가구", "Unhoused households in this save"), 595, 460)
        {
            var body = LayoutRows(34, 0, 47);
            body.Controls.Add(Caption(lotName, true), 0, 0);
            var grid = Grid(EditorLocale.Text("가구", "Household"), EditorLocale.Text("가구원", "Members"), EditorLocale.Text("자금", "Funds"));
            foreach (var family in candidates.OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                int row = grid.Rows.Add(family.Name, family.Members,
                    family.Funds.HasValue ? "§" + family.Funds.Value.ToString("N0") : EditorLocale.Text("확인 필요", "Unknown"));
                grid.Rows[row].Tag = family;
            }
            body.Controls.Add(grid, 0, 1);
            var apply = ActionButton(EditorLocale.Text("배치 예약", "Queue move-in"), 120, true);
            var close = ActionButton(EditorLocale.Text("취소", "Cancel"), 80);
            close.DialogResult = DialogResult.Cancel;
            CancelButton = close;
            Action confirm = () =>
            {
                if (grid.CurrentRow == null) return;
                SelectedFamily = grid.CurrentRow.Tag as ExistingFamily;
                if (SelectedFamily != null) DialogResult = DialogResult.OK;
            };
            apply.Click += (sender, args) => confirm();
            grid.CellDoubleClick += (sender, args) => { if (args.RowIndex >= 0) confirm(); };
            body.Controls.Add(Footer(apply, close), 0, 2);
        }
    }
}
