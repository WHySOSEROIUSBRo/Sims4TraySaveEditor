using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace SimsTrayPlanner
{
    internal sealed class FamilyPackageEntry
    {
        public ulong Instance;
        public uint Type, Group, Stored, Decoded, Compression;
        public long Offset;
    }

    internal static class FamilyDependencyIndex
    {
        private const uint CasPartType = 0x034aeecb;
        private const int HeaderSize = 96;
        private const int MaximumIndex = 48 * 1024 * 1024;
        private const int MaximumResource = 4 * 1024 * 1024;
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class CacheEntry
        {
            public long Length, Stamp;
            public List<FamilyPackageEntry> Entries;
        }

        internal static List<FamilyPackageEntry> Read(FileInfo file, CancellationToken token)
        {
            long length = file.Length;
            long stamp = file.LastWriteTimeUtc.Ticks;
            CacheEntry old;
            lock (Gate)
                if (Cache.TryGetValue(file.FullName, out old) && old.Length == length && old.Stamp == stamp) return old.Entries;

            var result = ReadEntries(file, length, stamp, (type, group) => type == CasPartType, token);
            lock (Gate)
            {
                if (Cache.Count >= 8192) Cache.Clear();
                Cache[file.FullName] = new CacheEntry { Length = length, Stamp = stamp, Entries = result };
            }
            return result;
        }

        internal static List<FamilyPackageEntry> ReadSelected(FileInfo file, Func<uint, uint, bool> matches,
            CancellationToken token)
        {
            return ReadEntries(file, file.Length, file.LastWriteTimeUtc.Ticks, matches, token);
        }

        private static List<FamilyPackageEntry> ReadEntries(FileInfo file, long length, long stamp,
            Func<uint, uint, bool> matches, CancellationToken token)
        {
            List<FamilyPackageEntry> result;
            using (var stream = Open(file.FullName))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length != length || length < HeaderSize || reader.ReadUInt32() != 0x46504244 || reader.ReadUInt32() != 2)
                    throw new InvalidDataException("지원하지 않거나 바뀐 DBPF 파일입니다.");
                stream.Position = 36;
                uint count = reader.ReadUInt32();
                ulong start = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                if (count == 0 && size == 0) return new List<FamilyPackageEntry>();
                if (start == 0)
                {
                    stream.Position = 64;
                    start = reader.ReadUInt64();
                }
                if (start < HeaderSize || start > (ulong)length || size < 4 || size > MaximumIndex ||
                    size > (ulong)length - start || count > (size - 4) / 16)
                    throw new InvalidDataException("DBPF 인덱스 범위가 정상적이지 않습니다.");
                stream.Position = (long)start;
                byte[] bytes = reader.ReadBytes((int)size);
                if (bytes.Length != size) throw new EndOfStreamException("DBPF 인덱스가 잘렸습니다.");
                result = ReadEntries(bytes, length, count, matches, token);
            }

            file.Refresh();
            if (file.Length != length || file.LastWriteTimeUtc.Ticks != stamp)
                throw new IOException("검사 중 패키지 파일이 변경됐습니다.");
            return result;
        }

        private static List<FamilyPackageEntry> ReadEntries(byte[] index, long packageSize, uint count,
            Func<uint, uint, bool> matches, CancellationToken token)
        {
            var entries = new List<FamilyPackageEntry>();
            int at = 0;
            uint flags = Next(index, ref at);
            if (flags > 7) throw new InvalidDataException("지원하지 않는 DBPF 인덱스 표시입니다.");
            uint? commonType = (flags & 1) == 0 ? null : (uint?)Next(index, ref at);
            uint? commonGroup = (flags & 2) == 0 ? null : (uint?)Next(index, ref at);
            uint? commonHigh = (flags & 4) == 0 ? null : (uint?)Next(index, ref at);
            for (uint i = 0; i < count; i++)
            {
                if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
                uint type = commonType ?? Next(index, ref at);
                uint group = commonGroup ?? Next(index, ref at);
                ulong high = commonHigh ?? Next(index, ref at);
                uint low = Next(index, ref at);
                uint offset = Next(index, ref at);
                uint storedWord = Next(index, ref at);
                uint decoded = Next(index, ref at);
                uint compression = (storedWord & 0x80000000) == 0 ? 0 : Next(index, ref at) & 0xffff;
                if (!matches(type, group) || compression == 0xffe0) continue;
                uint stored = storedWord & 0x7fffffff;
                if (stored == 0 || offset < HeaderSize || (long)offset + stored > packageSize)
                    throw new InvalidDataException("리소스가 DBPF 파일 범위를 벗어났습니다.");
                entries.Add(new FamilyPackageEntry {
                    Instance = (high << 32) | low, Type = type, Group = group, Offset = offset, Stored = stored,
                    Decoded = decoded, Compression = compression
                });
            }
            if (at != index.Length) throw new InvalidDataException("DBPF 인덱스 길이가 실제 항목과 일치하지 않습니다.");
            return entries;
        }

        internal static string ContentHash(FileInfo file, FamilyPackageEntry entry)
        {
            byte[] decoded = ReadResource(file, entry, MaximumResource);
            using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(decoded));
        }

        internal static byte[] ReadResource(FileInfo file, FamilyPackageEntry entry, int maximumBytes)
        {
            if (entry.Stored > maximumBytes || entry.Decoded == 0 || entry.Decoded > maximumBytes)
                throw new InvalidDataException("리소스의 압축 크기를 검증할 수 없습니다.");
            long length = file.Length;
            long stamp = file.LastWriteTimeUtc.Ticks;
            byte[] data;
            using (var source = Open(file.FullName))
            using (var reader = new BinaryReader(source))
            {
                if (source.Length != length || entry.Offset + entry.Stored > source.Length)
                    throw new IOException("리소스 읽기 중 패키지가 바뀌었습니다.");
                source.Position = entry.Offset;
                data = reader.ReadBytes((int)entry.Stored);
            }
            file.Refresh();
            if (file.Length != length || file.LastWriteTimeUtc.Ticks != stamp || data.Length != entry.Stored)
                throw new IOException("리소스 읽기 중 패키지가 바뀌었습니다.");
            return SaveCatalog.DecodeDbpfResource(data, 0, data.Length, entry.Compression, (int)entry.Decoded);
        }

        private static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        private static uint Next(byte[] bytes, ref int position)
        {
            if (position > bytes.Length - 4) throw new EndOfStreamException("DBPF 인덱스 항목이 잘렸습니다.");
            uint value = BitConverter.ToUInt32(bytes, position);
            position += 4;
            return value;
        }
    }
}
