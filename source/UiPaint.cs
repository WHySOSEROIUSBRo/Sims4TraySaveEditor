using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal abstract class UiShapeButton : Button
    {
        // Map chrome can supply its sibling canvas as the background instead of
        // inheriting a flat panel color through WinForms simulated transparency.
        internal Action<Control, Graphics> BackdropPainter { get; set; }

        protected UiShapeButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs args)
        {
            if (BackdropPainter != null) BackdropPainter(this, args.Graphics);
            else base.OnPaintBackground(args);
        }

        protected void PaintFocusRing(Graphics graphics, float radius, Color color, float inset = 3)
        {
            if (!Focused || !ShowFocusCues) return;
            float margin = MapStyle.DevicePixels(this, inset);
            var bounds = new RectangleF(margin, margin, Width - 2 * margin, Height - 2 * margin);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (var shape = MapStyle.Round(bounds, Math.Min(radius, bounds.Height / 2)))
            using (var pen = new Pen(color, Math.Max(1f, MapStyle.DevicePixels(this, .85f))) { DashStyle = DashStyle.Dot })
                graphics.DrawPath(pen, shape);
        }

        protected override void OnGotFocus(EventArgs args) { Invalidate(); base.OnGotFocus(args); }
        protected override void OnLostFocus(EventArgs args) { Invalidate(); base.OnLostFocus(args); }
    }

    internal sealed class UiPhotoBox : PictureBox
    {
        internal float CornerRadius { get; set; }
        internal Color PhotoBackground { get; set; }
        internal Color PhotoBorder { get; set; }

        internal UiPhotoBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Opaque, false);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs args)
        {
            if (Image == null) { base.OnPaint(args); return; }
            if (Width < 3 || Height < 3) return;

            var bounds = CornerRadius > 0 ? new RectangleF(.5f, .5f, Width - 1, Height - 1) :
                new RectangleF(0, 0, Width, Height);
            var graphics = args.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = CornerRadius > 0 ? MapStyle.Round(bounds, MapStyle.DevicePixels(this, CornerRadius)) :
                new GraphicsPath())
            {
                if (CornerRadius <= 0) shape.AddRectangle(bounds);
                if (!PhotoBackground.IsEmpty)
                    using (var fill = new SolidBrush(PhotoBackground)) graphics.FillPath(fill, shape);
                UiPaint.DrawPhoto(graphics, Image, bounds, shape, true);
                if (!PhotoBorder.IsEmpty)
                    using (var pen = new Pen(PhotoBorder, Math.Max(1f, MapStyle.DevicePixels(this, .75f))))
                        graphics.DrawPath(pen, shape);
            }
        }
    }

    internal static class UiPaint
    {
        internal static void DrawSnapshotText(Graphics graphics, Control owner, string text, Font font,
            Rectangle area, Color color, bool centered, bool wrap = false)
        {
            // GDI TextRenderer does not write coverage to an ARGB bitmap's alpha channel.
            // The software-composited frame needs the text to carry its own opacity.
            var state = graphics.Save();
            try {
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float pixelSize = font.SizeInPoints * MapStyle.DeviceDpi(owner) / 72f;
                using (var deviceFont = new Font(font.FontFamily, pixelSize, font.Style, GraphicsUnit.Pixel))
                using (var ink = new SolidBrush(color))
                using (var format = new StringFormat { Alignment = centered ? StringAlignment.Center : StringAlignment.Near,
                    LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }) {
                    if (!wrap) format.FormatFlags |= StringFormatFlags.NoWrap;
                    graphics.DrawString(text, deviceFont, ink, area, format);
                }
            }
            finally { graphics.Restore(state); }
        }

        internal static void DrawPhoto(Graphics graphics, Image image, RectangleF bounds, GraphicsPath mask,
            bool fit, float cropAnchorY = .5f)
        {
            if (image == null || bounds.Width <= 0 || bounds.Height <= 0) return;

            float horizontal = bounds.Width / image.Width;
            float vertical = bounds.Height / image.Height;
            float scale = fit ? Math.Min(horizontal, vertical) : Math.Max(horizontal, vertical);
            float width = image.Width * scale;
            float height = image.Height * scale;
            var destination = new RectangleF(bounds.Left + (bounds.Width - width) * .5f,
                bounds.Top + (bounds.Height - height) * (fit ? .5f : cropAnchorY), width, height);

            var state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                if (fit) graphics.SetClip(destination, CombineMode.Intersect);
                using (var settings = new ImageAttributes())
                {
                    settings.SetWrapMode(WrapMode.TileFlipXY);
                    using (var brush = new TextureBrush(image, new RectangleF(0, 0, image.Width, image.Height), settings))
                    {
                        brush.ScaleTransform(scale, scale, MatrixOrder.Append);
                        brush.TranslateTransform(destination.X, destination.Y, MatrixOrder.Append);
                        // Rasterize coverage on the path, not on a binary GDI+ clip.
                        graphics.FillPath(brush, mask);
                    }
                }
            }
            finally { graphics.Restore(state); }
        }

        internal static RectangleF CenteredCircle(Size size, float inset)
        {
            float diameter = Math.Max(0, Math.Min(size.Width, size.Height) - 2f * inset);
            return new RectangleF((size.Width - diameter) * .5f, (size.Height - diameter) * .5f, diameter, diameter);
        }
    }
}
