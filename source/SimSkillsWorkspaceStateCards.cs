using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private void SetStateChoice(SimSkillsStateField field, decimal value)
        {
            if (field.Value == value) return;
            field.Value = value;
            var member = selected;
            if (member.StateChanged != null && member.StateChanged(field)) {
                BeginInvoke((Action)(() => {
                    if (IsDisposed || member != selected) return;
                    var scroll = detailViewport.AutoScrollPosition;
                    FillState();
                    RefreshSkillList();
                    LayoutState();
                    detailViewport.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
                    var control = stateRows.OfType<StateRow>().FirstOrDefault(row => row.Field == field);
                    if (control != null) control.FocusChoice();
                }));
            }
            RefreshApply();
        }

        private sealed class StateRow : Panel
        {
            private readonly SimSkillsWorkspace owner;
            private readonly Label caption, display;
            private readonly NumericUpDown number;
            private readonly RelationshipChip choose, include;
            private readonly MotiveMeter meter;
            private readonly bool optional;
            private ContextMenuStrip choices;
            private bool updating;
            internal readonly SimSkillsStateField Field;
            internal bool IsMotive { get { return Field.IsMotive; } }

            internal StateRow(SimSkillsWorkspace owner, SimSkillsStateField field)
            {
                this.owner = owner;
                Field = field;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                caption = Caption(field.Label);
                caption.ForeColor = MapStyle.Ink;
                display = Caption(field.DisplayValue ?? L("확인 안 됨", "Unverified"));
                display.AccessibleName = field.Label;
                Controls.AddRange(new Control[] { caption, display });
                if ((field.CanEdit || field.BrowseOptions) && field.Options.Count > 0) {
                    choose = new RelationshipChip(ChoiceText()) {
                        AccessibleName = field.Label, Name = "Choose-" + field.Key, BackColor = Color.White
                    };
                    ShowChoiceState();
                    choose.Click += (sender, args) => OpenChoices();
                    Controls.Add(choose);
                }
                else if (field.CanEdit) {
                    optional = !field.Original.HasValue;
                    number = new NumericUpDown {
                        Name = "Value-" + field.Key, AccessibleName = field.Label, Font = MapStyle.Button,
                        BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = MapStyle.Ink,
                        TextAlign = HorizontalAlignment.Center, Minimum = field.Minimum, Maximum = field.Maximum,
                        Increment = field.Increment > 0 ? field.Increment : 1,
                        DecimalPlaces = field.Increment > 0 && field.Increment < 1 ? 2 : 0,
                        Value = Math.Max(field.Minimum, Math.Min(field.Maximum, field.Value ?? 0))
                    };
                    number.ValueChanged += (sender, args) => {
                        if (!updating && number.Enabled) SetNumber(number.Value);
                    };
                    Controls.Add(number);
                    if (optional) {
                        include = new RelationshipChip(String.Empty) { BackColor = Color.White, Name = "Include-" + field.Key };
                        include.Click += (sender, args) => SetNumber(Field.Value.HasValue ? (decimal?)null : number.Value);
                        Controls.Add(include);
                    }
                }
                if (IsMotive) {
                    meter = new MotiveMeter(field, number == null ? (Action<decimal>)null : value => SetNumber(value));
                    Controls.Add(meter);
                }
                owner.tips.SetToolTip(caption, field.BlockReason ?? field.Label);
                owner.tips.SetToolTip(display, field.BlockReason ?? display.Text);
                UpdateVisuals();
            }

            internal void FocusChoice() { if (choose != null) choose.Focus(); }

            private string ChoiceText()
            {
                var option = Field.Options.FirstOrDefault(item => item.Value == Field.Value);
                return (option == null ? Field.DisplayValue ?? L("선택", "Choose") : option.Label) + "  ▾";
            }

            private void ShowChoiceState()
            {
                bool changed = Field.Value != Field.Original;
                choose.Text = ChoiceText();
                choose.Face = changed ? Color.FromArgb(227, 241, 242) : RelationshipChip.Quiet;
                var before = Field.Options.FirstOrDefault(option => option.Value == Field.Original);
                var after = Field.Options.FirstOrDefault(option => option.Value == Field.Value);
                string tip = changed && before != null && after != null ? before.Label + " → " + after.Label :
                    Field.BlockReason ?? Field.Label;
                if (after != null && after.BlockReason != null) tip += Environment.NewLine + after.BlockReason;
                owner.tips.SetToolTip(choose, tip);
                choose.Invalidate();
            }

            private void OpenChoices()
            {
                if (choices != null) return;
                var menu = new ContextMenuStrip { Font = MapStyle.Body, ShowImageMargin = false, ShowCheckMargin = true,
                    RenderMode = ToolStripRenderMode.Professional, ShowItemToolTips = true };
                choices = menu;
                foreach (var option in Field.Options) {
                    string text = Field.BrowseOptions && option.BlockReason != null ?
                        option.Label + "  ·  " + option.BlockReason : option.Label;
                    var item = new ToolStripMenuItem(text) {
                        Checked = option.Value == Field.Value,
                        Enabled = option.BlockReason == null && (Field.CanEdit || option.Value == Field.Value),
                        ToolTipText = option.BlockReason, AccessibleDescription = option.BlockReason
                    };
                    item.Click += (sender, args) => {
                        owner.SetStateChoice(Field, option.Value);
                        ShowChoiceState();
                        PositionControls();
                    };
                    menu.Items.Add(item);
                }
                menu.Closed += (sender, args) => {
                    if (choices != menu) return;
                    choices = null;
                    if (owner.IsHandleCreated && !owner.Disposing) owner.BeginInvoke((Action)menu.Dispose);
                };
                menu.Show(choose, new Point(0, choose.Height + owner.P(2)));
            }

            private void SetNumber(decimal? value)
            {
                if (value == Field.Value) return;
                Field.Value = value;
                UpdateVisuals();
                owner.RefreshApply();
            }

            private void UpdateVisuals()
            {
                bool showNumber = number != null && (!optional || Field.Value.HasValue);
                if (number != null) {
                    updating = true;
                    number.Enabled = showNumber;
                    number.Visible = showNumber;
                    if (Field.Value.HasValue) number.Value = Field.Value.Value;
                    updating = false;
                    if (include != null) {
                        include.Text = Field.Value.HasValue ? "↶" : "＋";
                        include.AccessibleName = Field.Label + " · " + (Field.Value.HasValue ?
                            L("설정 취소", "Clear override") : L("값 설정", "Set value"));
                        owner.tips.SetToolTip(include, include.AccessibleName);
                    }
                }
                display.Text = number != null ? L("기본값", "Default") : Field.DisplayValue ?? L("확인 안 됨", "Unverified");
                display.Visible = choose == null && !showNumber;
                if (meter != null) meter.Invalidate();
            }

            internal void PositionControls()
            {
                int pad = owner.P(9), gap = owner.P(6), edge = Width - pad;
                int rowHeight = IsMotive ? owner.P(32) : Height;
                if (include != null) {
                    int side = owner.P(26);
                    edge -= side;
                    include.SetBounds(edge, (rowHeight - side) / 2, side, side);
                    edge -= gap;
                }
                int desiredCaption = TextRenderer.MeasureText(caption.Text, caption.Font).Width + gap;
                int captionWidth = Math.Min(Math.Max(1, edge - pad), Math.Min(desiredCaption, Width * 48 / 100));
                if (choose != null) {
                    int width = Math.Min(edge - captionWidth - pad - gap,
                        TextRenderer.MeasureText(choose.Text, choose.Font).Width + owner.P(22));
                    int side = owner.P(28);
                    choose.SetBounds(edge - Math.Max(1, width), (rowHeight - side) / 2, Math.Max(1, width), side);
                    captionWidth = choose.Left - gap - pad;
                }
                else if (number != null) {
                    int width = owner.P(IsMotive ? 60 : 76);
                    int actual = Math.Max(1, Math.Min(width, edge - captionWidth - pad - gap));
                    number.SetBounds(edge - actual, (rowHeight - number.PreferredHeight) / 2, actual, number.PreferredHeight);
                    display.TextAlign = ContentAlignment.MiddleRight;
                    display.SetBounds(Math.Max(pad, edge - width), 0, Math.Min(width, edge - pad), rowHeight);
                    captionWidth = display.Left - gap - pad;
                }
                else {
                    int x = pad + captionWidth + gap;
                    display.TextAlign = ContentAlignment.MiddleRight;
                    display.SetBounds(x, 0, Math.Max(1, edge - x), rowHeight);
                }
                caption.SetBounds(pad, 0, Math.Max(1, captionWidth), rowHeight);
                if (meter != null) meter.SetBounds(pad, rowHeight - owner.P(1), Math.Max(1, Width - pad * 2), owner.P(21));
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                base.OnPaint(args);
                if (Width < 4 || Height < 4) return;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.FillTile(args.Graphics, new Rectangle(1, 1, Width - 3, Height - 3), owner.P(12), false);
            }

            internal void ReleaseTips()
            {
                owner.tips.SetToolTip(caption, null);
                owner.tips.SetToolTip(display, null);
                if (choose != null) owner.tips.SetToolTip(choose, null);
                if (include != null) owner.tips.SetToolTip(include, null);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && choices != null) {
                    var opened = choices;
                    choices = null;
                    opened.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        private sealed class MotiveMeter : Control
        {
            private readonly SimSkillsStateField field;
            private readonly Action<decimal> change;
            private bool dragging;

            internal MotiveMeter(SimSkillsStateField field, Action<decimal> change)
            {
                this.field = field;
                this.change = change;
                BackColor = Color.White;
                AccessibleName = field.Label;
                AccessibleRole = AccessibleRole.Slider;
                Cursor = change == null ? Cursors.Default : Cursors.Hand;
                TabStop = change != null;
                SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                    ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true);
            }

            protected override void OnPaint(PaintEventArgs args)
            {
                if (Width < 10 || Height < 10) return;
                Graphics g = args.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int y = Height / 2, radius = MapStyle.Pixels(this, 5), end = Width - 1 - radius;
                using (var line = MeterPen(Color.FromArgb(223, 228, 230))) g.DrawLine(line, radius, y, end, y);
                if (field.Value.HasValue) {
                    decimal value = field.Value.Value;
                    float position = radius + (float)((value + 100) / 200) * (end - radius);
                    Color ink = value < -35 ? Color.FromArgb(163, 89, 80) : Color.FromArgb(79, 133, 135);
                    using (var line = MeterPen(ink)) g.DrawLine(line, radius, y, Math.Max(radius + 1, position), y);
                    using (var circle = new SolidBrush(ink))
                        g.FillEllipse(circle, position - radius, y - radius, radius * 2, radius * 2);
                }
                if (Focused && ShowFocusCues) {
                    var ring = new RectangleF(1, 1, Width - 2, Height - 2);
                    using (var path = MapStyle.Round(ring, ring.Height / 2))
                    using (var pen = new Pen(MapStyle.SoftInk, MapStyle.DevicePixels(this, .85f)) { DashStyle = DashStyle.Dot })
                        g.DrawPath(pen, path);
                }
            }

            private Pen MeterPen(Color ink)
            {
                return new Pen(ink, MapStyle.Pixels(this, 4)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            }

            private void SetPosition(int x)
            {
                int inset = MapStyle.Pixels(this, 5);
                double position = Math.Max(0, Math.Min(1, (double)(x - inset) / Math.Max(1, Width - 2 * inset)));
                change((decimal)Math.Round(-100 + position * 200));
            }

            protected override void OnMouseDown(MouseEventArgs args)
            {
                base.OnMouseDown(args);
                if (args.Button != MouseButtons.Left || change == null) return;
                Focus();
                dragging = Capture = true;
                SetPosition(args.X);
            }

            protected override void OnMouseMove(MouseEventArgs args)
            {
                base.OnMouseMove(args);
                if (dragging && Capture) SetPosition(args.X);
            }

            protected override void OnMouseUp(MouseEventArgs args)
            {
                base.OnMouseUp(args);
                if (dragging && args.Button == MouseButtons.Left) { dragging = false; Capture = false; }
            }

            protected override bool IsInputKey(Keys keyData)
            {
                return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End || base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs args)
            {
                base.OnKeyDown(args);
                if (change == null) return;
                decimal value = field.Value ?? 0;
                switch (args.KeyCode) {
                    case Keys.Left: value--; break;
                    case Keys.Right: value++; break;
                    case Keys.Home: value = -100; break;
                    case Keys.End: value = 100; break;
                    default: return;
                }
                change(Math.Max(-100, Math.Min(100, value)));
                args.Handled = true;
            }

            protected override void OnGotFocus(EventArgs args) { base.OnGotFocus(args); Invalidate(); }
            protected override void OnLostFocus(EventArgs args) { base.OnLostFocus(args); Invalidate(); }
        }
    }
}
