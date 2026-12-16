using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SimsTrayPlanner
{
    internal static class WorldMapData
    {
        private const uint WorldMapType = 0x1cc04273;
        private const int MaximumIndex = 32 * 1024 * 1024;
        private const int MaximumMap = 512 * 1024;

        private struct Vector
        {
            public double X, Y, Z;
            public Vector(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static Vector operator -(Vector a, Vector b) { return new Vector(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }

            public double Dot(Vector v) { return X * v.X + Y * v.Y + Z * v.Z; }

            public Vector Cross(Vector v)
            {
                return new Vector(Y * v.Z - Z * v.Y, Z * v.X - X * v.Z, X * v.Y - Y * v.X);
            }

            public Vector Unit()
            {
                double magnitude = Math.Sqrt(Dot(this));
                if (!(magnitude > 0.00001)) throw new InvalidDataException("월드 지도 카메라 방향이 올바르지 않습니다.");
                return new Vector(X / magnitude, Y / magnitude, Z / magnitude);
            }
        }

        private sealed class Map
        {
            public readonly Dictionary<ulong, PointF> Points = new Dictionary<ulong, PointF>();
        }

        public static string FindInstallation()
        {
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 }) {
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (RegistryKey sims = root.OpenSubKey(@"SOFTWARE\Maxis\The Sims 4")) {
                    string folder = sims == null ? null : sims.GetValue("Install Dir") as string;
                    if (!String.IsNullOrWhiteSpace(folder) && Directory.Exists(Path.Combine(folder, "Data", "Client")))
                        return folder;
                }
            }
            return null;
        }

        public static Dictionary<ulong, PointF> Load(string installationPath, IEnumerable<LotEntry> lots)
        {
            var result = new Dictionary<ulong, PointF>();
            if (String.IsNullOrWhiteSpace(installationPath) || !Directory.Exists(installationPath)) return result;
            if (lots == null) throw new ArgumentNullException("lots");

            var maps = new Dictionary<Tuple<uint, ulong>, Map>();
            foreach (string package in EnumeratePackages(installationPath)) {
                try { ReadMaps(package, maps); }
                catch (InvalidDataException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            // Multiple physical world IDs can belong to one region. Choose its map by exact matches.
            foreach (var group in lots.Where(lot => lot.WorldId != 0 && lot.LotId != 0).GroupBy(lot => lot.WorldName)) {
                LotEntry[] entries = group.ToArray();
                ulong[] identities = entries.Select(lot => Identity(lot.WorldId, lot.LotId)).Distinct().ToArray();
                Map matched = null;
                int matches = 0;
                bool ambiguous = false;
                foreach (Map map in maps.Values) {
                    int found = identities.Count(map.Points.ContainsKey);
                    if (found != 0 && found == matches) ambiguous = true;
                    if (found <= matches) continue;
                    matches = found;
                    matched = map;
                    ambiguous = false;
                }
                if (matched == null || ambiguous) continue;
                foreach (LotEntry lot in entries) {
                    PointF point;
                    if (matched.Points.TryGetValue(Identity(lot.WorldId, lot.LotId), out point)) result[lot.ZoneId] = point;
                }
            }
            return result;
        }

        private static IEnumerable<string> EnumeratePackages(string root)
        {
            string[] packs = Directory.GetDirectories(root).Select(Path.GetFileName)
                .Where(name => Regex.IsMatch(name, "^(EP|GP|FP|SP)[0-9]{2,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            string baseClient = Path.Combine(root, "Data", "Client");
            var patches = new[] { baseClient }.Concat(packs.Select(pack => Path.Combine(root, "Delta", pack)));
            var full = new[] { baseClient }.Concat(packs.Select(pack => Path.Combine(root, pack)));
            // A patch resource replaces its full-build resource as a whole.
            foreach (string package in BuildPackages(patches, "ClientDeltaBuild*.package")) yield return package;
            foreach (string package in BuildPackages(full, "ClientFullBuild*.package")) yield return package;
        }

        private static IEnumerable<string> BuildPackages(IEnumerable<string> directories, string pattern)
        {
            foreach (string directory in directories) {
                if (!Directory.Exists(directory)) continue;
                foreach (string package in Directory.GetFiles(directory, pattern).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                    yield return package;
            }
        }

        private static void ReadMaps(string file, Dictionary<Tuple<uint, ulong>, Map> maps)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var header = new BinaryReader(stream)) {
                if (stream.Length < 96 || header.ReadUInt32() != 0x46504244) return; // DBPF
                stream.Position = 36;
                uint count = header.ReadUInt32();
                ulong indexOffset = header.ReadUInt32();
                int indexSize = header.ReadInt32();
                if (count == 0) return;
                if (indexOffset == 0) {
                    stream.Position = 64;
                    indexOffset = header.ReadUInt64();
                }
                if (indexSize < 4 || indexSize > MaximumIndex || indexOffset < 96 ||
                    indexOffset > (ulong)stream.Length || (ulong)indexSize > (ulong)stream.Length - indexOffset) return;
                stream.Position = (long)indexOffset;
                using (var index = new BinaryReader(new MemoryStream(header.ReadBytes(indexSize), false))) {
                    uint flags = index.ReadUInt32();
                    if (flags > 7 || count > indexSize / 16) return;
                    uint fixedType = (flags & 1) != 0 ? index.ReadUInt32() : 0;
                    uint fixedGroup = (flags & 2) != 0 ? index.ReadUInt32() : 0;
                    uint fixedInstanceHigh = (flags & 4) != 0 ? index.ReadUInt32() : 0;
                    for (uint i = 0; i < count; i++) {
                        uint type = (flags & 1) != 0 ? fixedType : index.ReadUInt32();
                        uint group = (flags & 2) != 0 ? fixedGroup : index.ReadUInt32();
                        uint high = (flags & 4) != 0 ? fixedInstanceHigh : index.ReadUInt32();
                        ulong instance = Identity(high, index.ReadUInt32());
                        uint offset = index.ReadUInt32();
                        uint sizeWord = index.ReadUInt32();
                        uint rawSize = index.ReadUInt32();
                        uint compression = (sizeWord & 0x80000000) != 0 ? index.ReadUInt32() & 0xffff : 0;
                        uint size = sizeWord & 0x7fffffff;
                        if (type != WorldMapType || offset < 96 || size == 0 || size > MaximumMap ||
                            rawSize == 0 || rawSize > MaximumMap || (ulong)offset + size > (ulong)stream.Length) continue;
                        var key = Tuple.Create(group, instance);
                        if (maps.ContainsKey(key)) continue;
                        stream.Position = offset;
                        byte[] stored = header.ReadBytes((int)size);
                        if (stored.Length != size) continue;
                        try {
                            Map map = Parse(SaveCatalog.DecodeDbpfResource(stored, 0, stored.Length, compression, (int)rawSize));
                            if (map.Points.Count != 0) maps.Add(key, map);
                        } catch (InvalidDataException) { }
                          catch (EndOfStreamException) { }
                    }
                }
            }
        }

        private static Map Parse(byte[] raw)
        {
            using (var bytes = new MemoryStream(raw, false))
            using (var reader = new BinaryReader(bytes)) {
                if (reader.ReadUInt32() != 3) throw new InvalidDataException("지원하지 않는 월드 지도 컨텍스트입니다.");
                uint publicKeys = reader.ReadUInt32();
                uint externalKeys = reader.ReadUInt32();
                uint delayKeys = reader.ReadUInt32();
                uint objects = reader.ReadUInt32();
                ulong keys = (ulong)objects + externalKeys + delayKeys;
                ulong dataStart = 20 + keys * 16 + (ulong)objects * 8;
                if (objects < publicKeys || objects == 0 || dataStart + 44 > (ulong)raw.Length)
                    throw new InvalidDataException("월드 지도 컨텍스트가 잘렸습니다.");
                bytes.Position = (long)dataStart;
                if (reader.ReadUInt32() != 0x50414d57 || reader.ReadUInt32() != 2) // WMAP
                    throw new InvalidDataException("지원하지 않는 월드 지도 버전입니다.");

                double fieldOfView = reader.ReadSingle();
                double aspect = reader.ReadSingle();
                if (!(fieldOfView > 0 && fieldOfView < 179 && aspect > 0 && aspect < 10))
                    throw new InvalidDataException("월드 지도 카메라 범위가 올바르지 않습니다.");
                Vector eye = ReadVector(reader);
                Vector forward = ReadVector(reader).Unit();
                Vector right = forward.Cross(new Vector(0, 1, 0)).Unit();
                Vector up = right.Cross(forward).Unit();
                double angle = Math.Tan(fieldOfView * Math.PI / 360);
                uint count = reader.ReadUInt32();
                if ((ulong)count * 32 > (ulong)(bytes.Length - bytes.Position))
                    throw new InvalidDataException("월드 지도 부지 데이터가 잘렸습니다.");

                var map = new Map();
                for (uint i = 0; i < count; i++) {
                    Vector offset = ReadVector(reader) - eye;
                    bytes.Position += 12; // Lot rectangle rotation and extent.
                    uint worldId = reader.ReadUInt32();
                    uint lotId = reader.ReadUInt32();
                    double depth = offset.Dot(forward);
                    if (worldId == 0 || lotId == 0 || !(depth > 0)) continue;
                    double x = offset.Dot(right) / (depth * angle * aspect);
                    double y = -offset.Dot(up) / (depth * angle);
                    if (Double.IsNaN(x) || Double.IsInfinity(x) || Double.IsNaN(y) || Double.IsInfinity(y) ||
                        Math.Abs(x) > 100 || Math.Abs(y) > 100) continue;
                    ulong key = Identity(worldId, lotId);
                    if (map.Points.ContainsKey(key)) throw new InvalidDataException("월드 지도에 중복된 부지 ID가 있습니다.");
                    map.Points.Add(key, new PointF((float)x, (float)y));
                }

                // Keep the camera orientation and scale all points together if any exceed its bounds.
                float radius = Math.Max(1, map.Points.Values.Select(p => Math.Max(Math.Abs(p.X), Math.Abs(p.Y))).DefaultIfEmpty(1).Max());
                foreach (ulong key in map.Points.Keys.ToArray()) {
                    PointF p = map.Points[key];
                    map.Points[key] = new PointF(0.5F + 0.5F * p.X / radius, 0.5F + 0.5F * p.Y / radius);
                }
                return map;
            }
        }

        private static Vector ReadVector(BinaryReader reader)
        {
            return new Vector(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static ulong Identity(uint high, uint low) { return ((ulong)high << 32) | low; }
    }
}
