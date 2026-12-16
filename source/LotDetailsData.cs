using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimsTrayPlanner
{
    internal sealed class LotDetails
    {
        public readonly int Width, Depth;
        public readonly uint LotId, BasePrice;
        public readonly ulong WorldDescriptionId;

        internal LotDetails(int width, int depth, uint lotId, uint basePrice, ulong worldDescriptionId)
        {
            Width = width;
            Depth = depth;
            LotId = lotId;
            BasePrice = basePrice;
            WorldDescriptionId = worldDescriptionId;
        }
    }

    internal static class LotDetailsData
    {
        private const uint DescriptionType = 0x01942e2c;
        private const uint RemovedCompression = 0xffe0;
        private const int MaxIndexSize = 32 * 1024 * 1024;
        private const int MaxDetailsLength = 64 * 1024;
        private static readonly object CacheLock = new object();
        private static string cacheStamp;
        private static Dictionary<ulong, LotDetails> cache;

        public static string VenueLabel(ulong venueId)
        {
            switch (venueId) {
                case 0: return "용도 확인 필요";
                case 28614: return "주거";
                case 16869: return "바";
                case 16870: return "나이트클럽";
                case 16873: return "헬스장";
                case 16874: return "도서관";
                case 16875: return "라운지";
                case 16876: return "박물관";
                case 25847: return "공원";
                case 105157: return "소매점";
                case 137844: return "노래방";
                case 239458: return "휴가용 임대";
                case 278305: return "고등학교";
                case 278997: return "중고 의류·버블티점";
                case 281069: return "강당";
                default: return "용도 ID " + venueId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public static IReadOnlyDictionary<ulong, LotDetails> Load(string installationPath)
        {
            if (String.IsNullOrWhiteSpace(installationPath) || !Directory.Exists(installationPath))
                return new Dictionary<ulong, LotDetails>();

            FileInfo[] packages;
            try { packages = EnumeratePackages(installationPath).Select(path => new FileInfo(path)).ToArray(); }
            catch (IOException) { return new Dictionary<ulong, LotDetails>(); }
            catch (UnauthorizedAccessException) { return new Dictionary<ulong, LotDetails>(); }

            string stamp;
            try {
                stamp = String.Join("\n", packages.Select(file => file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks));
            } catch (IOException) { return new Dictionary<ulong, LotDetails>(); }
              catch (UnauthorizedAccessException) { return new Dictionary<ulong, LotDetails>(); }

            lock (CacheLock) {
                if (String.Equals(cacheStamp, stamp, StringComparison.Ordinal) && cache != null) return cache;
                var data = new Dictionary<ulong, LotDetails>();
                bool complete = true;
                foreach (FileInfo package in packages) {
                    try { ReadPackage(package.FullName, data); }
                    catch (InvalidDataException) { complete = false; }
                    catch (IOException) { complete = false; }
                    catch (UnauthorizedAccessException) { complete = false; }
                }
                if (complete) {
                    cache = data;
                    cacheStamp = stamp;
                }
                return data;
            }
        }

        private static IEnumerable<string> EnumeratePackages(string root)
        {
            string[] packs = Directory.GetDirectories(root).Select(Path.GetFileName)
                .Where(name => Regex.IsMatch(name, "^(EP|GP|FP|SP)[0-9]{2,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            string baseClient = Path.Combine(root, "Data", "Client");
            var patchPaths = new[] { baseClient }.Concat(packs.Select(pack => Path.Combine(root, "Delta", pack)));
            var fullPaths = new[] { baseClient }.Concat(packs.Select(pack => Path.Combine(root, pack)));
            foreach (string file in BuildPackages(patchPaths, "ClientDeltaBuild*.package")) yield return file;
            foreach (string file in BuildPackages(fullPaths, "ClientFullBuild*.package")) yield return file;
        }

        private static IEnumerable<string> BuildPackages(IEnumerable<string> folders, string pattern)
        {
            foreach (string folder in folders) {
                if (!Directory.Exists(folder)) continue;
                foreach (string file in Directory.GetFiles(folder, pattern).OrderBy(name => name, StringComparer.OrdinalIgnoreCase))
                    yield return file;
            }
        }

        private static void ReadPackage(string file, Dictionary<ulong, LotDetails> details)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var input = new BinaryReader(stream)) {
                if (stream.Length < 96 || input.ReadUInt32() != 0x46504244) throw new InvalidDataException("DBPF 헤더를 읽을 수 없습니다.");
                stream.Position = 36;
                uint count = input.ReadUInt32();
                ulong position = input.ReadUInt32();
                int length = input.ReadInt32();
                if (count == 0) return;
                if (position == 0) {
                    stream.Position = 64;
                    position = input.ReadUInt64();
                }
                if (length < 4 || length > MaxIndexSize || position < 96 || position > (ulong)stream.Length ||
                    (ulong)length > (ulong)stream.Length - position)
                    throw new InvalidDataException("DBPF 인덱스 범위가 잘못되었습니다.");
                stream.Position = (long)position;

                using (var index = new BinaryReader(new MemoryStream(input.ReadBytes(length), false))) {
                    uint flags = index.ReadUInt32();
                    if (flags > 7 || count > length / 16) throw new InvalidDataException("DBPF 인덱스 형식이 잘못되었습니다.");
                    uint fixedType = (flags & 1) != 0 ? index.ReadUInt32() : 0;
                    uint fixedGroup = (flags & 2) != 0 ? index.ReadUInt32() : 0;
                    uint fixedHigh = (flags & 4) != 0 ? index.ReadUInt32() : 0;
                    for (uint item = 0; item < count; item++) {
                        uint type = (flags & 1) != 0 ? fixedType : index.ReadUInt32();
                        uint group = (flags & 2) != 0 ? fixedGroup : index.ReadUInt32();
                        uint high = (flags & 4) != 0 ? fixedHigh : index.ReadUInt32();
                        ulong instance = ((ulong)high << 32) | index.ReadUInt32();
                        uint offset = index.ReadUInt32();
                        uint storedWord = index.ReadUInt32();
                        uint size = storedWord & 0x7fffffff;
                        uint rawSize = index.ReadUInt32();
                        uint compression = (storedWord & 0x80000000) != 0 ? index.ReadUInt32() & 0xffff : 0;
                        if (type != DescriptionType || group != 0 || instance == 0 || details.ContainsKey(instance)) continue;

                        // A removed or unsupported patch entry still shadows the older full-build resource.
                        details.Add(instance, null);
                        if (compression == RemovedCompression || offset < 96 || size == 0 || size > MaxDetailsLength ||
                            rawSize < 22 || rawSize > MaxDetailsLength || (ulong)offset + size > (ulong)stream.Length)
                            continue;

                        stream.Position = offset;
                        byte[] stored = input.ReadBytes((int)size);
                        if (stored.Length != size) continue;
                        try {
                            details[instance] = Parse(SaveCatalog.DecodeDbpfResource(stored, 0, stored.Length, compression, (int)rawSize));
                        } catch (InvalidDataException) { }
                          catch (EndOfStreamException) { }
                    }
                }
            }
        }

        private static LotDetails Parse(byte[] raw)
        {
            uint version = BitConverter.ToUInt32(raw, 0);
            if (version != 6 && version != 9 && version != 12) return null;
            ulong worldDescriptionId = BitConverter.ToUInt64(raw, 4);
            uint lotId = BitConverter.ToUInt32(raw, 12);
            int width = raw[20], depth = raw[21];
            if (worldDescriptionId == 0 || lotId == 0 || width == 0 || depth == 0) return null;
            return new LotDetails(width, depth, lotId, BitConverter.ToUInt32(raw, 16), worldDescriptionId);
        }
    }
}
