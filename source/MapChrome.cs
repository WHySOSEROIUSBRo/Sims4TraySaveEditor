using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal enum MapIcon { None, Globe, Save, Folder, People, List, Dots, Left, Right, Shuffle, Home, Pencil, Link, Close }

    internal static class MapStyle
    {
        public static readonly Color Ink = Color.FromArgb(34, 35, 36);
        public static readonly Color SoftInk = Color.FromArgb(83, 86, 89);
        private static readonly Dictionary<string, Image> Artwork = new Dictionary<string, Image>();
        private static readonly List<PrivateFontCollection> FontCollections = new List<PrivateFontCollection>();
        private static readonly List<GCHandle> FontMemory = new List<GCHandle>();
        private static readonly FontFamily RegularFace = LoadFontFamily("LINESeedKR-Rg.ttf");
        private static readonly FontFamily BoldFace = LoadFontFamily("LINESeedKR-Bd.ttf");
        public static readonly Font Body = CreateFont(10F, FontStyle.Regular);
        public static readonly Font Button = CreateFont(10F, FontStyle.Bold);
        public static readonly Font Heading = CreateFont(18F, FontStyle.Bold);

        [DllImport("gdi32.dll")]
        private static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, ref uint count);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetricsForDpi(int index, uint dpi);

        private static FontFamily LoadFontFamily(string file)
        {
            using (Stream source = typeof(MapStyle).Assembly.GetManifestResourceStream("EditorFont." + file)) {
                if (source == null) return null;
                using (var buffer = new MemoryStream()) {
                    source.CopyTo(buffer);
                    byte[] data = buffer.ToArray();
                    GCHandle pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                    var faces = new PrivateFontCollection();
                    try { faces.AddMemoryFont(pin.AddrOfPinnedObject(), data.Length); }
                    catch (ArgumentException) { faces.Dispose(); pin.Free(); return null; }
                    FontMemory.Add(pin);
                    FontCollections.Add(faces);
                    uint count = 0;
                    AddFontMemResourceEx(pin.AddrOfPinnedObject(), (uint)data.Length, IntPtr.Zero, ref count);
                    FontFamily[] families = faces.Families;
                    return families.Length == 0 ? null : families[0];
                }
            }
        }

        public static Font CreateFont(float size, FontStyle style)
        {
            bool bold = (style & FontStyle.Bold) != 0;
            FontFamily face = bold ? BoldFace : RegularFace;
            if (face != null) {
                // LINE Seed ships regular and bold as separate Windows family names.
                // Selecting the bold family with FontStyle.Regular uses its built-in weight.
                FontStyle physicalStyle = style & ~FontStyle.Bold;
                if (face.IsStyleAvailable(physicalStyle)) return new Font(face, size, physicalStyle);
                if (face.IsStyleAvailable(style)) return new Font(face, size, style);
            }
            return MakeFont("Malgun Gothic", "맑은 고딕", size, style);
        }

        internal const int LogicalDpi = 96;

        internal static int DeviceDpi(Control control)
        {
            // A layout can run before its child has a handle. In that case use the
            // same monitor as the hosting window instead of switching to 96 DPI.
            for (Control current = control; current != null; current = current.Parent) {
                if (!current.IsHandleCreated || current.IsDisposed) continue;
                try {
                    uint dpi = GetDpiForWindow(current.Handle);
                    if (dpi != 0) return (int)dpi;
                } catch (EntryPointNotFoundException) { }
                if (current.DeviceDpi > 0) return current.DeviceDpi;
            }
            return control != null && control.DeviceDpi > 0 ? control.DeviceDpi : LogicalDpi;
        }

        internal static float DpiScale(Control control) { return DeviceDpi(control) / (float)LogicalDpi; }
        internal static float DevicePixels(Control control, float logicalPixels) { return logicalPixels * DpiScale(control); }
        internal static int PixelsAtDpi(float logicalPixels, int dpi) { return RoundPixels(logicalPixels * dpi / LogicalDpi); }
        internal static int RoundPixels(float devicePixels) { return (int)Math.Round(devicePixels, MidpointRounding.AwayFromZero); }
        public static int Pixels(Control control, float logicalPixels) { return RoundPixels(DevicePixels(control, logicalPixels)); }

        internal static int VerticalScrollWidth(Control control) { return ScrollBarExtent(control, 2); }
        internal static int HorizontalScrollHeight(Control control) { return ScrollBarExtent(control, 3); }

        private static int ScrollBarExtent(Control control, int metric)
        {
            int dpi = DeviceDpi(control);
            try {
                int extent = GetSystemMetricsForDpi(metric, (uint)dpi);
                if (extent > 0) return extent;
            } catch (EntryPointNotFoundException) { }
            return PixelsAtDpi(17, dpi);
        }

        private static Font MakeFont(string name, string fallback, float size, FontStyle style)
        {
            var font = new Font(name, size, style);
            if (String.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase)) return font;
            font.Dispose();
            font = new Font(fallback, size, style);
            if (String.Equals(font.Name, fallback, StringComparison.OrdinalIgnoreCase) || fallback != "Malgun Gothic") return font;
            font.Dispose();
            return new Font("맑은 고딕", size, style);
        }

        public static Image IconArtwork(string name)
        {
            Image result;
            if (Artwork.TryGetValue(name, out result)) return result;
            using (Stream stream = typeof(MapStyle).Assembly.GetManifestResourceStream("ChromeIcon." + name)) {
                if (stream == null) return null;
                using (var image = Image.FromStream(stream)) result = new Bitmap(image);
            }
            Artwork.Add(name, result);
            return result;
        }

        public static GraphicsPath Round(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0) return path;
            float size = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            path.AddArc(bounds.Left, bounds.Top, size, size, 180, 90);
            path.AddArc(bounds.Right - size, bounds.Top, size, size, 270, 90);
            path.AddArc(bounds.Right - size, bounds.Bottom - size, size, size, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - size, size, size, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Icon(Graphics graphics, MapIcon icon, Rectangle box, Color ink, float scale = 1)
        {
            if (icon == MapIcon.None || box.Width <= 0 || box.Height <= 0) return;
            float fit = Math.Min(scale, Math.Min(box.Width, box.Height) / 18f);
            var state = graphics.Save();
            try {
                graphics.TranslateTransform(box.Left + box.Width / 2f, box.Top + box.Height / 2f);
                graphics.ScaleTransform(fit, fit);
                DrawIcon(graphics, icon, ink);
            }
            finally { graphics.Restore(state); }
        }

        private static void DrawIcon(Graphics graphics, MapIcon icon, Color ink)
        {
            const float x = 0, y = 0;
            using (var pen = new Pen(ink, 1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(ink))
            {
                switch (icon)
                {
                    case MapIcon.Globe:
                        graphics.DrawEllipse(pen, x - 7, y - 7, 14, 14);
                        graphics.DrawEllipse(pen, x - 3, y - 7, 6, 14);
                        graphics.DrawLine(pen, x - 6.5f, y, x + 6.5f, y);
                        break;
                    case MapIcon.Save:
                        graphics.DrawLine(pen, x, y - 7, x, y + 1);
                        graphics.DrawLines(pen, new[] {new PointF(x - 3, y - 2), new PointF(x, y + 1), new PointF(x + 3, y - 2)});
                        graphics.DrawLines(pen, new[] {new PointF(x - 7, y + 1), new PointF(x - 7, y + 6), new PointF(x + 7, y + 6), new PointF(x + 7, y + 1)});
                        break;
                    case MapIcon.Folder:
                        graphics.DrawPolygon(pen, new[] {new PointF(x - 8, y + 5), new PointF(x - 8, y - 5),
                            new PointF(x - 2, y - 5), new PointF(x, y - 3), new PointF(x + 8, y - 3), new PointF(x + 7, y + 5)});
                        graphics.DrawLine(pen, x - 6, y, x + 7, y);
                        break;
                    case MapIcon.People:
                        graphics.DrawEllipse(pen, x - 5, y - 7, 6, 6);
                        graphics.DrawArc(pen, x - 8, y, 12, 8, 184, 172);
                        graphics.DrawArc(pen, x + 1, y - 5, 5, 5, 230, 210);
                        graphics.DrawArc(pen, x + 2, y + 2, 6, 5, 270, 93);
                        break;
                    case MapIcon.List:
                        for (int i = -1; i <= 1; i++)
                        {
                            graphics.FillEllipse(brush, x - 7, y + i * 5 - 1, 2, 2);
                            graphics.DrawLine(pen, x - 3, y + i * 5, x + 7, y + i * 5);
                        }
                        break;
                    case MapIcon.Dots:
                        for (int i = -1; i <= 1; i++) graphics.FillEllipse(brush, x + i * 5 - 1.5f, y - 1.5f, 3, 3);
                        break;
                    case MapIcon.Left:
                    case MapIcon.Right:
                        float sign = icon == MapIcon.Left ? -1 : 1;
                        graphics.DrawLines(pen, new[] {new PointF(x - sign * 3, y - 6), new PointF(x + sign * 3, y), new PointF(x - sign * 3, y + 6)});
                        break;
                    case MapIcon.Shuffle:
                        graphics.DrawLines(pen, new[] { new PointF(x - 8, y - 4), new PointF(x - 4, y - 4),
                            new PointF(x + 3, y + 4), new PointF(x + 7, y + 4) });
                        graphics.DrawLines(pen, new[] { new PointF(x - 8, y + 4), new PointF(x - 4, y + 4),
                            new PointF(x + 3, y - 4), new PointF(x + 7, y - 4) });
                        graphics.DrawLines(pen, new[] { new PointF(x + 5, y - 6), new PointF(x + 8, y - 4), new PointF(x + 5, y - 2) });
                        graphics.DrawLines(pen, new[] { new PointF(x + 5, y + 2), new PointF(x + 8, y + 4), new PointF(x + 5, y + 6) });
                        break;
                    case MapIcon.Home:
                        graphics.DrawLines(pen, new[] {new PointF(x - 8, y - 1), new PointF(x, y - 7), new PointF(x + 8, y - 1)});
                        graphics.DrawRectangle(pen, x - 5.5f, y - 1, 11, 7);
                        break;
                    case MapIcon.Pencil:
                        graphics.DrawPolygon(pen, new[] {new PointF(x - 6,y + 6), new PointF(x - 5,y + 2),
                            new PointF(x + 3,y - 6), new PointF(x + 6,y - 3), new PointF(x - 2,y + 5)});
                        break;
                    case MapIcon.Link:
                        graphics.DrawEllipse(pen, x - 8, y - 4, 10, 8);
                        graphics.DrawEllipse(pen, x - 2, y - 4, 10, 8);
                        break;
                    case MapIcon.Close:
                        graphics.DrawLine(pen, x - 4, y - 4, x + 4, y + 4);
                        graphics.DrawLine(pen, x + 4, y - 4, x - 4, y + 4);
                        break;
                }
            }
        }
    }

    internal sealed class GelButton : UiShapeButton
    {
        private bool hot, pressed;
        public MapIcon Symbol { get; set; }
        public bool Highlighted { get; set; }
        public bool Bookmark { get; set; }
        public Image Art { get; set; }
        internal Image LeadingArt { get; set; }
        public bool Informational { get; set; }
        public Func<bool> ClickBlocked { get; set; }

        public GelButton()
        {
            TabStop = true;
            Font = MapStyle.Button;
            Cursor = Cursors.Hand;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width < 4 || Height < 4) return;
            using (var path = Shape(new RectangleF(0, 0, Width, Height), Bookmark, Art != null))
            {
                var previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
        }

        private GraphicsPath Shape(RectangleF bounds, bool bookmark, bool circle = false)
        {
            if (circle) {
                var face = new GraphicsPath();
                face.AddEllipse(bounds);
                return face;
            }
            if (!bookmark) return MapStyle.Round(bounds, Math.Min(MapStyle.DevicePixels(this, 15), bounds.Height / 2));
            float left = bounds.Left, right = bounds.Right, top = bounds.Top, bottom = bounds.Bottom, middle = (left + right) / 2;
            float corner = Math.Min(MapStyle.DevicePixels(this, 13), Math.Min(bounds.Width, bounds.Height));
            float notch = MapStyle.DevicePixels(this, 5);
            var path = new GraphicsPath();
            path.AddArc(left, top, corner, corner, 180, 90);
            path.AddArc(right - corner, top, corner, corner, 270, 90);
            path.AddLine(right, bottom, middle, bottom - notch);
            path.AddLine(middle, bottom - notch, left, bottom);
            path.CloseFigure();
            return path;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            DrawFace(e.Graphics);
        }

        internal void DrawFace(Graphics g)
        {
            DrawFace(g, false);
        }

        internal void DrawSnapshot(Graphics g) { DrawFace(g, true); }

        private void DrawFace(Graphics g, bool snapshot)
        {
            float edge = MapStyle.DevicePixels(this, 1);
            if (Width <= edge * 4 || Height <= edge * 5) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Art != null) {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var target = Rectangle.Round(UiPaint.CenteredCircle(ClientSize, MapStyle.DevicePixels(this, 2)));
                if (target.Width <= 0 || target.Height <= 0) return;
                using (var brush = new SolidBrush(Color.FromArgb(242, 250, 250)))
                    g.FillEllipse(brush, RectangleF.Inflate(target, -.5f, -.5f));
                using (var attributes = new ImageAttributes()) {
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    if (Informational || !Enabled) {
                        var tint = new ColorMatrix();
                        tint.Matrix33 = .49f;
                        attributes.SetColorMatrix(tint);
                    }
                    g.DrawImage(Art, target, 0, 0, Art.Width, Art.Height, GraphicsUnit.Pixel, attributes);
                }
                Color rim = !Enabled ? Color.FromArgb(157, 177, 180) :
                    hot || Focused ? Color.FromArgb(20, 93, 97) : Color.FromArgb(56, 91, 92);
                using (var outline = new Pen(rim, Math.Max(1f, MapStyle.DevicePixels(this, 1f))))
                    g.DrawEllipse(outline, target);
                return;
            }
            var rect = new RectangleF(edge, edge * (pressed ? 3 : 1), Width - 2 * edge, Height - 5 * edge);
            Color ink = Enabled ? (Highlighted ? Color.White : MapStyle.Ink) : Color.FromArgb(100, 119, 126);
            Color light = !Enabled ? Color.FromArgb(233, 240, 240) : Highlighted
                ? (hot ? Color.FromArgb(17, 158, 150) : Color.FromArgb(10, 137, 139)) : Color.White;
            Color low = !Enabled ? Color.FromArgb(208, 225, 226) : Highlighted
                ? Color.FromArgb(0, 98, 109) : (hot ? Color.FromArgb(181, 238, 240) : Color.FromArgb(218, 239, 243));
            using (var shadow = Shape(new RectangleF(edge, 3 * edge, Width - 2 * edge, Height - 4 * edge), Bookmark))
            using (var face = Shape(rect, Bookmark))
            using (var fill = new LinearGradientBrush(rect, light, low, LinearGradientMode.Vertical))
            using (var outline = new Pen(hot || Focused ? Color.FromArgb(23, 78, 85) : Color.FromArgb(70, 119, 124),
                Math.Max(1f, MapStyle.DevicePixels(this, hot || Focused ? 1.35f : .9f))))
            using (var baseFill = new SolidBrush(Color.FromArgb(160, 31, 76, 91)))
            {
                g.FillPath(baseFill, shadow);
                g.FillPath(fill, face);
                g.DrawPath(outline, face);
            }
            int y = pressed ? MapStyle.Pixels(this, 2) : 0;
            int contentHeight = Height - MapStyle.Pixels(this, 4);
            if (LeadingArt != null) {
                int inset = MapStyle.Pixels(this, 7);
                int size = Math.Min(contentHeight - inset, MapStyle.Pixels(this, 25));
                if (size > 0) {
                    var icon = new Rectangle(inset, y + (contentHeight - size) / 2, size, size);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    using (var sampling = new ImageAttributes()) {
                        sampling.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(LeadingArt, icon, 0, 0, LeadingArt.Width, LeadingArt.Height, GraphicsUnit.Pixel, sampling);
                    }
                }
            }
            else if (Symbol != MapIcon.None)
            {
                var icon = String.IsNullOrEmpty(Text) ? new Rectangle(0, y, Width, contentHeight) :
                    new Rectangle(MapStyle.Pixels(this, 8), y, MapStyle.Pixels(this, 20), contentHeight);
                MapStyle.Icon(g, Symbol, icon, ink, MapStyle.DpiScale(this));
            }
            int left = MapStyle.Pixels(this, LeadingArt != null ? 35 : Symbol == MapIcon.None ? 4 : 26);
            if (!String.IsNullOrEmpty(Text)) {
                var textArea = new Rectangle(left, y, Math.Max(1, Width - left - MapStyle.Pixels(this, 4)), Height - MapStyle.Pixels(this, 5));
                if (snapshot) UiPaint.DrawSnapshotText(g, this, Text, Font, textArea, ink, true);
                else TextRenderer.DrawText(g, Text, Font, textArea, ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping |
                    TextFormatFlags.PreserveGraphicsTranslateTransform);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnClick(EventArgs e) { if (!Informational && (ClickBlocked == null || !ClickBlocked())) base.OnClick(e); }
    }

    internal sealed class MapPill : Label
    {
        public bool WrapText { get; set; }
        internal Action<Control, Graphics> BackdropPainter { get; set; }

        public MapPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            BackColor = Color.Transparent;
        }

        private float PillRadius { get { return Math.Min(MapStyle.DevicePixels(this, 14), Height / 2f); } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width < 3 || Height < 3) return;
            using (var path = MapStyle.Round(new RectangleF(0, 0, Width, Height), PillRadius))
            {
                var previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs args)
        {
            if (BackdropPainter != null) BackdropPainter(this, args.Graphics);
            else base.OnPaintBackground(args);
        }

        protected override void OnPaint(PaintEventArgs e) { DrawFace(e.Graphics); }

        internal void DrawFace(Graphics graphics) { DrawFace(graphics, false); }

        internal void DrawSnapshot(Graphics graphics) { DrawFace(graphics, true); }

        private void DrawFace(Graphics graphics, bool snapshot)
        {
            if (Width < 3 || Height < 3) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = MapStyle.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), PillRadius))
            using (var fill = new SolidBrush(Color.FromArgb(247, 253, 254)))
                graphics.FillPath(fill, shape);
            int padding = MapStyle.Pixels(this, WrapText ? 12 : 8);
            var textArea = new Rectangle(padding, 0, Math.Max(1, Width - 2 * padding), Height);
            if (snapshot) { UiPaint.DrawSnapshotText(graphics, this, Text, Font, textArea, ForeColor, true, WrapText); return; }
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;
            flags |= WrapText ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(graphics, Text, Font, textArea, ForeColor, flags);
        }
    }
}
