using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    // Native controls stay at their final bounds. A single surface presents the moving frame.
    internal sealed class UiSlideLayer : Control
    {
        private readonly List<SlidePart> parts = new List<SlidePart>();
        private Action<Graphics, Rectangle, double> paintBackdrop;
        private double progress;

        internal UiSlideLayer()
        {
            Dock = DockStyle.Fill;
            Visible = false;
            TabStop = false;
            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        internal void BeginFrame(double initial, Action<Graphics, Rectangle, double> backdrop)
        {
            EndFrames();
            progress = initial;
            paintBackdrop = backdrop;
        }

        internal void CapturePart(Control control, Point from, float radius, bool shadow = false, Action<Graphics> draw = null)
        {
            if (control.Width < 2 || control.Height < 2) return;
            var bitmap = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppPArgb);
            try {
                if (draw != null) {
                    using (Graphics graphics = Graphics.FromImage(bitmap)) {
                        graphics.Clear(Color.Transparent);
                        draw(graphics);
                    }
                }
                else {
                    using (Graphics graphics = Graphics.FromImage(bitmap)) graphics.Clear(control.BackColor);
                    control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                }
                if (radius > 0) {
                    var masked = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppPArgb);
                    try {
                        var bounds = new Rectangle(Point.Empty, bitmap.Size);
                        using (Graphics g = Graphics.FromImage(masked))
                        using (var shape = MapStyle.Round(bounds, radius)) {
                            g.Clear(Color.Transparent);
                            UiPaint.DrawPhoto(g, bitmap, bounds, shape, false);
                        }
                    }
                    catch { masked.Dispose(); throw; }
                    bitmap.Dispose();
                    bitmap = masked;
                }
                parts.Add(new SlidePart(bitmap, control.Location, from, radius, shadow));
            }
            catch {
                bitmap.Dispose();
                throw;
            }
        }

        internal void ShowFrames()
        {
            BringToFront();
            Visible = true;
            Invalidate();
        }

        internal void PaintFrame(double value)
        {
            progress = value;
            Invalidate();
        }

        internal void EndFrames()
        {
            Visible = false;
            foreach (var part in parts) part.Image.Dispose();
            parts.Clear();
            paintBackdrop = null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.Clear(Parent == null ? SystemColors.Control : Parent.BackColor);
            if (paintBackdrop != null) paintBackdrop(graphics, e.ClipRectangle, progress);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var part in parts)
            {
                var bounds = part.At(progress);
                if (!e.ClipRectangle.IntersectsWith(bounds)) continue;
                if (part.Shadow) PaintPanelShadow(graphics, bounds, part.Radius, this);
                graphics.DrawImageUnscaled(part.Image, bounds.Location);
            }
        }

        internal static void PaintPanelShadow(Graphics graphics, Rectangle area, float radius, Control owner)
        {
            area.Offset(0, MapStyle.Pixels(owner, 4));
            area.Inflate(MapStyle.Pixels(owner, 2), MapStyle.Pixels(owner, 2));
            using (var path = MapStyle.Round(area, radius))
            using (var brush = new SolidBrush(Color.FromArgb(44, 16, 29, 33))) graphics.FillPath(brush, path);
        }

        internal static void PaintMap(Graphics graphics, Bitmap map, Size size)
        {
            if (map == null) return;
            if (map.Size == size) graphics.DrawImageUnscaled(map, Point.Empty);
            else {
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(map, new Rectangle(Point.Empty, size));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                foreach (var part in parts) part.Image.Dispose();
                parts.Clear();
            }
            base.Dispose(disposing);
        }

        private sealed class SlidePart
        {
            internal readonly Bitmap Image;
            internal readonly float Radius;
            internal readonly bool Shadow;
            private readonly Point destination, from;

            internal SlidePart(Bitmap image, Point destination, Point from, float radius, bool shadow)
            {
                Image = image;
                this.destination = destination;
                this.from = from;
                Radius = radius;
                Shadow = shadow;
            }

            internal Rectangle At(double value)
            {
                double remaining = 1d - value;
                return new Rectangle(destination.X + (int)Math.Round(from.X * remaining),
                    destination.Y + (int)Math.Round(from.Y * remaining), Image.Width, Image.Height);
            }
        }
    }
}
