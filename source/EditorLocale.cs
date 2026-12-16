using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

namespace SimsTrayPlanner
{
    internal static class EditorLocale
    {
        private static readonly Dictionary<string, string> WorldNames = new Dictionary<string, string> {
            { "윌로우 크릭", "Willow Creek" }, { "오아시스 스프링스", "Oasis Springs" }, { "뉴크레스트", "Newcrest" },
            { "매그놀리아 산책로", "Magnolia Promenade" }, { "빈든부르크", "Windenburg" }, { "샌미슈노", "San Myshuno" },
            { "포가튼 할로우", "Forgotten Hollow" }, { "브린들턴 베이", "Brindleton Bay" }, { "델 솔 밸리", "Del Sol Valley" },
            { "술라니", "Sulani" }, { "글리머브룩", "Glimmerbrook" }, { "브라이트체스터", "Britechester" },
            { "코모레비산", "Mt. Komorebi" }, { "헨포드-온-베이글리", "Henford-on-Bagley" }, { "문우드 밀", "Moonwood Mill" },
            { "카퍼데일", "Copperdale" }, { "사무용 구역", "Workplaces" }, { "마법 나라", "The Magic Realm" },
            { "숲 속의 공터", "Sylvan Glade" }, { "잊혀진 동굴", "Forgotten Grotto" }, { "월드 A4910A3D", "Sixam" }
        };

        private static readonly Dictionary<string, string> VenueNames = new Dictionary<string, string> {
            { "주거", "Residential" }, { "공원", "Park" }, { "박물관", "Museum" }, { "도서관", "Library" },
            { "헬스장", "Gym" }, { "바", "Bar" }, { "카페", "Café" }, { "라운지", "Lounge" },
            { "나이트클럽", "Nightclub" }, { "소매점", "Retail" }, { "임대", "Rental" }, { "휴가용 임대", "Vacation rental" },
            { "아파트·펜트하우스", "Apartment / penthouse" }, { "아파트", "Apartment" }, { "펜트하우스", "Penthouse" },
            { "공공 수영장", "Pool" }, { "수영장", "Pool" }, { "미술관", "Arts center" }, { "예술 센터", "Arts center" },
            { "보호 공원", "National park" }, { "국립공원", "National park" }, { "해변", "Beach" }, { "온천", "Onsen" },
            { "노래방", "Karaoke bar" }, { "동물병원", "Vet clinic" }, { "주거 (세대·펜트하우스)", "Residential unit / penthouse" },
            { "고등학교", "High school" }, { "강당", "Auditorium" }, { "특수 부지", "Special venue" },
            { "일반 부지", "Generic lot" }, { "부지 유형 미확인", "Unconfirmed venue" },
            { "용도 확인 필요", "Unconfirmed venue" }, { "중고 의류·버블티점", "Thrift and bubble tea store" }
        };

        private sealed class MapTranslations
        {
            public readonly Dictionary<uint, string> Worlds = new Dictionary<uint, string>();
            public readonly Dictionary<Tuple<uint, uint, string>, string> Lots =
                new Dictionary<Tuple<uint, uint, string>, string>();
        }

        private static readonly Lazy<MapTranslations> Atlas = new Lazy<MapTranslations>(LoadAtlas);
        internal static bool English { get; set; }
        internal static string Code { get { return English ? "en" : "ko"; } }
        internal static string Text(string korean, string english) { return English ? english : korean; }
        internal static string Format(string korean, string english, params object[] args)
        {
            return String.Format(CultureInfo.CurrentCulture, Text(korean, english), args);
        }

        internal static string WorldKey(LotEntry lot)
        {
            string key;
            return Atlas.Value.Worlds.TryGetValue(lot.WorldId, out key) ? key : lot.WorldName;
        }

        internal static string World(string name)
        {
            string english;
            return English && name != null && WorldNames.TryGetValue(name, out english) ? english : name;
        }

        internal static string Lot(LotEntry lot)
        {
            string english;
            return English && Atlas.Value.Lots.TryGetValue(Tuple.Create(lot.WorldId, lot.LotId, lot.Name), out english)
                ? english : lot.Name;
        }

        internal static string Venue(string label)
        {
            if (String.IsNullOrWhiteSpace(label)) return Text("부지 유형 미확인", "Unconfirmed venue");
            if (English && label.StartsWith("용도 ID ", StringComparison.Ordinal)) return "Venue ID " + label.Substring(6);
            string english;
            return English && VenueNames.TryGetValue(label, out english) ? english : label;
        }

        private static MapTranslations LoadAtlas()
        {
            var output = new MapTranslations();
            try
            {
                using (var stream = typeof(EditorLocale).Assembly.GetManifestResourceStream("MapPhotoCatalog.json"))
                {
                    if (stream == null) return output;
                    using (var reader = new StreamReader(stream))
                    {
                        var serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        var root = serializer.DeserializeObject(reader.ReadToEnd()) as IDictionary<string, object>;
                        var namedWiki = new Dictionary<Tuple<uint, uint>, string>();
                        foreach (var wiki in Rows(root, "interactiveReferences"))
                            foreach (var marker in Rows(wiki, "verifiedLotLinks"))
                            {
                                uint world, lot;
                                if (Hex(marker, "worldId", out world) && Hex(marker, "lotId", out lot))
                                    namedWiki[Tuple.Create(world, lot)] = Name(marker, "label");
                            }
                        foreach (var world in Rows(root, "worlds"))
                        {
                            string title = Name(world, "name");
                            foreach (var site in Rows(world, "lots"))
                            {
                                uint worldId, lotId;
                                if (!Hex(site, "worldId", out worldId) || !Hex(site, "lotId", out lotId)) continue;
                                output.Worlds[worldId] = title;
                                string original = Name(site, "localizedLabel");
                                string english = Name(site, "photoLabel");
                                if (String.IsNullOrWhiteSpace(english)) namedWiki.TryGetValue(Tuple.Create(worldId, lotId), out english);
                                if (!String.IsNullOrWhiteSpace(original) && !String.IsNullOrWhiteSpace(english))
                                    output.Lots[Tuple.Create(worldId, lotId, original)] = english;
                            }
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return output;
        }

        private static IEnumerable<IDictionary<string, object>> Rows(IDictionary<string, object> root, string field)
        {
            object value;
            if (root == null || !root.TryGetValue(field, out value)) yield break;
            var list = value as IList;
            if (list == null) yield break;
            foreach (var item in list)
            {
                var row = item as IDictionary<string, object>;
                if (row != null) yield return row;
            }
        }

        private static string Name(IDictionary<string, object> row, string field)
        {
            object value;
            return row.TryGetValue(field, out value) ? value as string ?? "" : "";
        }

        private static bool Hex(IDictionary<string, object> row, string field, out uint value)
        {
            return UInt32.TryParse(Name(row, field), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }
    }
}
