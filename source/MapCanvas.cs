using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class MapLotPreview
    {
        internal string Text, Photo;
        internal bool? AvailableForMoveIn;
    }

    internal sealed class MapCanvas : Control
    {
        private static readonly Color Ink = MapStyle.Ink;
        private static readonly Color Muted = MapStyle.SoftInk;
        private static readonly Color Free = Color.FromArgb(16, 95, 84);
        private static readonly Color Other = Color.FromArgb(47, 65, 69);
        private static readonly Color Surface = Color.FromArgb(239, 244, 241);
        private static readonly Font Heading = MapStyle.CreateFont(12F, FontStyle.Bold);
        private static readonly Font Body = MapStyle.CreateFont(9F, FontStyle.Regular);
        private static readonly Font Badge = MapStyle.CreateFont(8F, FontStyle.Bold);
        internal Action<Graphics> DrawToolbar;
        internal Action<bool> FramePainted;
        internal int PaintSequence { get; private set; }
        private const float HitRadius = 14F;
        private static readonly HashSet<string> MapHeaderFrames = new HashSet<string>(StringComparer.Ordinal) {
            "brindleton-simscommunity-2017", "britechester-simsation-unlabelled", "copperdale-chatelain-original-2026",
            "del-sol-valley-simsation-unlabelled", "forgotten-hollow-simsation", "glimmerbrook-simsation", "komorebi-simsation-clean",
            "magnolia-chatelain-original", "newcrest-thetab-2023", "oasis-original-before", "san-myshuno-simsation-unlabelled",
            "sulani-simsation-clean", "wiki-map-henford-on-bagley", "wiki-map-windenburg", "willow-simscommunity-2015"
        };

        private sealed class Hit
        {
            public PhotoMapTarget Target;
            public PointF Center;
            public PointF[] Outline, GlowOutline, SelectionOutline;
        }

        private readonly List<Hit> hits = new List<Hit>();
        private Dictionary<ulong, MapLotPreview> projected = new Dictionary<ulong, MapLotPreview>();
        private readonly FamilyWorkspaceView.PhotoCache tipPhotos;
        private PhotoMapView view;
        private Bitmap image;
        private RectangleF photoRect, visiblePhoto, visibleSource;
        private Hit hover;
        private ulong? selectedZone;
        private string world;
        private int total;
        private bool loading;

        internal event Action<LotEntry> LotSelected;
        internal event Action<PhotoMapTarget> BuildingSelected;
        internal int LocatedCount { get { return hits.SelectMany(hit => hit.Target.Lots).Select(lot => lot.ZoneId).Distinct().Count(); } }
        internal string DisplayedFrameId { get { return loading || image == null || view == null ? null : view.Frame.Id; } }
        internal bool IsLoading { get { return loading; } }

        internal MapCanvas()
        {
            tipPhotos = new FamilyWorkspaceView.PhotoCache(this, ignored => Invalidate());
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Surface;
            UpdateAccessibleText();
            TabStop = false;
        }

        internal void ShowWorld(string label, List<LotEntry> worldLots, Dictionary<ulong, PointF> map,
            IEnumerable<Placement> queue, bool pending)
        {
            ShowPhotoWorld(label, worldLots, null, null, queue, pending);
        }

        internal void BeginWorldPhoto(string label, List<LotEntry> worldLots, IEnumerable<Placement> queue)
        {
            world = label ?? "";
            total = worldLots.Count;
            loading = true;
            RebuildHits();
            UpdateQueue(queue);
        }

        // The control owns a supplied bitmap. A null bitmap keeps an already displayed matching frame.
        internal void ShowPhotoWorld(string label, List<LotEntry> allLots, PhotoMapView photo, Bitmap bitmap,
            IEnumerable<Placement> queue, bool pending)
        {
            string previous = image == null || view == null ? null : view.Frame.Id;
            world = label ?? "";
            total = allLots == null ? 0 : allLots.Count;
            if (photo != null && (photo.Frame == null || photo.Frame.WorldName != world)) photo = null;
            if (bitmap != null && (photo == null || bitmap.Width != photo.Frame.Width || bitmap.Height != photo.Frame.Height))
            {
                if (!ReferenceEquals(bitmap, image)) bitmap.Dispose();
                bitmap = null;
            }
            if (bitmap != null && !ReferenceEquals(image, bitmap))
            {
                if (image != null) image.Dispose();
                image = bitmap;
            }
            else if (bitmap == null && (photo == null || !String.Equals(previous, photo.Frame.Id, StringComparison.Ordinal)))
            {
                if (image != null) image.Dispose();
                image = null;
            }
            view = photo;
            loading = pending;
            RebuildHits();
            UpdateQueue(queue);
        }

        internal void UpdateQueue(IEnumerable<Placement> queue)
        {
            UpdateAccessibleText();
            Invalidate();
        }

        internal void SetProjectedOccupants(Dictionary<ulong, MapLotPreview> occupants)
        {
            projected = occupants;
            Invalidate();
        }

        internal PointF? PhotoTargetAnchor(ulong zoneId)
        {
            Hit hit = hits.Find(item => item.Target.Lots.Any(lot => lot.ZoneId == zoneId));
            return hit == null ? (PointF?)null : hit.Center;
        }

        internal void SelectZone(ulong? zoneId)
        {
            if (selectedZone == zoneId) return;
            selectedZone = zoneId;
            Invalidate();
        }

        private void UpdateAccessibleText()
        {
            AccessibleName = String.IsNullOrWhiteSpace(world) ? EditorLocale.Text("월드 지도", "World map") :
                string.Format(EditorLocale.Text("{0} 지도", "{0} map"), EditorLocale.World(world));
            AccessibleDescription = EditorLocale.Text("지도에서 부지 영역을 선택하거나 부지 목록을 이용할 수 있습니다.",
                "Choose a lot on the map or open the lot list.");
        }

        protected override void OnResize(EventArgs e)
        {
            if (hits != null) RebuildHits();
            base.OnResize(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tipPhotos.Dispose();
            if (disposing && image != null)
            {
                image.Dispose();
                image = null;
            }
            base.Dispose(disposing);
        }

        private void RebuildHits()
        {
            hits.Clear();
            hover = null;
            Cursor = Cursors.Default;
            var layout = new RectangleF(10, 10, ClientSize.Width - 20, ClientSize.Height - 20);
            visibleSource = image == null ? RectangleF.Empty : SourceWithoutHeader(image.Size, view);
            visiblePhoto = image == null ? RectangleF.Empty : FitPhoto(layout, image.Width, (int)visibleSource.Height);
            if (visiblePhoto.IsEmpty) photoRect = RectangleF.Empty;
            else {
                float scale = visiblePhoto.Width / image.Width;
                photoRect = new RectangleF(visiblePhoto.Left, visiblePhoto.Top - visibleSource.Y * scale, visiblePhoto.Width, image.Height * scale);
            }
            if (loading || view == null || photoRect.IsEmpty) return;
            bool exactPhoto = PhotoImageStore.MatchesOriginal(view.Frame, image);
            if (!exactPhoto && !String.IsNullOrWhiteSpace(view.Frame.ContentSha256)) return;

            foreach (PhotoMapTarget target in view.Targets)
            {
                if (target.Lots.Count == 0) continue;
                hits.Add(new Hit {
                    Target = target, Center = Transform(target.Center, photoRect),
                    Outline = exactPhoto ? ToScreen(target.Outline) : null,
                    GlowOutline = exactPhoto ? ToScreen(target.GlowOutline) : null,
                    SelectionOutline = ToScreen(target.SelectionOutline)
                });
            }
        }

        internal static RectangleF SourceWithoutHeader(Size imageSize, PhotoMapView view)
        {
            int top = 0;
            if (view != null && view.Frame != null && MapHeaderFrames.Contains(view.Frame.Id)) {
                // The bundled pictures include in-game navigation painted into the top strip.
                // Leave any verified lot geometry intact and keep its original pixel coordinates.
                float limit = .049f;
                foreach (var target in view.Targets) {
                    limit = Math.Min(limit, target.Center.Y - .012f);
                    foreach (var points in new[] { target.Outline, target.GlowOutline, target.SelectionOutline })
                        if (points != null) foreach (var point in points) limit = Math.Min(limit, point.Y - .005f);
                }
                top = Math.Max(0, (int)Math.Ceiling(imageSize.Height * limit));
            }
            return new RectangleF(0, top, imageSize.Width, imageSize.Height - top);
        }

        private PointF[] ToScreen(PointF[] normalizedOutline)
        {
            return normalizedOutline == null ? null : normalizedOutline.Select(point => Transform(point, photoRect)).ToArray();
        }

        internal static RectangleF FitPhoto(RectangleF area, int width, int height)
        {
            if (area.Width <= 0 || area.Height <= 0 || width <= 0 || height <= 0) return RectangleF.Empty;
            float scale = Math.Min(area.Width / width, area.Height / height);
            float fitWidth = width * scale, fitHeight = height * scale;
            return new RectangleF(area.Left + (area.Width - fitWidth) / 2, area.Top + (area.Height - fitHeight) / 2,
                fitWidth, fitHeight);
        }

        internal static PointF Transform(PointF normalized, RectangleF rectangle)
        {
            return new PointF(rectangle.Left + normalized.X * rectangle.Width, rectangle.Top + normalized.Y * rectangle.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            PaintFrame(e.Graphics, true, true);
            unchecked { PaintSequence++; }
            if (!loading && FramePainted != null) FramePainted(image != null && !photoRect.IsEmpty);
        }

        internal Bitmap CaptureFrame(bool includeToolbar)
        {
            if (Width < 2 || Height < 2) return null;
            var bitmap = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try {
                using (var graphics = Graphics.FromImage(bitmap)) {
                    graphics.Clear(BackColor);
                    PaintFrame(graphics, includeToolbar, false);
                }
                return bitmap;
            }
            catch {
                bitmap.Dispose();
                throw;
            }
        }

        private void PaintFrame(Graphics graphics, bool includeToolbar, bool includeHover)
        {
            if (image == null || photoRect.IsEmpty)
            {
                DrawEmpty(graphics);
                if (includeToolbar && DrawToolbar != null) DrawToolbar(graphics);
                return;
            }
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(image, visiblePhoto, visibleSource, GraphicsUnit.Pixel);

            GraphicsState overlay = graphics.Save();
            graphics.SetClip(visiblePhoto, CombineMode.Intersect);
            Hit highlighted = includeHover ? hover : null;
            Hit selection = selectedZone.HasValue ? hits.Find(hit => hit.Target.Lots.Any(lot => lot.ZoneId == selectedZone.Value)) : null;
            foreach (Hit hit in hits) if (hit != highlighted && hit != selection) DrawHit(graphics, hit, false);
            if (selection != null && selection != highlighted) DrawHit(graphics, selection, true);
            if (highlighted != null) DrawHit(graphics, highlighted, true);
            graphics.Restore(overlay);

            Uri sourcePage;
            string source = view.Frame.Id.StartsWith("wiki-map-", StringComparison.Ordinal) ? "The Sims Wiki" :
                Uri.TryCreate(view.Frame.SourcePage, UriKind.Absolute, out sourcePage) ? sourcePage.Host : view.Frame.ImageUri.Host;
            string caption = loading ? EditorLocale.Text("지도 불러오는 중", "Loading map") : EditorLocale.Text("지도 · ", "Map · ") + source;
            if (hits.Exists(hit => hit.SelectionOutline != null))
                caption += EditorLocale.Text(" · 선택 영역", " · Selection areas");
            else if (hits.Exists(hit => hit.GlowOutline != null))
                caption += EditorLocale.Text(" · 사진 윤곽", " · Photo outlines");
            if (hits.Count == 0 && !String.IsNullOrWhiteSpace(view.Frame.ContentSha256) && !PhotoImageStore.MatchesOriginal(view.Frame, image))
                caption = EditorLocale.Text("등록된 이미지와 파일이 다릅니다. 부지 목록에서 선택할 수 있습니다.",
                    "This image differs from the registered frame. Use the lot list to select a lot.");
            var credit = new Rectangle(16, ClientSize.Height - 76, Math.Min(302, Math.Max(150, ClientSize.Width / 3 - 18)), 22);
            using (var surface = MapStyle.Round(credit, 10))
            using (var fill = new SolidBrush(Color.FromArgb(226, 247, 253, 254)))
                graphics.FillPath(fill, surface);
            var captionArea = Rectangle.Inflate(credit, -7, 0);
            if (includeHover) TextRenderer.DrawText(graphics, caption, Body, captionArea, Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            else UiPaint.DrawSnapshotText(graphics, this, caption, Body, captionArea, Muted, false);
            if (highlighted != null && highlighted != selection) DrawTip(graphics, highlighted);
            if (includeToolbar && DrawToolbar != null) DrawToolbar(graphics);
        }

        private void DrawEmpty(Graphics graphics)
        {
            string title = total == 0 ? EditorLocale.Text("기준 세이브를 열어 주세요", "Open a save file") :
                loading ? EditorLocale.Text("월드 지도 이미지를 준비하는 중", "Loading the world map") :
                EditorLocale.Text("이 월드의 지도 이미지가 없습니다", "No map image for this world");
            string detail = total == 0 ? EditorLocale.Text("세이브의 월드와 부지를 읽으면 여기에 표시합니다.", "Worlds and lots will appear here after loading.") :
                EditorLocale.Text("부지 목록에서 이름과 점유 상태를 확인할 수 있습니다.", "The lot list shows lot names and occupancy.");
            int width = Math.Max(0, ClientSize.Width - 24);
            int middle = ClientSize.Height / 2;
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(graphics, title, Heading, new Rectangle(12, middle - 25, width, 26), Ink, flags);
            TextRenderer.DrawText(graphics, detail, Body, new Rectangle(12, middle + 4, width, 22), Muted, flags);
        }

        private bool IsAvailableForMoveIn(LotEntry lot)
        {
            MapLotPreview occupant;
            if (projected.TryGetValue(lot.ZoneId, out occupant) && occupant.AvailableForMoveIn.HasValue)
                return occupant.AvailableForMoveIn.Value;
            return PlacementRules.CanAssign(lot);
        }

        private void DrawHit(Graphics graphics, Hit hit, bool hot)
        {
            Color color = hit.Target.Lots.Any(IsAvailableForMoveIn) ? Free : Other;
            PointF[] area = hit.Outline ?? (hit.GlowOutline == null ? hit.SelectionOutline : null);
            if (hot && area != null)
            {
                Color glow = Color.FromArgb(222, 252, 255);
                using (var brush = new SolidBrush(Color.FromArgb(61, glow))) graphics.FillPolygon(brush, area);
                using (var shadow = new Pen(Color.FromArgb(85, Ink), 4F)) graphics.DrawPolygon(shadow, area);
                using (var pen = new Pen(glow, 2F)) graphics.DrawPolygon(pen, area);
            }
            if (hot && hit.GlowOutline != null)
            {
                Color glow = Color.FromArgb(222, 252, 255);
                using (var halo = new Pen(Color.FromArgb(96, glow), 7F)) graphics.DrawPolygon(halo, hit.GlowOutline);
                using (var edge = new Pen(glow, 2F)) graphics.DrawPolygon(edge, hit.GlowOutline);
            }
            if (!ShowMarker(hit)) return;
            float radius = hit.Target.IsBuilding ? 12F : 9F;
            if (hot) radius += 2F;
            var marker = new RectangleF(hit.Center.X - radius, hit.Center.Y - radius, radius * 2, radius * 2);
            using (var fill = new SolidBrush(color)) graphics.FillEllipse(fill, marker);
            using (var edge = new Pen(Color.White, hot ? 2.5F : 1.5F)) graphics.DrawEllipse(edge, marker);
            if (hit.Target.IsBuilding)
            {
                TextRenderer.DrawText(graphics, hit.Target.Lots.Count.ToString(), Badge, Rectangle.Round(marker), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            else using (var fill = new SolidBrush(Color.White)) graphics.FillEllipse(fill, hit.Center.X - 2.3F, hit.Center.Y - 2.3F, 4.6F, 4.6F);
        }

        private bool ShowMarker(Hit hit)
        {
            return hit.Target.IsBuilding || (hit.Outline == null && hit.GlowOutline == null && hit.SelectionOutline == null);
        }

        private void DrawTip(Graphics graphics, Hit hit)
        {
            string state;
            Image thumbnail = null;
            if (hit.Target.IsBuilding)
                state = EditorLocale.Format("호실 {0}개 · 입주 가능 {1}개", "{0} units · {1} available",
                    hit.Target.Lots.Count, hit.Target.Lots.Count(IsAvailableForMoveIn));
            else
            {
                LotEntry lot = hit.Target.Lots[0];
                MapLotPreview occupant;
                if (projected.TryGetValue(lot.ZoneId, out occupant) && occupant.Text != null) {
                    state = occupant.Text;
                    thumbnail = tipPhotos.Get(occupant.Photo);
                }
                else if (IsAvailableForMoveIn(lot)) state = lot.IsPlex
                    ? EditorLocale.Text("빈 세대 · 입주 가능", "Vacant unit · Move-in available")
                    : EditorLocale.Text("빈 주거 부지", "Vacant residence");
                else if (lot.Status == "occupied") state = EditorLocale.Text("거주 중", "Occupied");
                else if (lot.Status == "unknown" || lot.Status == "conflict") state = EditorLocale.Text("점유 상태 확인 필요", "Occupancy needs review");
                else if (lot.Status == "free" && lot.IsPlex && lot.VenueId == 28614UL)
                    state = EditorLocale.Text("빈 세대 · 입주 지원 안 됨", "Vacant unit · Move-in unsupported");
                else state = EditorLocale.Text("부지 정보", "Lot details");
            }
            string title = hit.Target.IsBuilding ? hit.Target.Title : EditorLocale.Lot(hit.Target.Lots[0]);
            int inset = MapStyle.Pixels(this, 8), padding = MapStyle.Pixels(this, 10), gap = MapStyle.Pixels(this, 3);
            const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int textWidth = Math.Max(TextRenderer.MeasureText(graphics, title, Badge, Size.Empty, wrap).Width,
                TextRenderer.MeasureText(graphics, state, Body, Size.Empty, wrap).Width);
            int photoWidth = thumbnail == null ? 0 : MapStyle.Pixels(this, 62);
            int width = Math.Min(ClientSize.Width - 2 * inset, Math.Min(MapStyle.Pixels(this, 350), Math.Max(MapStyle.Pixels(this, 153), textWidth + 2 * padding + photoWidth)));
            if (width <= 2 * padding + photoWidth) return;
            var measure = new Size(width - 2 * padding - photoWidth, 0);
            int headingHeight = TextRenderer.MeasureText(graphics, title, Badge, measure, wrap).Height;
            int stateHeight = TextRenderer.MeasureText(graphics, state, Body, measure, wrap).Height;
            int boxHeight = 2 * inset + Math.Max(headingHeight + gap + stateHeight, photoWidth - gap);
            int left = (int)Math.Max(inset, Math.Min(hit.Center.X - width / 2F, ClientSize.Width - width - inset));
            float topEdge = hit.Center.Y - 8F, bottomEdge = hit.Center.Y + 8F;
            IEnumerable<PointF> points = (hit.Outline ?? new PointF[0]).Concat(hit.GlowOutline ?? new PointF[0]);
            if (hit.Outline == null && hit.GlowOutline == null && hit.SelectionOutline != null) points = hit.SelectionOutline;
            foreach (PointF point in points)
            {
                topEdge = Math.Min(topEdge, point.Y);
                bottomEdge = Math.Max(bottomEdge, point.Y);
            }
            int top = (int)(topEdge >= boxHeight + 2 * inset ? topEdge - boxHeight - inset :
                Math.Max(inset, Math.Min(bottomEdge + inset, ClientSize.Height - boxHeight - inset)));
            var box = new Rectangle(left, top, width, boxHeight);
            using (var shape = MapStyle.Round(box, 11))
            using (var fill = new SolidBrush(Color.FromArgb(250, 251, 254, 255)))
            using (var edge = new Pen(Color.FromArgb(101, 168, 185)))
            {
                graphics.FillPath(fill, shape);
                graphics.DrawPath(edge, shape);
            }
            TextRenderer.DrawText(graphics, title, Badge, new Rectangle(left + padding, top + inset, measure.Width, headingHeight), Ink, wrap);
            TextRenderer.DrawText(graphics, state, Body, new Rectangle(left + padding, top + inset + headingHeight + gap, measure.Width, stateHeight), Muted, wrap);
            if (thumbnail != null) {
                var portrait = new Rectangle(box.Right - padding - photoWidth + gap, top + inset, photoWidth - gap, boxHeight - 2 * inset);
                using (var shape = MapStyle.Round(portrait, gap * 2))
                    RelationshipPortrait.DrawImage(graphics, portrait, shape, thumbnail, false);
            }
        }

        private List<Hit> FindHits(Point pointer, out bool fromContour)
        {
            fromContour = false;
            if (!visiblePhoto.Contains(pointer)) return new List<Hit>();
            var contours = hits.Where(hit => (hit.Outline != null && Contains(hit.Outline, pointer)) ||
                (hit.GlowOutline != null && Contains(hit.GlowOutline, pointer))).ToList();
            if (contours.Count > 0)
            {
                fromContour = true;
                return contours;
            }
            var selectionAreas = hits.Where(hit => hit.SelectionOutline != null && Contains(hit.SelectionOutline, pointer)).ToList();
            if (selectionAreas.Count > 0)
            {
                fromContour = true;
                return selectionAreas;
            }
            return hits.Where(hit => ShowMarker(hit) && Distance(pointer, hit.Center) <= HitRadius * HitRadius)
                .OrderBy(hit => Distance(pointer, hit.Center)).ToList();
        }

        private static float Distance(PointF a, PointF b)
        {
            float x = a.X - b.X, y = a.Y - b.Y;
            return x * x + y * y;
        }

        private static bool Contains(PointF[] contour, Point pointer)
        {
            using (var polygon = new GraphicsPath())
            {
                polygon.AddPolygon(contour);
                return polygon.IsVisible(pointer);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Hit previous = hover;
            bool fromContour;
            hover = FindHits(e.Location, out fromContour).FirstOrDefault();
            Cursor = hover == null ? Cursors.Default : Cursors.Hand;
            if (hover != previous) Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = null;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            bool fromContour;
            List<Hit> nearby = FindHits(e.Location, out fromContour);
            if (nearby.Count == 0) return;
            PhotoMapTarget first = nearby[0].Target;
            if (nearby.Count > 1 && (fromContour || Distance(nearby[0].Center, nearby[1].Center) < 100F))
            {
                var options = new PhotoMapTarget { Title = EditorLocale.Text("이 위치의 부지", "Lots at this location") };
                options.Lots = nearby.SelectMany(hit => hit.Target.Lots).GroupBy(lot => lot.ZoneId).Select(group => group.First()).ToList();
                var choose = BuildingSelected;
                if (choose != null) choose(options);
                return;
            }
            if (first.IsBuilding)
            {
                var choose = BuildingSelected;
                if (choose != null) choose(first);
            }
            else
            {
                var select = LotSelected;
                if (select != null) select(first.Lots[0]);
            }
        }
    }
}
