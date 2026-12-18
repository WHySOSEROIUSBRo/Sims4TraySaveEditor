using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SimsTrayPlanner
{
    internal sealed class PhotoFrame
    {
        public string Id, WorldName, SourcePage, ContentSha256;
        public Uri ImageUri;
        public int Width, Height;
    }

    internal sealed class PhotoMapTarget
    {
        public string Title;
        public bool IsBuilding;
        public PointF Center;
        public PointF[] Outline, GlowOutline, SelectionOutline;
        public List<LotEntry> Lots = new List<LotEntry>();
    }

    internal sealed class PhotoMapView
    {
        public PhotoFrame Frame;
        public List<PhotoMapTarget> Targets = new List<PhotoMapTarget>();
    }

    internal sealed class PhotoCatalog
    {
        private sealed class Entry
        {
            public string FrameId, BuildingName;
            public ulong Key;
            public PointF Center;
            public PointF[] Outline, GlowOutline, SelectionOutline;
        }

        private readonly Dictionary<string, PhotoFrame> frames = new Dictionary<string, PhotoFrame>(StringComparer.Ordinal);
        private readonly List<Entry> entries = new List<Entry>();

        internal static PhotoCatalog LoadEmbedded()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MapPhotoCatalog.json"))
                {
                    if (stream == null) return new PhotoCatalog();
                    using (var reader = new StreamReader(stream)) return ReadJson(reader.ReadToEnd());
                }
            }
            catch (ArgumentException) { return new PhotoCatalog(); }
            catch (InvalidOperationException) { return new PhotoCatalog(); }
            catch (IOException) { return new PhotoCatalog(); }
        }

        internal static PhotoCatalog ReadJson(string json)
        {
            var result = new PhotoCatalog();
            var serializer = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024, RecursionLimit = 40 };
            Dictionary<string, object> document = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (StringValue(document, "schema") != "sims4.stage3.map-photo-research.v1") return result;
            foreach (var item in Objects(document, "frames"))
            {
                PhotoFrame frame = MakeFrame(StringValue(item, "id"), StringValue(item, "worldName"), StringValue(item, "image"),
                    StringValue(item, "crossReference"), ObjectValue(item, "width"), ObjectValue(item, "height"));
                if (frame == null || result.frames.ContainsKey(frame.Id)) continue;
                string sha = StringValue(item, "sha256");
                if (Regex.IsMatch(sha, "^[a-fA-F0-9]{64}$")) frame.ContentSha256 = sha;
                result.frames.Add(frame.Id, frame);
            }

            foreach (var world in Objects(document, "worlds"))
            foreach (var lot in Objects(world, "lots"))
            {
                var registration = Child(lot, "imageRegistration");
                string frameId = StringValue(registration, "frameId");
                PhotoFrame frame;
                ulong key;
                PointF center;
                if (!result.frames.TryGetValue(frameId, out frame) || !TryKey(lot, out key) ||
                    !TryPoint(ObjectValue(registration, "centerTopLeft"), out center)) continue;

                var building = Child(registration, "buildingAnchor");
                string buildingId = StringValue(building, "id");
                string identity = StringValue(lot, "worldId") + ":" + StringValue(lot, "lotId");
                string buildingName = String.Equals(buildingId, identity, StringComparison.OrdinalIgnoreCase)
                    ? StringValue(building, "name") : "";
                result.entries.Add(new Entry { FrameId = frame.Id, Key = key, Center = center, BuildingName = buildingName,
                    Outline = VerifiedOutline(registration, "groundOutlineStatus", "approximateGroundOutlineTopLeft"),
                    GlowOutline = VerifiedOutline(registration, "buildingGlowStatus", "buildingGlowOutline"),
                    SelectionOutline = OutlineValue(registration, "approximateSelectionOutlineTopLeft") });
            }

            foreach (var item in Objects(document, "interactiveReferences"))
            {
                var source = Child(item, "source");
                IList bounds = ObjectValue(item, "mapBounds") as IList;
                if (StringValue(item, "origin") != "bottom-left" || bounds == null || bounds.Count != 2) continue;
                IList origin = bounds[0] as IList;
                IList size = bounds[1] as IList;
                if (origin == null || origin.Count != 2 || size == null || size.Count != 2 ||
                    !IsNumericZero(origin[0]) || !IsNumericZero(origin[1])) continue;

                // Fandom markers belong only to their own declared background image and bounds.
                string background = VerifiedWikiBackground(source);
                string frameId = WikiFrameId(StringValue(source, "map"));
                object rasterHeight = frameId == "wiki-map-willow-creek" ? (object)1001 : size[1];
                PhotoFrame frame = MakeFrame(frameId, StringValue(item, "worldName"),
                    background, StringValue(source, "map"), size[0], rasterHeight);
                if (frame == null || result.frames.ContainsKey(frame.Id)) continue;
                frame.ContentSha256 = StringValue(source, "sha256");
                result.frames.Add(frame.Id, frame);
                foreach (var marker in Objects(item, "verifiedLotLinks"))
                {
                    ulong key;
                    PointF center;
                    if (TryKey(marker, out key) && TryPoint(ObjectValue(marker, "centerTopLeft"), out center))
                        result.entries.Add(new Entry { FrameId = frame.Id, Key = key, Center = center, BuildingName = "",
                            SelectionOutline = OutlineValue(marker, "approximateSelectionOutlineTopLeft") });
                }
            }
            return result;
        }

        private static string VerifiedWikiBackground(Dictionary<string, object> source)
        {
            string url = StringValue(source, "backgroundUrl");
            if (url.Length != 0) return url;
            string map = StringValue(source, "map");
            object revision = ObjectValue(source, "revision");
            if (map == "https://sims.fandom.com/wiki/Map:Windenburg" && Equals(revision, 1257159))
                return "https://static.wikia.nocookie.net/sims/images/7/70/Windenburg_map.png/revision/latest?cb=20200603163540";
            if (map == "https://sims.fandom.com/wiki/Map:Henford-on-Bagley" && Equals(revision, 1237988))
                return "https://static.wikia.nocookie.net/sims/images/9/9c/HenfordMap.png/revision/latest?cb=20210723114431";
            return "";
        }

        private static string WikiFrameId(string map)
        {
            const string prefix = "https://sims.fandom.com/wiki/Map:";
            if (!map.StartsWith(prefix, StringComparison.Ordinal)) return "";
            string slug = Regex.Replace(map.Substring(prefix.Length).ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return slug.Length == 0 ? "" : "wiki-map-" + slug;
        }

        internal PhotoMapView ForWorld(string worldName, IEnumerable<LotEntry> currentLots)
        {
            return ViewsForWorld(worldName, currentLots).FirstOrDefault();
        }

        internal List<PhotoMapView> ViewsForWorld(string worldName, IEnumerable<LotEntry> currentLots)
        {
            var views = new List<PhotoMapView>();
            if (currentLots == null) return views;
            var lotsByKey = currentLots.Where(lot => lot.WorldId != 0 && lot.LotId != 0 && lot.ZoneId != 0)
                .GroupBy(lot => BaseKey(lot.WorldId, lot.LotId)).ToDictionary(group => group.Key, group => group.ToList());

            foreach (PhotoFrame frame in frames.Values.OrderBy(item => item.Id.StartsWith("wiki-map-", StringComparison.Ordinal)))
            {
                if (!String.Equals(frame.WorldName, worldName, StringComparison.Ordinal)) continue;
                var view = new PhotoMapView { Frame = frame };
                foreach (var group in entries.Where(entry => entry.FrameId == frame.Id).GroupBy(entry => entry.Key))
                {
                    List<LotEntry> lots;
                    if (!lotsByKey.TryGetValue(group.Key, out lots)) continue;
                    Entry first = group.First();
                    bool registeredBuilding = !String.IsNullOrWhiteSpace(first.BuildingName);
                    if (group.Any(candidate => candidate.Center != first.Center || candidate.BuildingName != first.BuildingName)) continue;
                    view.Targets.Add(new PhotoMapTarget {
                        Title = registeredBuilding ? first.BuildingName : lots[0].Name,
                        IsBuilding = registeredBuilding || lots.Count > 1,
                        Center = first.Center, Outline = first.Outline, GlowOutline = first.GlowOutline,
                        SelectionOutline = first.SelectionOutline,
                        Lots = lots.OrderBy(lot => lot.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
                    });
                }
                if (view.Targets.Count > 0) views.Add(view);
            }
            return views;
        }

        internal HashSet<ulong> BuildingKeys()
        {
            return new HashSet<ulong>(entries.Where(entry => !String.IsNullOrWhiteSpace(entry.BuildingName)).Select(entry => entry.Key));
        }

        internal static ulong BaseKey(uint world, uint lot) { return ((ulong)world << 32) | lot; }

        private static PhotoFrame MakeFrame(string id, string world, string image, string source, object width, object height)
        {
            Uri uri;
            int w, h;
            if (id.Length > 96 || !Regex.IsMatch(id, "^[a-zA-Z0-9-]+$") || String.IsNullOrWhiteSpace(world) ||
                !Uri.TryCreate(image, UriKind.Absolute, out uri) || !PhotoImageStore.IsPublicReference(uri) ||
                !TryDimension(width, out w) || !TryDimension(height, out h)) return null;
            return new PhotoFrame { Id = id, WorldName = world, SourcePage = source, ImageUri = uri, Width = w, Height = h };
        }

        private static bool TryKey(Dictionary<string, object> item, out ulong key)
        {
            key = 0;
            uint world, lot;
            if (!UInt32.TryParse(StringValue(item, "worldId"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out world) ||
                !UInt32.TryParse(StringValue(item, "lotId"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out lot) ||
                world == 0 || lot == 0) return false;
            key = BaseKey(world, lot);
            return true;
        }

        private static bool TryDimension(object value, out int dimension)
        {
            dimension = 0;
            return value is int && (dimension = (int)value) > 0 && dimension <= 4096;
        }

        private static bool IsNumericZero(object value) { return value is int && (int)value == 0; }

        private static bool TryPoint(object value, out PointF point)
        {
            point = PointF.Empty;
            IList pair = value as IList;
            double x, y;
            if (pair == null || pair.Count != 2 || !TryCoordinate(pair[0], out x) || !TryCoordinate(pair[1], out y)) return false;
            point = new PointF((float)x, (float)y);
            return true;
        }

        private static bool TryCoordinate(object value, out double coordinate)
        {
            coordinate = 0;
            if (!(value is decimal || value is double || value is int)) return false;
            coordinate = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return coordinate >= 0 && coordinate <= 1;
        }

        private static PointF[] VerifiedOutline(Dictionary<string, object> registration, string status, string field)
        {
            if (StringValue(registration, status) != "verified_for_exact_photo") return null;
            return OutlineValue(registration, field);
        }

        private static PointF[] OutlineValue(Dictionary<string, object> registration, string field)
        {
            IList points = ObjectValue(registration, field) as IList;
            if (points == null || points.Count < 3 || points.Count > 64) return null;
            var outline = new PointF[points.Count];
            for (int i = 0; i < points.Count; i++) if (!TryPoint(points[i], out outline[i])) return null;
            return outline;
        }

        private static object ObjectValue(Dictionary<string, object> item, string field)
        {
            object value;
            return item != null && item.TryGetValue(field, out value) ? value : null;
        }

        private static string StringValue(Dictionary<string, object> item, string field)
        {
            return ObjectValue(item, field) as string ?? "";
        }

        private static Dictionary<string, object> Child(Dictionary<string, object> item, string field)
        {
            return ObjectValue(item, field) as Dictionary<string, object>;
        }

        private static IEnumerable<Dictionary<string, object>> Objects(Dictionary<string, object> item, string field)
        {
            IList list = ObjectValue(item, field) as IList;
            if (list == null) return Enumerable.Empty<Dictionary<string, object>>();
            return list.OfType<Dictionary<string, object>>();
        }
    }
}
