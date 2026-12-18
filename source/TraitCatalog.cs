using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace SimsTrayPlanner
{
    internal static class TraitCatalog
    {
        private const uint SimDataType = 0x545ac67a;
        private const uint TraitGroup = 0x005fdd0c;
        private const uint TraitTuningType = 0xcb5fddc7;
        private const uint CareerTuningType = 0x73996beb, CareerTrackTuningType = 0x48c75ce3, CareerLevelTuningType = 0x2c70adf8;
        private const uint CareerGroup = 0x00996b98, CareerTrackGroup = 0x00c75cab, CareerLevelGroup = 0x0070add4;
        private const uint StringTableType = 0x220557da;
        private const int KoreanLocale = 0x0d;
        private const int EnglishLocale = 0;
        private static readonly Regex Pack = new Regex(@"^(EP|GP|SP|FP)\d{2,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Lazy<Task<Catalog>> Installed = new Lazy<Task<Catalog>>(
            () => Task.Run((Func<Catalog>)LoadInstalled));
        private static readonly object Gate = new object();
        private static string currentProfile;
        private static Task<Catalog> modCatalog;
        private static CancellationTokenSource modCancellation;

        private sealed class Trait
        {
            public string Name;
            public uint DisplayKey, NeutralKey;
            public Trait(string name, uint displayKey, uint neutralKey)
            {
                Name = name;
                DisplayKey = displayKey;
                NeutralKey = neutralKey;
            }
        }

        private sealed class Catalog
        {
            public readonly Dictionary<ulong, Trait> Traits = new Dictionary<ulong, Trait>();
            public readonly Dictionary<uint, string> Korean = new Dictionary<uint, string>();
            public readonly Dictionary<uint, string> English = new Dictionary<uint, string>();
            public readonly HashSet<ulong> Conflicts = new HashSet<ulong>();
            public readonly HashSet<ulong> ModTraitResources = new HashSet<ulong>();
            public readonly HashSet<ulong> ModCareerResources = new HashSet<ulong>();
            public readonly HashSet<ulong> ModCareerTrackResources = new HashSet<ulong>();
            public readonly HashSet<ulong> ModCareerLevelResources = new HashSet<ulong>();
        }

        private sealed class StringResource
        {
            public FileInfo File;
            public FamilyPackageEntry Entry;
        }

        internal static Task PrepareInstalled() { return Installed.Value; }

        internal static Task Prepare(string profile)
        {
            Task<Catalog> mods;
            lock (Gate)
            {
                if (!String.Equals(profile, currentProfile, StringComparison.OrdinalIgnoreCase))
                {
                    currentProfile = profile;
                    if (modCancellation != null)
                    {
                        var previous = modCancellation;
                        previous.Cancel();
                        modCatalog.ContinueWith(task => previous.Dispose(), TaskScheduler.Default);
                    }
                    modCancellation = new CancellationTokenSource();
                    var token = modCancellation.Token;
                    modCatalog = Task.Run(() => LoadMods(profile, token));
                }
                mods = modCatalog;
            }
            return mods == null ? (Task)Installed.Value : Task.WhenAll(Installed.Value, mods);
        }

        internal static bool TryGetName(ulong id, bool english, out string name)
        {
            Task<Catalog> pendingMods;
            lock (Gate) pendingMods = modCatalog;
            Catalog mods = Ready(pendingMods), stock = Ready(Installed.Value);
            Trait trait = null;
            if (mods != null && !mods.Conflicts.Contains(id)) mods.Traits.TryGetValue(id, out trait);
            if (trait == null && stock != null) stock.Traits.TryGetValue(id, out trait);
            name = null;
            if (trait == null) return false;
            name = Localize(trait, mods, english) ?? Localize(trait, stock, english) ??
                InternalLabel(trait.Name, english) ?? Localize(trait, mods, !english) ?? Localize(trait, stock, !english);
            return !String.IsNullOrWhiteSpace(name);
        }

        internal static bool TryGetLocalizedName(ulong id, bool english, out string name)
        {
            Task<Catalog> pendingMods;
            lock (Gate) pendingMods = modCatalog;
            Catalog mods = Ready(pendingMods), stock = Ready(Installed.Value);
            Trait trait = null;
            if (mods != null && !mods.Conflicts.Contains(id)) mods.Traits.TryGetValue(id, out trait);
            if (trait == null && stock != null) stock.Traits.TryGetValue(id, out trait);
            name = trait == null ? null : Localize(trait, mods, english) ?? Localize(trait, stock, english);
            return !String.IsNullOrWhiteSpace(name);
        }

        internal static bool HasOverride(ulong id)
        {
            Task<Catalog> pending;
            lock (Gate) pending = modCatalog;
            var mods = Ready(pending);
            return mods != null && mods.ModTraitResources.Contains(id);
        }

        internal static bool HasCareerOverride(ulong career, ulong track, ulong level = 0)
        {
            Task<Catalog> pending;
            lock (Gate) pending = modCatalog;
            var mods = Ready(pending);
            return mods != null && (mods.ModCareerResources.Contains(career) || mods.ModCareerTrackResources.Contains(track) ||
                (level != 0 && mods.ModCareerLevelResources.Contains(level)));
        }

        private static Catalog Ready(Task<Catalog> task)
        {
            return task != null && task.Status == TaskStatus.RanToCompletion ? task.Result : null;
        }

        private static string Localize(Trait trait, Catalog catalog, bool english)
        {
            if (catalog == null) return null;
            var strings = english ? catalog.English : catalog.Korean;
            string text;
            if (strings.TryGetValue(trait.NeutralKey, out text) && IsLabel(text)) return text;
            return strings.TryGetValue(trait.DisplayKey, out text) && IsLabel(text) ? text : null;
        }

        private static bool IsLabel(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value.Length <= 256 && value.IndexOf('{') < 0 &&
                value.IndexOf('\r') < 0 && value.IndexOf('\n') < 0;
        }

        private static string InternalLabel(string name, bool english)
        {
            switch (name)
            {
                case "trait_Reputation_HasBeen_Rank_2_ReallyBad":
                    return english ? "Past reputation: Very bad" : "과거 평판 · 매우 나쁨";
                case "trait_Species_Human": return english ? "Human" : "사람";
                case "trait_Handedness_Right": return english ? "Right-handed" : "오른손잡이";
                case "trait_Handedness_Left": return english ? "Left-handed" : "왼손잡이";
                case "trait_WalkStyleDefault": return english ? "Default walk style" : "기본 걸음걸이";
                case "trait_GenderOptions_AttractedTo_Female": return english ? "Attracted to women" : "여성에게 매력을 느낌";
                case "trait_GenderOptions_AttractedTo_Male": return english ? "Attracted to men" : "남성에게 매력을 느낌";
                case "trait_GenderOptions_Toilet_Standing": return english ? "Uses the toilet standing" : "서서 용변 보기";
                case "trait_GenderOptions_Toilet_Sitting": return english ? "Uses the toilet sitting" : "앉아서 용변 보기";
            }
            if (!IsLabel(name)) return null;
            string label = Regex.Replace(name, @"^trait[ _]*", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            label = Regex.Replace(label.Replace('_', ' '), @"(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
            return IsLabel(label) ? label : null;
        }

        private static Catalog LoadInstalled()
        {
            var result = new Catalog();
            try
            {
                string root = WorldMapData.FindInstallation();
                if (String.IsNullOrEmpty(root)) return result;
                string[] packs = Directory.GetDirectories(root).Select(Path.GetFileName)
                    .Where(name => Pack.IsMatch(name)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
                var patchPacks = packs.Select(code => Path.Combine(root, "Delta", code));
                var originalPacks = packs.Select(code => Path.Combine(root, code));
                string sim = Path.Combine(root, "Data", "Simulation");
                string client = Path.Combine(root, "Data", "Client");
                var sources = PackageFiles(new[] { sim }.Concat(patchPacks), "SimulationDeltaBuild*.package")
                    .Concat(PackageFiles(new[] { sim }.Concat(originalPacks), "SimulationFullBuild*.package"));
                var strings = new List<StringResource>();
                foreach (string file in sources)
                    ReadPackage(new FileInfo(file), result, strings, false, false, CancellationToken.None);
                foreach (string file in PackageFiles(new[] { client }.Concat(patchPacks).Concat(originalPacks), "Strings_*.package"))
                    ReadPackage(new FileInfo(file), result, strings, false, true, CancellationToken.None);
                ReadNames(result, strings, CancellationToken.None);
            }
            catch (Exception error) { if (!IsFileError(error)) throw; }
            return result;
        }

        private static IEnumerable<string> PackageFiles(IEnumerable<string> directories, string pattern)
        {
            foreach (string dir in directories)
                if (Directory.Exists(dir))
                    foreach (string file in Directory.GetFiles(dir, pattern).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                        yield return file;
        }

        private static Catalog LoadMods(string profile, CancellationToken token)
        {
            var result = new Catalog();
            if (String.IsNullOrWhiteSpace(profile)) return result;
            try
            {
                var strings = new List<StringResource>();
                FamilyDependencyAudit.VisitModPackages(profile, file => ReadPackage(file, result, strings, true, false, token), token);
                ReadNames(result, strings, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { if (!IsFileError(error)) throw; }
            return result;
        }

        private static void ReadPackage(FileInfo file, Catalog catalog, List<StringResource> strings,
            bool mod, bool stringPackage, CancellationToken token)
        {
            try
            {
                var entries = FamilyDependencyIndex.ReadSelected(file, (type, group) =>
                    (type == StringTableType && (mod || stringPackage)) || (!stringPackage &&
                    ((type == SimDataType && group == TraitGroup) || (mod &&
                        (type == TraitTuningType || type == CareerTuningType || type == CareerTrackTuningType ||
                        type == CareerLevelTuningType ||
                        (type == SimDataType && (group == CareerGroup || group == CareerTrackGroup || group == CareerLevelGroup)))))), token);
                var fromPackage = new Dictionary<ulong, Trait>();
                foreach (FamilyPackageEntry entry in entries.OrderBy(item => item.Type == SimDataType ? 0 : 1))
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.Type == StringTableType)
                    {
                        int language = (int)(entry.Instance >> 56);
                        if (language == KoreanLocale || language == EnglishLocale)
                            strings.Add(new StringResource { File = file, Entry = entry });
                        continue;
                    }
                    if (mod && (entry.Type == CareerTuningType || (entry.Type == SimDataType && entry.Group == CareerGroup)))
                    {
                        catalog.ModCareerResources.Add(entry.Instance);
                        continue;
                    }
                    if (mod && (entry.Type == CareerTrackTuningType || (entry.Type == SimDataType && entry.Group == CareerTrackGroup)))
                    {
                        catalog.ModCareerTrackResources.Add(entry.Instance);
                        continue;
                    }
                    if (mod && (entry.Type == CareerLevelTuningType || (entry.Type == SimDataType && entry.Group == CareerLevelGroup)))
                    {
                        catalog.ModCareerLevelResources.Add(entry.Instance);
                        continue;
                    }
                    if (!mod && catalog.Traits.ContainsKey(entry.Instance)) continue;
                    if (mod) catalog.ModTraitResources.Add(entry.Instance);
                    try
                    {
                        byte[] raw = FamilyDependencyIndex.ReadResource(file, entry, 2 * 1024 * 1024);
                        Trait trait = entry.Type == SimDataType ? ReadSimData(raw) : ReadTraitTuning(raw, entry.Instance);
                        if (trait == null) continue;
                        Trait existing;
                        if (!fromPackage.TryGetValue(entry.Instance, out existing)) fromPackage.Add(entry.Instance, trait);
                        else if (existing.DisplayKey == 0 && existing.NeutralKey == 0 && (trait.DisplayKey != 0 || trait.NeutralKey != 0))
                            fromPackage[entry.Instance] = trait;
                    }
                    catch (Exception error) { if (!IsFileError(error) && !(error is XmlException)) throw; }
                }
                foreach (var pair in fromPackage)
                {
                    Trait prior;
                    if (!catalog.Traits.TryGetValue(pair.Key, out prior)) catalog.Traits.Add(pair.Key, pair.Value);
                    else if (mod && (prior.Name != pair.Value.Name || prior.DisplayKey != pair.Value.DisplayKey ||
                        prior.NeutralKey != pair.Value.NeutralKey)) catalog.Conflicts.Add(pair.Key);
                }
            }
            catch (Exception error) { if (!IsFileError(error)) throw; }
        }

        private static void ReadNames(Catalog catalog, List<StringResource> strings, CancellationToken token)
        {
            var lookups = new HashSet<uint>(catalog.Traits.Values.SelectMany(trait => new[] { trait.NeutralKey, trait.DisplayKey }));
            lookups.Remove(0);
            if (lookups.Count == 0) return;
            foreach (StringResource resource in strings)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    byte[] raw = FamilyDependencyIndex.ReadResource(resource.File, resource.Entry, 32 * 1024 * 1024);
                    var destination = resource.Entry.Instance >> 56 == KoreanLocale ? catalog.Korean : catalog.English;
                    ReadStringTable(raw, lookups, destination);
                }
                catch (Exception error) { if (!IsFileError(error)) throw; }
            }
        }

        private static void ReadStringTable(byte[] raw, HashSet<uint> wanted, Dictionary<uint, string> destination)
        {
            if (raw.Length < 21 || BitConverter.ToUInt32(raw, 0) != 0x4c425453 || BitConverter.ToUInt16(raw, 4) != 5) return;
            ulong entries = BitConverter.ToUInt64(raw, 7);
            if (entries > (ulong)(raw.Length - 21) / 7) return;
            var observed = new Dictionary<uint, string>();
            int at = 21;
            ulong declaredBytes = BitConverter.ToUInt32(raw, 17), actualBytes = 0;
            for (ulong n = 0; n < entries; n++)
            {
                if (at > raw.Length - 7) return;
                uint id = BitConverter.ToUInt32(raw, at);
                int size = BitConverter.ToUInt16(raw, at + 5);
                at += 7;
                if (size > raw.Length - at) return;
                if (wanted.Contains(id) && !destination.ContainsKey(id) && !observed.ContainsKey(id))
                {
                    string label = Utf8.GetString(raw, at, size);
                    if (IsLabel(label)) observed.Add(id, label);
                }
                at += size;
                actualBytes += (uint)size + 1u;
            }
            if (at != raw.Length || actualBytes != declaredBytes) return;
            foreach (var pair in observed) destination.Add(pair.Key, pair.Value);
        }

        private static Trait ReadTraitTuning(byte[] raw, ulong id)
        {
            using (var stream = new MemoryStream(raw, false))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 }))
            {
                var xml = new XmlDocument { XmlResolver = null };
                xml.Load(reader);
                XmlElement root = xml.DocumentElement;
                if (root == null || root.Name != "I" || root.GetAttribute("i") != "trait") return null;
                ulong namedId;
                if (!UInt64.TryParse(root.GetAttribute("s"), NumberStyles.None, CultureInfo.InvariantCulture, out namedId) || namedId != id)
                    return null;
                var trait = new Trait(root.GetAttribute("n"), 0, 0);
                foreach (XmlElement item in root.ChildNodes.OfType<XmlElement>().Where(node => node.Name == "T"))
                {
                    string field = item.GetAttribute("n"), value = item.InnerText.Trim();
                    uint key;
                    bool hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                    if (!UInt32.TryParse(hex ? value.Substring(2) : value, hex ? NumberStyles.HexNumber : NumberStyles.None,
                        CultureInfo.InvariantCulture, out key)) continue;
                    if (field == "display_name") trait.DisplayKey = key;
                    if (field == "display_name_gender_neutral") trait.NeutralKey = key;
                }
                return trait;
            }
        }

        private static Trait ReadSimData(byte[] raw)
        {
            if (raw.Length < 24 || BitConverter.ToUInt32(raw, 0) != 0x41544144) return null;
            uint version = BitConverter.ToUInt32(raw, 4);
            if (version != 0x100 && version != 0x101) return null;
            int tables = Relative(raw, 8), tableCount = BitConverter.ToInt32(raw, 12);
            if (tableCount < 1 || tableCount > 1024 || tables < 0 || tableCount > (raw.Length - tables) / 28) return null;
            for (int n = 0; n < tableCount; n++)
            {
                int table = tables + n * 28, schema = Relative(raw, table + 8);
                if (schema < 0 || schema > raw.Length - 24 || ReadString(raw, schema) != "Trait") continue;
                int row = Relative(raw, table + 20), rowSize = BitConverter.ToInt32(raw, table + 16);
                if (row < 0 || rowSize < 4 || rowSize > raw.Length - row || BitConverter.ToUInt32(raw, table + 24) != 1) continue;
                int columns = Relative(raw, schema + 16), count = BitConverter.ToInt32(raw, schema + 20);
                if (count < 0 || count > 1024 || columns < 0 || count > (raw.Length - columns) / 20) continue;
                var trait = new Trait(ReadString(raw, table), 0, 0);
                for (int index = 0; index < count; index++)
                {
                    int column = columns + index * 20;
                    if (BitConverter.ToUInt16(raw, column + 8) != 20) continue;
                    int offset = BitConverter.ToInt32(raw, column + 12);
                    if (offset < 0 || offset > rowSize - 4) continue;
                    string columnName = ReadString(raw, column);
                    if (columnName == "display_name") trait.DisplayKey = BitConverter.ToUInt32(raw, row + offset);
                    if (columnName == "display_name_gender_neutral") trait.NeutralKey = BitConverter.ToUInt32(raw, row + offset);
                }
                return trait;
            }
            return null;
        }

        private static string ReadString(byte[] raw, int at)
        {
            int start = Relative(raw, at);
            if (start < 0) return null;
            int end = Array.IndexOf<byte>(raw, 0, start, Math.Min(512, raw.Length - start));
            return end < 0 ? null : Utf8.GetString(raw, start, end - start);
        }

        private static int Relative(byte[] raw, int at)
        {
            if (at < 0 || at > raw.Length - 4) return -1;
            long target = (long)at + BitConverter.ToInt32(raw, at);
            return target < 0 || target >= raw.Length ? -1 : (int)target;
        }

        private static bool IsFileError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException ||
                error is InvalidDataException || error is ArgumentException || error is NotSupportedException;
        }
    }
}
