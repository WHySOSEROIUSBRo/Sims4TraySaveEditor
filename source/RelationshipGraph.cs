using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal enum RelationshipMark { None, Wings, Heart, Devil, Dna }

    internal sealed class RelationshipChip : UiShapeButton
    {
        internal static readonly Color Ink = Color.FromArgb(30, 50, 56);
        internal static readonly Color Edge = Color.FromArgb(203, 221, 224);
        internal static readonly Color Quiet = Color.FromArgb(246, 251, 251);
        internal Color Face = Quiet, Border = Edge, MarkInk = Color.FromArgb(52, 113, 120);
        internal RelationshipMark Mark;
        private bool hot;

        internal RelationshipChip(string title)
        {
            Text = title;
            Font = MapStyle.Button;
            ForeColor = Ink;
            AutoEllipsis = true;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs args) { base.OnMouseEnter(args); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs args) { base.OnMouseLeave(args); hot = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 3 || Height <= 3) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = MapStyle.Round(bounds, bounds.Height / 2f))
            using (var fill = new SolidBrush(!Enabled ? Quiet : hot ? ControlPaint.Light(Face, .28f) : Face))
            using (var pen = new Pen(!Enabled ? Edge : hot ? MarkInk : Border,
                Math.Max(1f, MapStyle.DevicePixels(this, hot && Enabled ? 1.35f : .9f)))) {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(pen, path);
            }
            int iconSize = Mark == RelationshipMark.None ? 0 : Math.Min(MapStyle.Pixels(this, 21), Height - 9);
            int textWidth = TextRenderer.MeasureText(e.Graphics, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int left = Math.Max(6, (Width - textWidth - (iconSize == 0 ? 0 : iconSize + 5)) / 2);
            if (iconSize > 0) DrawMark(e.Graphics, Mark, new Rectangle(left, (Height - iconSize) / 2, iconSize, iconSize), MarkInk);
            int textLeft = left + (iconSize == 0 ? 0 : iconSize + 5);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(textLeft, 0, Math.Max(1, Width - textLeft - 4), Height),
                Enabled ? ForeColor : MapStyle.SoftInk, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
            PaintFocusRing(e.Graphics, Height / 2f, MarkInk);
        }

        internal static void DrawMark(Graphics graphics, RelationshipMark mark, Rectangle bounds, Color color)
        {
            var state = graphics.Save();
            graphics.TranslateTransform(bounds.X, bounds.Y);
            graphics.ScaleTransform(bounds.Width / 24f, bounds.Height / 24f);
            using (var brush = new SolidBrush(color))
            using (var pen = new Pen(color, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                if (mark == RelationshipMark.Heart) {
                    using (var path = new GraphicsPath()) {
                        path.AddBezier(12, 21, -8, 9, 5, -3, 12, 7);
                        path.AddBezier(12, 7, 19, -3, 32, 9, 12, 21);
                        graphics.FillPath(brush, path);
                    }
                }
                if (mark == RelationshipMark.Wings) {
                    using (var path = new GraphicsPath()) {
                        path.AddBezier(11, 19, 2, 18, 1, 11, 2, 4);
                        path.AddBezier(2, 4, 5, 9, 10, 8, 11, 15);
                        path.CloseFigure();
                        path.AddBezier(13, 19, 22, 18, 23, 11, 22, 4);
                        path.AddBezier(22, 4, 19, 9, 14, 8, 13, 15);
                        path.CloseFigure();
                        graphics.FillPath(brush, path);
                    }
                    using (var inner = new Pen(Color.White, 1.2f)) {
                        graphics.DrawBezier(inner, 4, 11, 5, 13, 7, 14, 9, 15);
                        graphics.DrawBezier(inner, 20, 11, 19, 13, 17, 14, 15, 15);
                    }
                }
                if (mark == RelationshipMark.Devil) {
                    graphics.FillPolygon(brush, new[] { new Point(11, 12), new Point(2, 5), new Point(1, 14),
                        new Point(5, 13), new Point(5, 17), new Point(8, 16), new Point(10, 20) });
                    graphics.FillPolygon(brush, new[] { new Point(13, 12), new Point(22, 5), new Point(23, 14),
                        new Point(19, 13), new Point(19, 17), new Point(16, 16), new Point(14, 20) });
                }
                if (mark == RelationshipMark.Dna) {
                    graphics.DrawBezier(pen, 6, 2, 6, 12, 18, 12, 18, 22);
                    graphics.DrawBezier(pen, 18, 2, 18, 12, 6, 12, 6, 22);
                    graphics.DrawLine(pen, 7, 5, 17, 5);
                    graphics.DrawLine(pen, 8, 8, 16, 8);
                    graphics.DrawLine(pen, 8, 16, 16, 16);
                    graphics.DrawLine(pen, 7, 19, 17, 19);
                }
            }
            graphics.Restore(state);
        }
    }

    internal sealed class RelationshipGraph : Control
    {
        private static readonly Color Green = Color.FromArgb(65, 128, 83);
        private static readonly Color Pink = Color.FromArgb(171, 82, 116);
        private static readonly Color Red = Color.FromArgb(165, 70, 83);
        private readonly RelationshipChip shared = new RelationshipChip("");
        private readonly RelationshipChip crush = new RelationshipChip("") { Mark = RelationshipMark.Heart };
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private SocialTarget subject, target;
        private RelationshipPairState pair;
        private ToolStripDropDown activeMenu;
        private bool fromSubject, fromTarget;
        private int sharedY, directedY;

        internal event Action<int?, int?, bool?> ScoresChanged;
        internal event Action<bool, bool> CrushChanged;
        internal event Action UndoRequested;

        internal RelationshipGraph(FamilyWorkspaceView.PhotoCache photos)
        {
            this.photos = photos;
            BackColor = Color.FromArgb(249, 252, 252);
            Font = MapStyle.Body;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            Controls.AddRange(new Control[] { shared, crush });
            shared.Click += (sender, args) => OpenRules();
            crush.Click += (sender, args) => OpenCrush();
        }

        internal void ShowPair(SocialTarget first, SocialTarget second, RelationshipPairState state)
        {
            if (activeMenu != null) activeMenu.Close();
            subject = first;
            target = second;
            pair = state;
            bool exists = subject != null && target != null;
            fromSubject = state.Memories.Any(item => item.Id == RelationshipDraft.Crush && item.FromSubject);
            fromTarget = state.Memories.Any(item => item.Id == RelationshipDraft.Crush && !item.FromSubject);
            shared.Visible = crush.Visible = exists;
            shared.Enabled = exists && state.CanEdit;
            crush.Enabled = exists && (state.CanRomance || (state.CanEdit && (fromSubject || fromTarget)));
            bool partners = exists && RelationshipDraft.ArePartners(subject, target);
            if (partners || state.Dating) SetShared(partners ? L("배우자·약혼자", "Spouse or fiancé") : L("연인", "Dating"), RelationshipMark.Heart, Pink);
            else if (state.Friendship <= -35) SetShared(L("적대", "Enemies"), RelationshipMark.Devil, Red);
            else if (state.Friendship >= 60) SetShared(L("친한 친구", "Close friends"), RelationshipMark.Wings, Green);
            else if (state.Friendship >= 35) SetShared(L("친구", "Friends"), RelationshipMark.Wings, Green);
            else if (state.Romance >= 10) SetShared(L("서로 호감", "Mutual interest"), RelationshipMark.Heart, Pink);
            else SetShared(state.Friendship == 0 ? L("관계 설정", "Set relationship") : L("지인", "Acquaintances"),
                RelationshipMark.None, Color.FromArgb(92, 123, 130));
            crush.Text = fromSubject || fromTarget ? L("짝사랑", "Crush") : L("짝사랑 방향", "Crush direction");
            crush.Face = fromSubject || fromTarget ? Color.FromArgb(249, 233, 240) : RelationshipChip.Quiet;
            crush.Border = fromSubject || fromTarget ? Color.FromArgb(220, 168, 189) : RelationshipChip.Edge;
            crush.MarkInk = Pink;
            PlaceChips();
            Invalidate();
        }

        private void SetShared(string title, RelationshipMark mark, Color ink)
        {
            shared.Text = title;
            shared.Mark = mark;
            shared.MarkInk = ink;
            shared.Face = mark == RelationshipMark.Wings ? Color.FromArgb(232, 244, 235) :
                mark == RelationshipMark.Devil ? Color.FromArgb(250, 234, 235) :
                mark == RelationshipMark.Heart ? Color.FromArgb(249, 233, 240) : RelationshipChip.Quiet;
            shared.Border = ControlPaint.Light(ink, .48f);
        }

        protected override void OnSizeChanged(EventArgs args) { base.OnSizeChanged(args); PlaceChips(); }

        private void PlaceChips()
        {
            if (shared == null || ClientSize.Width < 2) return;
            int h = P(33), w = Math.Min(Math.Max(P(148), Math.Max(MapStyle.Button.Height * 8, 50)), Math.Max(1, Width / 2));
            sharedY = Height / 2 - P(24);
            directedY = Height / 2 + P(21);
            shared.SetBounds((Width - w) / 2, sharedY - h / 2, w, h);
            crush.SetBounds((Width - w) / 2, directedY - h / 2, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 4 || Height < 4) return;
            var graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = MapStyle.Round(new Rectangle(0, 0, Width - 1, Height - 1), P(15)))
            using (var pen = new Pen(Color.FromArgb(221, 234, 235))) graphics.DrawPath(pen, path);
            if (subject == null || target == null) {
                string hint = L("왼쪽에서 가구를 고르고 상대 심을 선택하세요.", "Choose a household on the left, then select the other Sim.");
                TextRenderer.DrawText(graphics, hint, Font, ClientRectangle, MapStyle.SoftInk, TextFormatFlags.HorizontalCenter |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                return;
            }
            int size = Math.Min(P(77), Math.Max(P(43), Width / 6));
            int centerY = Height / 2 - P(4), left = Math.Max(size / 2 + P(7), Width / 6), right = Width - left;
            DrawSim(graphics, subject, left, centerY, size);
            DrawSim(graphics, target, right, centerY, size);
            int start = left + size / 2 + P(10), end = right - size / 2 - P(10);
            bool sharedRelation = shared.Mark != RelationshipMark.None || pair.Friendship != 0 || pair.Romance != 0;
            DrawArrow(graphics, start, end, sharedY, shared.MarkInk, sharedRelation, sharedRelation, !sharedRelation);
            DrawArrow(graphics, start, end, directedY, (fromSubject || fromTarget) ? Pink : RelationshipChip.Edge, fromTarget, fromSubject, true);
            if (pair.Changed) TextRenderer.DrawText(graphics, L("변경 예정", "Queued change"), MapStyle.Body,
                new Rectangle(start, directedY + P(21), Math.Max(1, end - start), P(21)), MapStyle.SoftInk,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private void DrawSim(Graphics graphics, SocialTarget sim, int cx, int cy, int size)
        {
            RelationshipPortrait.Draw(graphics, this, sim, new Rectangle(cx - size / 2, cy - size / 2, size, size), photos, true);
            int labelWidth = Math.Min(Width / 3, P(174));
            TextRenderer.DrawText(graphics, sim.Name, MapStyle.Button,
                new Rectangle(cx - labelWidth / 2, cy + size / 2 + P(6), labelWidth, P(28)), RelationshipChip.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        private void DrawArrow(Graphics graphics, int start, int end, int y, Color color, bool left, bool right, bool dotted)
        {
            if (end <= start) return;
            int head = P(7);
            using (var pen = new Pen(color, Math.Max(1, P(2))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                if (dotted) pen.DashStyle = DashStyle.Dash;
                graphics.DrawLine(pen, start, y, end, y);
                pen.DashStyle = DashStyle.Solid;
                if (left) graphics.DrawLines(pen, new[] { new Point(start + head, y - head / 2), new Point(start, y), new Point(start + head, y + head / 2) });
                if (right) graphics.DrawLines(pen, new[] { new Point(end - head, y - head / 2), new Point(end, y), new Point(end - head, y + head / 2) });
            }
        }

        protected override void OnMouseUp(MouseEventArgs args)
        {
            base.OnMouseUp(args);
            if (args.Button != MouseButtons.Left || subject == null || target == null || args.X < Width / 4 || args.X > 3 * Width / 4) return;
            if (shared.Enabled && Math.Abs(args.Y - sharedY) < P(13)) OpenRules();
            else if (crush.Enabled && Math.Abs(args.Y - directedY) < P(13)) OpenCrush();
        }

        private void OpenRules()
        {
            if (pair == null || !pair.CanEdit) return;
            var content = MenuBody();
            content.Controls.Add(new Label { Text = L("어떤 관계로 할까요?", "What is their relationship?"), Font = MapStyle.Button, AutoSize = true, Margin = new Padding(8, 8, 8, 6) });
            var choices = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(5, 0, 5, 6) };
            content.Controls.Add(choices);
            var friendship = new ScoreEditor(this, L("친밀도", "Friendship"), pair.SavedFriendship, pair.Friendship, true);
            var romance = new ScoreEditor(this, L("로맨스", "Romance"), pair.SavedRomance, pair.Romance, pair.CanRomance);
            bool dating = pair.Dating;
            var datingSwitch = new RelationshipChip("") { Size = new Size(P(160), P(33)), Enabled = pair.CanDate, Mark = RelationshipMark.Heart };
            Action refreshDating = () => { datingSwitch.Text = dating ? L("연인 관계 해제", "End dating") : L("연인 관계로 설정", "Make them a couple"); };
            datingSwitch.Click += (sender, args) => { dating = !dating; refreshDating(); };
            refreshDating();
            AddChoice(choices, L("친구", "Friends"), RelationshipMark.Wings, Green, true, () => friendship.Value = 55);
            AddChoice(choices, L("연인", "Dating"), RelationshipMark.Heart, Pink, pair.CanDate && pair.CanRomance,
                () => { dating = true; romance.Value = Math.Max(romance.Value, 65); refreshDating(); });
            AddChoice(choices, L("적대", "Enemies"), RelationshipMark.Devil, Red, true, () => friendship.Value = -85);
            AddChoice(choices, L("지인", "Acquaintances"), RelationshipMark.None, RelationshipChip.Ink, true, () => friendship.Value = 10);
            content.Controls.Add(friendship);
            content.Controls.Add(romance);
            if (pair.CanDate) content.Controls.Add(datingSwitch);
            AddMenuAction(content, L("확인", "Apply to diagram"), () => {
                if (ScoresChanged != null) ScoresChanged(friendship.Value, pair.CanRomance ? (int?)romance.Value : null, pair.CanDate ? (bool?)dating : null);
            });
            if (pair.Changed) AddMenuAction(content, L("이 관계의 예약 취소", "Undo queued changes for this pair"), () => { if (UndoRequested != null) UndoRequested(); });
            AddMenuAction(content, L("뒤로", "Back"), () => shared.Focus());
            ShowMenu(shared, content);
        }

        private void OpenCrush()
        {
            var content = MenuBody();
            content.Controls.Add(new Label { Text = L("누가 짝사랑하나요?", "Who has the crush?"), Font = MapStyle.Button, AutoSize = true, Margin = new Padding(8, 8, 8, 6) });
            AddCrushDirection(content, subject.Name + " → " + target.Name, true, fromSubject);
            AddCrushDirection(content, subject.Name + " ← " + target.Name, false, fromTarget);
            AddMenuAction(content, L("뒤로", "Back"), () => crush.Focus());
            ShowMenu(crush, content);
        }

        private void AddCrushDirection(FlowLayoutPanel content, string names, bool forward, bool active)
        {
            var option = new RelationshipChip(names + (active ? L(" · 해제", " · Remove") : "")) {
                Mark = RelationshipMark.Heart, MarkInk = Pink, Enabled = active || pair.CanRomance,
                Size = new Size(P(320), P(37)), Face = active ? Color.FromArgb(249, 233, 240) : RelationshipChip.Quiet };
            option.Click += (sender, args) => { if (activeMenu != null) activeMenu.Close(); if (CrushChanged != null) CrushChanged(forward, !active); };
            content.Controls.Add(option);
        }

        private void AddChoice(FlowLayoutPanel content, string title, RelationshipMark mark, Color ink, bool enabled, Action run)
        {
            var item = new RelationshipChip(title) { Mark = mark, MarkInk = ink, Enabled = enabled, Size = new Size(P(94), P(35)) };
            item.Click += (sender, args) => run();
            content.Controls.Add(item);
        }

        private void AddMenuAction(FlowLayoutPanel content, string title, Action run)
        {
            var action = new RelationshipChip(title) { Size = new Size(P(230), P(33)) };
            action.Click += (sender, args) => { if (activeMenu != null) activeMenu.Close(); run(); };
            content.Controls.Add(action);
        }

        private static FlowLayoutPanel MenuBody()
        {
            return new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, Padding = new Padding(7), BackColor = Color.FromArgb(249, 252, 252), Font = MapStyle.Body };
        }

        private void ShowMenu(Control anchor, FlowLayoutPanel content)
        {
            if (activeMenu != null) activeMenu.Close();
            var menu = new ToolStripDropDown { Padding = Padding.Empty };
            menu.Items.Add(new ToolStripControlHost(content) { Margin = Padding.Empty, Padding = Padding.Empty });
            var owner = FindForm() as Control ?? this;
            menu.Closed += (sender, args) => {
                if (activeMenu == menu) activeMenu = null;
                if (owner.IsHandleCreated && !owner.IsDisposed) owner.BeginInvoke(new Action(menu.Dispose));
            };
            activeMenu = menu;
            var bounds = Screen.FromControl(anchor).WorkingArea;
            Point below = anchor.PointToScreen(new Point(0, anchor.Height + P(3)));
            Size size = content.GetPreferredSize(Size.Empty);
            int y = below.Y + size.Height > bounds.Bottom ? anchor.PointToScreen(Point.Empty).Y - size.Height - P(3) : below.Y;
            menu.Show(new Point(Math.Max(bounds.Left, Math.Min(below.X, bounds.Right - size.Width)), Math.Max(bounds.Top, y)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && activeMenu != null) {
                var menu = activeMenu;
                menu.Close();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }

        private int P(float value) { return MapStyle.Pixels(this, value); }
        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }

        private sealed class ScoreEditor : Panel
        {
            private readonly TrackBar scale;
            internal int Value { get { return scale.Value; } set { scale.Value = value; } }

            internal ScoreEditor(RelationshipGraph owner, string title, float? baseline, int value, bool editable)
            {
                Size = new Size(owner.P(390), owner.P(60));
                Margin = new Padding(8, 0, 8, 3);
                var header = new Label { Font = MapStyle.Button, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Top, Height = owner.P(24) };
                scale = new TrackBar { Minimum = -100, Maximum = 100, TickStyle = TickStyle.None, Value = value, AutoSize = false,
                    Dock = DockStyle.Bottom, Height = owner.P(31), Enabled = editable, AccessibleName = title };
                UpdateHeader(header, title, baseline, value);
                scale.ValueChanged += (sender, args) => UpdateHeader(header, title, baseline, scale.Value);
                Controls.AddRange(new Control[] { header, scale });
            }

            private static void UpdateHeader(Label header, string title, float? baseline, int value)
            {
                header.Text = title + "   " + (baseline ?? 0).ToString("0.##", CultureInfo.CurrentCulture) + " → " + value.ToString(CultureInfo.CurrentCulture);
            }
        }
    }
}
