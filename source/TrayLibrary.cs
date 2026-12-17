using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SimsTrayPlanner
{
    internal sealed class TrayFamily
    {
        public string FileName, Name, SourceGroup, ThumbnailPath, Status, Error, Digest;
        public List<string> Members = new List<string>();
        public readonly List<SavedSim> Sims = new List<SavedSim>();
        public readonly Dictionary<ulong, string> SimThumbnailPaths = new Dictionary<ulong, string>();
        public DateTime? LastWriteTimeUtc;
        public ulong? Funds;
        public string Description;
        public bool Added, WasNew;
        public int OutfitCount;
        public List<ulong> CasParts = new List<ulong>();
        public readonly List<string> AppearanceKeys = new List<string>();
    }

    internal static class TrayLibrary
    {
        private const int MaxHouseholdSize = 32 * 1024 * 1024;
        private const int MaxThumbnailSize = 4 * 1024 * 1024;

        private sealed class ManifestEntry
        {
            public string FileName, Digest, Group;
            public bool WasNew;
        }

        private struct WireField
        {
            public int Number, Wire, Start, Length;
            public ulong Value;
        }

        public static List<TrayFamily> Load(string profile, bool onlyAdded)
        {
            if (String.IsNullOrWhiteSpace(profile)) throw new ArgumentException("A Sims profile path is required.", "profile");
            string tray = Path.Combine(Path.GetFullPath(profile), "Tray");
            var manifest = ReadManifest();
            var liveByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var simImages = new Dictionary<ulong, List<string>>();

            if (Directory.Exists(tray))
            {
                var files = Directory.GetFiles(tray);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string extension = Path.GetExtension(file);
                    if (extension.Equals(".householdbinary", StringComparison.OrdinalIgnoreCase))
                    {
                        liveByName[Path.GetFileName(file)] = file;
                    }
                    else if (extension.Equals(".hhi", StringComparison.OrdinalIgnoreCase))
                    {
                        string instance = ItemInstance(file);
                        string current;
                        if (instance != null && (!images.TryGetValue(instance, out current) ||
                            (IsLargeThumbnail(file) && !IsLargeThumbnail(current))))
                        {
                            images[instance] = file;
                        }
                    }
                    else if (extension.Equals(".sgi", StringComparison.OrdinalIgnoreCase))
                    {
                        ulong id;
                        if (!UInt64.TryParse(ItemInstance(file), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id) || id == 0) continue;
                        List<string> candidates;
                        if (!simImages.TryGetValue(id, out candidates)) simImages.Add(id, candidates = new List<string>());
                        candidates.Add(file);
                    }
                }
            }

            var result = new List<TrayFamily>();
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ManifestEntry item in manifest)
            {
                listed.Add(item.FileName);
                string file;
                liveByName.TryGetValue(item.FileName, out file);
                result.Add(ReadFamily(file, item, images, simImages));
            }
            if (!onlyAdded)
            {
                foreach (KeyValuePair<string, string> file in liveByName)
                {
                    if (!listed.Contains(file.Key)) result.Add(ReadFamily(file.Value, null, images, simImages));
                }
            }

            result.Sort(delegate(TrayFamily left, TrayFamily right)
            {
                if (left.Added != right.Added) return left.Added ? -1 : 1;
                int byName = StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
                return byName != 0 ? byName : StringComparer.OrdinalIgnoreCase.Compare(left.FileName, right.FileName);
            });
            return result;
        }

        private static TrayFamily ReadFamily(string file, ManifestEntry entry, Dictionary<string, string> images,
            Dictionary<ulong, List<string>> simImages)
        {
            var family = new TrayFamily();
            family.FileName = entry == null ? Path.GetFileName(file) : entry.FileName;
            family.SourceGroup = entry == null ? String.Empty : entry.Group;
            family.Name = String.IsNullOrWhiteSpace(family.SourceGroup) ? family.FileName : family.SourceGroup;
            family.Added = entry != null;
            family.WasNew = entry != null && entry.WasNew;
            if (file == null)
            {
                family.Status = "Missing";
                family.Error = "Household file not found in Tray.";
                return family;
            }

            string instance = ItemInstance(family.FileName);
            if (instance != null) images.TryGetValue(instance, out family.ThumbnailPath);

            try
            {
                var info = new FileInfo(file);
                if (info.Exists) family.LastWriteTimeUtc = info.LastWriteTimeUtc;
                byte[] bytes = ReadFile(file, MaxHouseholdSize);
                family.Digest = Hash(bytes);
                family.Status = entry == null ? "Unlisted" :
                    (String.Equals(family.Digest, entry.Digest, StringComparison.OrdinalIgnoreCase) ? "Verified" : "Changed");
                PopulateHousehold(family, bytes);
                foreach (var sim in family.Sims)
                {
                    List<string> candidates;
                    if (!simImages.TryGetValue(sim.Id, out candidates)) continue;
                    string thumbnail = VerifiedThumbnail(candidates);
                    if (thumbnail != null) family.SimThumbnailPaths[sim.Id] = thumbnail;
                }
            }
            catch (IOException error) { MarkInvalid(family, error); }
            catch (UnauthorizedAccessException error) { MarkInvalid(family, error); }
            catch (InvalidDataException error) { MarkInvalid(family, error); }
            return family;
        }

        private static void MarkInvalid(TrayFamily family, Exception error)
        {
            family.Status = "Invalid";
            family.Error = error.Message;
            family.Members.Clear();
            family.Sims.Clear();
            family.SimThumbnailPaths.Clear();
            family.AppearanceKeys.Clear();
            family.CasParts.Clear();
            family.OutfitCount = 0;
        }

        private static void PopulateHousehold(TrayFamily family, byte[] bytes)
        {
            if (bytes.Length < 8) throw new InvalidDataException("Incomplete Tray header.");
            uint version = UInt32At(bytes, 0);
            if (version != 1 && version != 2) throw new InvalidDataException("Unsupported household file version " + version + ".");
            int header = version == 1 ? 8 : 16;
            if (bytes.Length < header) throw new InvalidDataException("Incomplete Tray header.");
            uint length = UInt32At(bytes, header - 4);
            if (length == 0 || length > bytes.Length - header) throw new InvalidDataException("Household payload lies outside the file.");

            WireField household = FindMessage(Fields(bytes, header, (int)length), 1);
            if (household.Length == 0) throw new InvalidDataException("Household data is missing.");
            List<WireField> fields = Fields(bytes, household.Start, household.Length);
            string name = Text(bytes, FindMessage(fields, 3));
            if (!String.IsNullOrWhiteSpace(name)) family.Name = name;
            if (fields.Any(field => field.Number == 4 && field.Wire == 0))
                family.Funds = fields.First(field => field.Number == 4 && field.Wire == 0).Value;
            family.Description = Text(bytes, FindMessage(fields, 11));

            var parts = new HashSet<ulong>();
            foreach (WireField member in fields)
            {
                if (member.Number != 6 || member.Wire != 2) continue;
                List<WireField> sim = Fields(bytes, member.Start, member.Length);
                string first = Text(bytes, FindMessage(sim, 5));
                string last = Text(bytes, FindMessage(sim, 6));
                string memberName = (first + " " + last).Trim();
                if (memberName.Length == 0) memberName = "(이름 없음)";
                family.Members.Add(memberName);
                try { family.Sims.Add(SaveCatalog.ReadTraySim(bytes, member.Start, member.Length, memberName)); }
                catch (InvalidDataException) { family.Sims.Add(new SavedSim { Name = memberName }); }
                var skin = sim.FirstOrDefault(field => field.Number == 10 && (field.Wire == 0 || field.Wire == 1));
                family.AppearanceKeys.Add(AppearanceKey(skin.Value,
                    PayloadHash(bytes, FindMessage(sim, 18)), PayloadHash(bytes, FindMessage(sim, 28)),
                    PayloadHash(bytes, FindMessage(sim, 21))));
                WireField outfitList = FindMessage(sim, 21);
                foreach (WireField outfit in Fields(bytes, outfitList.Start, outfitList.Length))
                {
                    if (outfit.Number != 1 || outfit.Wire != 2) continue;
                    family.OutfitCount++;
                    foreach (WireField partList in Fields(bytes, outfit.Start, outfit.Length))
                    {
                        if (partList.Number != 5 || partList.Wire != 2) continue;
                        CollectParts(bytes, partList, parts);
                    }
                }
            }
            if (family.Members.Count == 0) throw new InvalidDataException("No household members were found.");
            family.CasParts.AddRange(parts);
            family.CasParts.Sort();
        }

        private static void CollectParts(byte[] bytes, WireField partList, HashSet<ulong> parts)
        {
            foreach (WireField part in Fields(bytes, partList.Start, partList.Length))
            {
                if (part.Number != 1) continue;
                if ((part.Wire == 0 || part.Wire == 1 || part.Wire == 5) && part.Value != 0)
                {
                    parts.Add(part.Value);
                }
                else if (part.Wire == 2)
                {
                    if (part.Length % 8 != 0) throw new InvalidDataException("Malformed packed outfit IDs.");
                    for (int offset = part.Start; offset < part.Start + part.Length; offset += 8)
                    {
                        ulong id = UInt64At(bytes, offset);
                        if (id != 0) parts.Add(id);
                    }
                }
            }
        }

        private static List<WireField> Fields(byte[] bytes, int start, int length)
        {
            int cursor = start;
            int end = start + length;
            var result = new List<WireField>();
            while (cursor < end)
            {
                ulong tag = VarInt(bytes, ref cursor, end);
                if (tag < 8 || tag > UInt32.MaxValue) throw new InvalidDataException("Invalid Protobuf field tag.");
                var field = new WireField { Number = (int)(tag >> 3), Wire = (int)(tag & 7) };
                switch (field.Wire)
                {
                    case 0:
                        field.Value = VarInt(bytes, ref cursor, end);
                        break;
                    case 1:
                        if (end - cursor < 8) throw new InvalidDataException("Truncated fixed64 field.");
                        field.Value = UInt64At(bytes, cursor);
                        cursor += 8;
                        break;
                    case 2:
                        ulong bytesInField = VarInt(bytes, ref cursor, end);
                        if (bytesInField > (ulong)(end - cursor)) throw new InvalidDataException("Truncated byte field.");
                        field.Start = cursor;
                        field.Length = (int)bytesInField;
                        cursor += field.Length;
                        break;
                    case 5:
                        if (end - cursor < 4) throw new InvalidDataException("Truncated fixed32 field.");
                        field.Value = UInt32At(bytes, cursor);
                        cursor += 4;
                        break;
                    default:
                        throw new InvalidDataException("Unsupported Protobuf wire type " + field.Wire + ".");
                }
                result.Add(field);
                if (result.Count > 200000) throw new InvalidDataException("Too many fields in Tray message.");
            }
            return result;
        }

        private static ulong VarInt(byte[] bytes, ref int cursor, int end)
        {
            ulong value = 0;
            for (int shift = 0; shift <= 63 && cursor < end; shift += 7)
            {
                byte b = bytes[cursor++];
                if (shift == 63 && b > 1) break;
                value |= ((ulong)b & 127UL) << shift;
                if (b < 128) return value;
            }
            throw new InvalidDataException("Truncated or invalid Protobuf integer.");
        }

        private static WireField FindMessage(List<WireField> fields, int number)
        {
            foreach (WireField field in fields)
            {
                if (field.Number == number && field.Wire == 2) return field;
            }
            return new WireField();
        }

        private static string Text(byte[] bytes, WireField field)
        {
            return Encoding.UTF8.GetString(bytes, field.Start, field.Length).Trim();
        }

        private static uint UInt32At(byte[] bytes, int start)
        {
            return (uint)bytes[start] | (uint)bytes[start + 1] << 8 |
                   (uint)bytes[start + 2] << 16 | (uint)bytes[start + 3] << 24;
        }

        private static ulong UInt64At(byte[] bytes, int start)
        {
            return (ulong)UInt32At(bytes, start) | (ulong)UInt32At(bytes, start + 4) << 32;
        }

        private static List<ManifestEntry> ReadManifest()
        {
            Assembly assembly = typeof(TrayLibrary).Assembly;
            string name = null;
            foreach (string resource in assembly.GetManifestResourceNames())
            {
                if (resource.Equals("AddedTray.csv", StringComparison.OrdinalIgnoreCase) ||
                    resource.EndsWith(".AddedTray.csv", StringComparison.OrdinalIgnoreCase))
                {
                    name = resource;
                    break;
                }
            }
            if (name == null) throw new InvalidDataException("Embedded AddedTray.csv was not found.");

            var manifest = new List<ManifestEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (Stream stream = assembly.GetManifestResourceStream(name))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                foreach (List<string> row in ReadCsv(reader))
                {
                    if (row.Count == 1 && String.IsNullOrWhiteSpace(row[0])) continue;
                    if (manifest.Count == 0 && row[0].Trim().Equals("filename", StringComparison.OrdinalIgnoreCase)) continue;
                    if (row.Count < 3) throw new InvalidDataException("An AddedTray.csv row has fewer than three columns.");
                    string fileName = row[0].Trim();
                    string digest = row[1].Trim();
                    if (fileName.IndexOfAny(new char[] { '/', '\\' }) >= 0 ||
                        !Path.GetExtension(fileName).Equals(".householdbinary", StringComparison.OrdinalIgnoreCase) ||
                        !IsHex(digest, 64) || !seen.Add(fileName))
                    {
                        throw new InvalidDataException("Invalid or duplicate household manifest entry: " + fileName);
                    }
                    manifest.Add(new ManifestEntry {
                        FileName = fileName, Digest = digest, Group = row[2].Trim(),
                        WasNew = row.Count > 3 && row[3].Trim().Equals("1", StringComparison.Ordinal)
                    });
                }
            }
            return manifest;
        }

        private static IEnumerable<List<string>> ReadCsv(TextReader input)
        {
            var row = new List<string>();
            var field = new StringBuilder();
            bool quoted = false;
            while (true)
            {
                int next = input.Read();
                if (next == -1) break;
                char c = (char)next;
                if (c == '"')
                {
                    if (quoted && input.Peek() == '"')
                    {
                        input.Read();
                        field.Append('"');
                    }
                    else if (quoted || field.Length == 0) quoted = !quoted;
                    else throw new InvalidDataException("Unexpected quote in AddedTray.csv.");
                }
                else if (!quoted && (c == ',' || c == '\r' || c == '\n'))
                {
                    row.Add(field.ToString());
                    field.Clear();
                    if (c == ',') continue;
                    if (c == '\r' && input.Peek() == '\n') input.Read();
                    yield return row;
                    row = new List<string>();
                }
                else field.Append(c);
            }
            if (quoted) throw new InvalidDataException("Unterminated quote in AddedTray.csv.");
            if (row.Count > 0 || field.Length > 0)
            {
                row.Add(field.ToString());
                yield return row;
            }
        }

        private static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        private static string PayloadHash(byte[] bytes, WireField field)
        {
            if (field.Length == 0) return null;
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes, field.Start, field.Length)).Replace("-", "");
        }

        private static string AppearanceKey(ulong skinTone, string face, string genetics, string outfits)
        {
            if (face == null || genetics == null || outfits == null) return null;
            return face.ToLowerInvariant() + genetics.ToLowerInvariant() + outfits.ToLowerInvariant()
                + skinTone.ToString("X16", CultureInfo.InvariantCulture);
        }

        private static string[] ResidentKeys(ExistingFamily family)
        {
            if (family == null || !family.RosterVerified || family.Roster.Count == 0) return null;
            var keys = family.Roster.Select(ResidentAppearance)
                .OrderBy(key => key, StringComparer.Ordinal).ToArray();
            return keys.Any(key => key == null) ? null : keys;
        }

        internal static bool SameAppearance(ExistingFamily resident, TrayFamily tray)
        {
            return MatchesAppearanceKeys(ResidentKeys(resident), tray);
        }

        private static bool MatchesAppearanceKeys(string[] keys, TrayFamily tray)
        {
            if (tray == null || tray.Status == "Invalid" || tray.Status == "Missing" || tray.AppearanceKeys.Count != tray.Members.Count ||
                tray.AppearanceKeys.Count == 0 || tray.AppearanceKeys.Any(key => key == null)) return false;
            return keys != null && keys.Length == tray.AppearanceKeys.Count && keys.SequenceEqual(
                tray.AppearanceKeys.OrderBy(key => key, StringComparer.Ordinal), StringComparer.Ordinal);
        }

        internal static string FindResidentThumbnail(ExistingFamily resident, IEnumerable<TrayFamily> trays)
        {
            var keys = ResidentKeys(resident);
            if (keys == null) return null;
            var matches = trays.Where(tray => MatchesAppearanceKeys(keys, tray) && File.Exists(tray.ThumbnailPath)).ToArray();
            if (matches.Length <= 1) return VerifiedThumbnail(matches.Select(tray => tray.ThumbnailPath));
            var residentAppearance = resident.Roster.ToDictionary(sim => sim.Id, ResidentAppearance);
            var byIdentity = matches.Where(tray => tray.Sims.Count == tray.AppearanceKeys.Count && resident.Roster.All(sim =>
                tray.Sims.Where((member, index) => member.Id == sim.Id && tray.AppearanceKeys[index] == residentAppearance[sim.Id]).Count() == 1)).ToArray();
            return VerifiedThumbnail((byIdentity.Length == 0 ? matches : byIdentity).Select(tray => tray.ThumbnailPath));
        }

        internal static Dictionary<ulong, string> FindResidentSimThumbnails(ExistingFamily resident, IEnumerable<TrayFamily> trays,
            bool matchIndividual = true)
        {
            var result = new Dictionary<ulong, string>();
            if (resident == null || !resident.RosterVerified) return result;
            var keys = ResidentKeys(resident);
            var households = trays.Where(tray => tray.Status != "Invalid" && tray.Status != "Missing" &&
                tray.Sims.Count == tray.AppearanceKeys.Count).Select(tray => new { Tray = tray, Match = MatchesAppearanceKeys(keys, tray) })
                .Where(household => matchIndividual || household.Match).ToArray();
            foreach (var sim in resident.Roster)
            {
                string appearance = ResidentAppearance(sim);
                if (appearance == null) continue;
                var photos = new List<string>();
                int best = -1;
                foreach (var household in households) {
                    var tray = household.Tray;
                    for (int index = 0; index < tray.Sims.Count; index++)
                    {
                        if (tray.AppearanceKeys[index] != appearance) continue;
                        ulong sourceId = tray.Sims[index].Id;
                        string path;
                        bool individual = tray.SimThumbnailPaths.TryGetValue(sourceId, out path) && File.Exists(path);
                        if (!individual && tray.Sims.Count == 1) path = tray.ThumbnailPath;
                        if (!File.Exists(path)) continue;
                        // An unchanged Sim ID is strongest, followed by a matched roster and an individual image.
                        int score = (sourceId != 0 && sourceId == sim.Id ? 4 : 0) + (household.Match ? 2 : 0) + (individual ? 1 : 0);
                        if (score < best) continue;
                        if (score > best) { best = score; photos.Clear(); }
                        photos.Add(path);
                    }
                }
                string thumbnail = VerifiedThumbnail(photos);
                if (thumbnail != null) result[sim.Id] = thumbnail;
            }
            return result;
        }

        private static string ResidentAppearance(SavedSim sim)
        {
            return AppearanceKey(sim.SkinToneId, sim.FaceHash, sim.GeneticsHash, sim.OutfitHash);
        }

        private static string VerifiedThumbnail(IEnumerable<string> paths)
        {
            var matches = paths.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
            if (matches.Length <= 1) return matches.FirstOrDefault();
            try
            {
                string first = Hash(ReadFile(matches[0], MaxThumbnailSize));
                return matches.Skip(1).All(path => String.Equals(first, Hash(ReadFile(path, MaxThumbnailSize)),
                    StringComparison.Ordinal)) ? matches[0] : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        private static byte[] ReadFile(string file, int maximum)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream))
            {
                long length = stream.Length;
                if (length > maximum) throw new InvalidDataException("Tray file is larger than the inspection limit.");
                byte[] bytes = reader.ReadBytes((int)length);
                if (bytes.Length != length) throw new InvalidDataException("Incomplete Tray file read.");
                return bytes;
            }
        }

        private static bool IsHex(string value, int length)
        {
            if (value.Length != length) return false;
            foreach (char c in value)
            {
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f') && !(c >= 'A' && c <= 'F')) return false;
            }
            return true;
        }

        private static string ItemInstance(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            int separator = name.LastIndexOf('!');
            if (separator < 0) return null;
            string suffix = name.Substring(separator + 1);
            if (!suffix.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return null;
            suffix = suffix.Substring(2);
            return IsHex(suffix, 16) ? suffix : null;
        }

        private static bool IsLargeThumbnail(string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            int separator = name.IndexOf('!');
            if (separator < 3 || !name.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return false;
            uint type;
            return UInt32.TryParse(name.Substring(2, separator - 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out type) && (type & 255) == 3;
        }

        public static Image ReadThumbnail(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            try
            {
                byte[] bytes = ReadFile(path, MaxThumbnailSize);
                int start = ImageOffset(bytes);
                int length = start < 0 ? 0 : bytes.Length - start;
                if (start < 0 && !DecodeTrayPicture(bytes, out start, out length)) return null;
                using (var stream = new MemoryStream(bytes, start, length, false))
                using (Image source = Image.FromStream(stream, false, true))
                {
                    if (source.Width > 2048 || source.Height > 2048) return null;
                    return new Bitmap(source);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (ArgumentException) { return null; }
            catch (ExternalException) { return null; }
            catch (OutOfMemoryException) { return null; }
        }

        private static int ImageOffset(byte[] bytes)
        {
            for (int i = 0; i <= 8 && i + 8 <= bytes.Length; i++)
            {
                if ((bytes[i] == 255 && bytes[i + 1] == 216 && bytes[i + 2] == 255) ||
                    (bytes[i] == 137 && bytes[i + 1] == 80 && bytes[i + 2] == 78 && bytes[i + 3] == 71 &&
                     bytes[i + 4] == 13 && bytes[i + 5] == 10 && bytes[i + 6] == 26 && bytes[i + 7] == 10)) return i;
            }
            return -1;
        }

        private static bool DecodeTrayPicture(byte[] bytes, out int start, out int length)
        {
            const int header = 24;
            start = header;
            length = 0;
            if (bytes.Length < header + 8 || UInt64At(bytes, 8) != 0x3c0e789b4824fc8eUL) return false;
            uint size = UInt32At(bytes, 0);
            if (size < 8 || size > bytes.Length - header) return false;
            length = (int)size;
            if (bytes[start] == 255 && bytes[start + 1] == 216 && bytes[start + 2] == 255) return true;

            // Derive the repeating key from the fixed JFIF start. See TrayTrim tray.py, read_tray_picture.
            var jfif = new byte[] { 255, 216, 255, 224, 0, 16, 74, 70 };
            var key = new byte[jfif.Length];
            for (int i = 0; i < key.Length; i++) key[i] = (byte)(bytes[start + i] ^ jfif[i]);

            int encryptedLength = length;
            if (length % key.Length >= 2 && bytes[start + length - 2] == 255 && bytes[start + length - 1] == 217)
            {
                // Some local files retain a raw JPEG end marker in the final partial block.
                encryptedLength -= length % key.Length;
            }
            for (int i = 0; i < encryptedLength; i++) bytes[start + i] ^= key[i % key.Length];
            return true;
        }
    }
}
