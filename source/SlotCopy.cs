using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace SimsTrayPlanner
{
    internal static class SlotCopy
    {
        private const int HeaderLength = 96;
        private const int MaximumSaveBytes = 256 * 1024 * 1024;
        private const int MaximumRefPackSize = 0xffffff;
        private static readonly Regex ManualFile = new Regex("^Slot_([0-9a-f]{8})\\.save$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Entry
        {
            public int Offset;
            public int Size;
            public int IndexPosition;
        }

        private sealed class Container
        {
            public bool HasIndex32, HasIndex64;
            public int IndexOffset, IndexLength;
            public List<Entry> Entries;
            public Entry Save;
            public byte[] SaveData;
        }

        // Experimental clone of a normal manual save. This does not update the live game library.
        public static void Write(string source, string destination, uint nextSlot)
        {
            Write(source, destination, nextSlot, null, null);
        }

        internal static void Write(string source, string destination, uint nextSlot,
            string expectedSourceSha256, Func<byte[], byte[]> mutate)
        {
            source = Path.GetFullPath(source);
            destination = Path.GetFullPath(destination);
            uint currentSlot = GetManualSlot(source);
            if (GetManualSlot(destination) != nextSlot || nextSlot == currentSlot)
                throw new InvalidDataException("Choose a different manual slot and use its matching Slot_XXXXXXXX.save filename.");
            EnsureAvailable(destination);
            WithSource(source, expectedSourceSha256, bytes => WriteCore(bytes, destination, currentSlot, nextSlot, mutate));
        }

        internal static void Read(string source, string expectedSourceSha256, Action<byte[]> inspect)
        {
            source = Path.GetFullPath(source);
            uint slot = GetManualSlot(source);
            WithSource(source, expectedSourceSha256, bytes => {
                byte[] data = ReadContainer(bytes).SaveData;
                SlotPosition(data, slot);
                inspect(data);
            });
        }

        private static void WithSource(string source, string expectedSourceSha256, Action<byte[]> use)
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length < HeaderLength || input.Length > MaximumSaveBytes)
                    throw new InvalidDataException("The save is outside the supported file size range.");
                byte[] sourceBytes = new byte[(int)input.Length];
                int position = 0;
                while (position < sourceBytes.Length)
                {
                    int read = input.Read(sourceBytes, position, sourceBytes.Length - position);
                    if (read == 0) throw new EndOfStreamException("The original save ended unexpectedly.");
                    position += read;
                }
                if (expectedSourceSha256 != null && !String.Equals(expectedSourceSha256,
                    Hash(sourceBytes), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("기준 세이브가 변경됐습니다. 파일을 다시 열어 주세요.");
                use(sourceBytes);
            }
        }

        internal static string Fingerprint(string source)
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
                return Hex(sha.ComputeHash(input));
        }

        private static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                return Hex(sha.ComputeHash(bytes));
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        private static void EnsureAvailable(string destination)
        {
            if (File.Exists(destination) || Directory.Exists(destination) ||
                Directory.GetFileSystemEntries(Path.GetDirectoryName(destination), Path.GetFileName(destination) + ".*").Length > 0)
                throw new IOException("선택한 슬롯 번호의 파일 또는 복구본이 이미 있습니다.");
        }

        private static Container ReadContainer(byte[] sourceBytes)
        {
            if (sourceBytes.Length < HeaderLength || sourceBytes.Length > MaximumSaveBytes ||
                UInt32(sourceBytes, 0) != 0x46504244 || UInt32(sourceBytes, 4) != 2 || UInt32(sourceBytes, 8) != 1)
                throw new InvalidDataException("This prototype supports DBPF 2.1 manual saves only.");

            uint at32 = UInt32(sourceBytes, 40);
            ulong at64 = BitConverter.ToUInt64(sourceBytes, 64);
            if (at32 != 0 && at64 != 0 && at32 != at64)
                throw new InvalidDataException("DBPF index pointers disagree.");
            int indexOffset = CheckedOffset(at32 != 0 ? at32 : at64, sourceBytes.Length);
            int indexLength = CheckedOffset(UInt32(sourceBytes, 44), sourceBytes.Length);
            if (indexOffset < HeaderLength || indexLength < 4 || indexLength != sourceBytes.Length - indexOffset)
                throw new InvalidDataException("The DBPF index must end at the end of the file.");
            int count = CheckedOffset(UInt32(sourceBytes, 36), indexLength / 16);

            var entries = new List<Entry>(count);
            int saveRawLength;
            Entry save = ScanIndex(sourceBytes, indexOffset, count, entries, out saveRawLength);
            return new Container {
                HasIndex32 = at32 != 0, HasIndex64 = at64 != 0, IndexOffset = indexOffset, IndexLength = indexLength,
                Entries = entries, Save = save, SaveData = DecodeRefPack(sourceBytes, save.Offset, save.Size, saveRawLength)
            };
        }

        private static int SlotPosition(byte[] data, uint expectedSlot)
        {
            int topLength;
            int slotStart = FindField(data, 0, data.Length, 2, 2, out topLength);
            int slotIdLength;
            int slotIdPosition = FindField(data, slotStart, slotStart + topLength, 1, 1, out slotIdLength);
            if (slotIdLength != 8 || BitConverter.ToUInt64(data, slotIdPosition) != expectedSlot)
                throw new InvalidDataException("세이브의 내부 슬롯 번호가 파일 이름과 일치하지 않습니다.");
            return slotIdPosition;
        }

        internal static void ValidateDataLength(byte[] data)
        {
            if (data == null || data.Length == 0 || data.Length > MaximumRefPackSize)
                throw new InvalidDataException("The edited save data exceeds the supported RefPack length.");
        }

        private static void WriteCore(byte[] sourceBytes, string destination, uint currentSlot, uint nextSlot,
            Func<byte[], byte[]> mutate)
        {
            Container container = ReadContainer(sourceBytes);
            byte[] saveData = container.SaveData;
            int slotIdPosition = SlotPosition(saveData, currentSlot);
            Buffer.BlockCopy(BitConverter.GetBytes((ulong)nextSlot), 0, saveData, slotIdPosition, 8);

            if (mutate != null)
                saveData = mutate(saveData);
            ValidateDataLength(saveData);
            SlotPosition(saveData, nextSlot);

            byte[] newPayload = EncodeRefPack(saveData);
            byte[] check = DecodeRefPack(newPayload, 0, newPayload.Length, saveData.Length);
            for (int position = 0; position < check.Length; position++)
                if (check[position] != saveData[position])
                    throw new InvalidDataException("The edited save did not round-trip through compression.");
            Entry save = container.Save;
            int indexOffset = container.IndexOffset, indexLength = container.IndexLength;
            int delta = newPayload.Length - save.Size;
            int newIndexOffset = checked(indexOffset + delta);
            if (checked(newIndexOffset + indexLength) > MaximumSaveBytes)
                throw new InvalidDataException("The cloned file exceeds the supported file size range.");

            var header = new byte[HeaderLength];
            Buffer.BlockCopy(sourceBytes, 0, header, 0, HeaderLength);
            if (container.HasIndex32)
                PutUInt32(header, 40, (uint)newIndexOffset);
            if (container.HasIndex64)
                Buffer.BlockCopy(BitConverter.GetBytes((ulong)newIndexOffset), 0, header, 64, 8);

            var index = new byte[indexLength];
            Buffer.BlockCopy(sourceBytes, indexOffset, index, 0, indexLength);
            PutUInt32(index, save.IndexPosition + 4, 0x80000000U | (uint)newPayload.Length);
            PutUInt32(index, save.IndexPosition + 8, (uint)saveData.Length);
            int sourcePayloadEnd = save.Offset + save.Size;
            foreach (Entry entry in container.Entries)
            {
                if (entry.Offset >= sourcePayloadEnd)
                    PutUInt32(index, entry.IndexPosition, (uint)checked(entry.Offset + delta));
            }

            string parent = Path.GetDirectoryName(destination);
            string temporary = Path.Combine(parent, ".sims-slot-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsTemporary = false;
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    output.Write(header, 0, header.Length);
                    output.Write(sourceBytes, HeaderLength, save.Offset - HeaderLength);
                    output.Write(newPayload, 0, newPayload.Length);
                    output.Write(sourceBytes, sourcePayloadEnd, indexOffset - sourcePayloadEnd);
                    output.Write(index, 0, index.Length);
                    output.Flush(true);
                }
                VerifyStaged(temporary, sourceBytes, save.Offset, sourcePayloadEnd, indexOffset, header, newPayload, index);
                EnsureAvailable(destination);
                File.Move(temporary, destination);
                ownsTemporary = false;
            }
            finally
            {
                if (ownsTemporary)
                    File.Delete(temporary);
            }
        }

        private static uint GetManualSlot(string path)
        {
            Match match = ManualFile.Match(Path.GetFileName(path));
            uint slot;
            if (!match.Success || !uint.TryParse(match.Groups[1].Value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out slot) ||
                slot == 0 || slot == uint.MaxValue)
                throw new InvalidDataException("Expected a normal manual Slot_XXXXXXXX.save file.");
            return slot;
        }

        private static void VerifyStaged(string temporary, byte[] source, int payloadStart, int payloadEnd, int indexStart,
            byte[] header, byte[] payload, byte[] index)
        {
            var scratch = new byte[64 * 1024];
            using (var input = File.OpenRead(temporary))
            {
                VerifyBytes(input, scratch, header, 0, header.Length);
                VerifyBytes(input, scratch, source, HeaderLength, payloadStart - HeaderLength);
                VerifyBytes(input, scratch, payload, 0, payload.Length);
                VerifyBytes(input, scratch, source, payloadEnd, indexStart - payloadEnd);
                VerifyBytes(input, scratch, index, 0, index.Length);
                if (input.ReadByte() != -1)
                    throw new InvalidDataException("The staged save has unexpected trailing bytes.");
            }
        }

        private static void VerifyBytes(Stream input, byte[] scratch, byte[] expected, int offset, int count)
        {
            while (count > 0)
            {
                int size = input.Read(scratch, 0, Math.Min(count, scratch.Length));
                if (size == 0)
                    throw new InvalidDataException("The staged save ended before all bytes were verified.");
                for (int i = 0; i < size; i++)
                {
                    if (scratch[i] != expected[offset + i])
                        throw new InvalidDataException("The staged save bytes do not match the requested copy.");
                }
                offset += size;
                count -= size;
            }
        }

        private static Entry ScanIndex(byte[] bytes, int indexOffset, int count, List<Entry> entries, out int saveRawLength)
        {
            int position = indexOffset;
            uint flags = ReadIndexUInt32(bytes, ref position);
            if (flags > 7)
                throw new InvalidDataException("Unsupported DBPF index flags.");
            uint? sharedType = (flags & 1) != 0 ? (uint?)ReadIndexUInt32(bytes, ref position) : null;
            uint? sharedGroup = (flags & 2) != 0 ? (uint?)ReadIndexUInt32(bytes, ref position) : null;
            uint? sharedInstanceHigh = (flags & 4) != 0 ? (uint?)ReadIndexUInt32(bytes, ref position) : null;
            var keys = new HashSet<Tuple<uint, uint, uint, uint>>();
            Entry save = null;
            saveRawLength = 0;
            for (int i = 0; i < count; i++)
            {
                uint type = sharedType ?? ReadIndexUInt32(bytes, ref position);
                uint group = sharedGroup ?? ReadIndexUInt32(bytes, ref position);
                uint high = sharedInstanceHigh ?? ReadIndexUInt32(bytes, ref position);
                uint low = ReadIndexUInt32(bytes, ref position);
                if (!keys.Add(Tuple.Create(type, group, high, low)))
                    throw new InvalidDataException("A DBPF resource key occurs more than once.");

                var entry = new Entry();
                entry.IndexPosition = position - indexOffset;
                entry.Offset = CheckedOffset(ReadIndexUInt32(bytes, ref position), indexOffset);
                uint sizeField = ReadIndexUInt32(bytes, ref position);
                entry.Size = CheckedOffset(sizeField & 0x7fffffff, indexOffset - entry.Offset);
                if (entry.Size != 0 && entry.Offset < HeaderLength)
                    throw new InvalidDataException("A DBPF payload overlaps the header.");
                uint rawLength = ReadIndexUInt32(bytes, ref position);
                uint compression = (sizeField & 0x80000000) != 0 ? ReadIndexUInt32(bytes, ref position) & 0xffff : 0;
                entries.Add(entry);

                if (type != 0x0d)
                    continue;
                if (save != null || group != 0 || compression != 0xffff || entry.Size < 6 || rawLength == 0)
                    throw new InvalidDataException("Expected exactly one RefPack SaveGameData resource.");
                save = entry;
                saveRawLength = CheckedOffset(rawLength, MaximumRefPackSize);
            }
            if (position != bytes.Length || save == null)
                throw new InvalidDataException("Invalid DBPF index or missing SaveGameData resource.");

            entries.Sort((first, second) => first.Offset.CompareTo(second.Offset));
            int payloadEnd = HeaderLength;
            foreach (Entry entry in entries)
            {
                if (entry.Size == 0)
                    continue;
                if (entry.Offset < payloadEnd)
                    throw new InvalidDataException("DBPF resource payloads overlap.");
                payloadEnd = entry.Offset + entry.Size;
            }
            return save;
        }

        private static byte[] DecodeRefPack(byte[] input, int start, int length, int rawLength)
        {
            int end = start + length;
            if (input[start] != 0x50 || input[start + 1] != 0xfb ||
                ((input[start + 2] << 16) | (input[start + 3] << 8) | input[start + 4]) != rawLength)
                throw new InvalidDataException("Unsupported RefPack header or declared size.");
            int source = start + 5;
            int target = 0;
            var output = new byte[rawLength];
            bool stop = false;
            while (source < end && !stop)
            {
                int command = input[source++];
                int literal = 0, copy = 0, distance = 0;
                if (command < 0x80)
                {
                    int a = ReadRefByte(input, ref source, end);
                    literal = command & 3;
                    copy = ((command & 0x1c) >> 2) + 3;
                    distance = ((command & 0x60) << 3) + a + 1;
                }
                else if (command < 0xc0)
                {
                    int a = ReadRefByte(input, ref source, end);
                    int b = ReadRefByte(input, ref source, end);
                    literal = a >> 6;
                    copy = (command & 0x3f) + 4;
                    distance = ((a & 0x3f) << 8) + b + 1;
                }
                else if (command < 0xe0)
                {
                    int a = ReadRefByte(input, ref source, end);
                    int b = ReadRefByte(input, ref source, end);
                    int c = ReadRefByte(input, ref source, end);
                    literal = command & 3;
                    copy = ((command & 0x0c) << 6) + c + 5;
                    distance = ((command & 0x10) << 12) + (a << 8) + b + 1;
                }
                else if (command < 0xfc)
                    literal = ((command & 0x1f) << 2) + 4;
                else
                {
                    literal = command & 3;
                    stop = true;
                }

                if (literal > end - source || literal + copy > output.Length - target || distance > target + literal)
                    throw new InvalidDataException("Invalid RefPack run.");
                Buffer.BlockCopy(input, source, output, target, literal);
                source += literal;
                target += literal;
                for (int i = 0; i < copy; i++, target++)
                    output[target] = output[target - distance];
            }
            if (!stop || source != end || target != rawLength)
                throw new InvalidDataException("RefPack payload did not end at its declared length.");
            return output;
        }

        private static byte[] EncodeRefPack(byte[] uncompressed)
        {
            int length = uncompressed.Length;
            using (var stream = new MemoryStream(length + (length / 112) + 7))
            {
                stream.WriteByte(0x50);
                stream.WriteByte(0xfb);
                stream.WriteByte((byte)(length >> 16));
                stream.WriteByte((byte)(length >> 8));
                stream.WriteByte((byte)length);
                int offset = 0;
                while (length - offset >= 4)
                {
                    int literal = Math.Min(112, ((length - offset) / 4) * 4);
                    stream.WriteByte((byte)(0xe0 + (literal / 4) - 1));
                    stream.Write(uncompressed, offset, literal);
                    offset += literal;
                }
                stream.WriteByte((byte)(0xfc + length - offset));
                stream.Write(uncompressed, offset, length - offset);
                return stream.ToArray();
            }
        }

        private static int FindField(byte[] bytes, int start, int end, int number, int expectedWire, out int length)
        {
            int position = start;
            int match = -1;
            length = 0;
            while (position < end)
            {
                ulong tag = ReadVarint(bytes, ref position, end);
                ulong field = tag >> 3;
                int wire = (int)(tag & 7);
                if (field == 0 || field > 0x1fffffff)
                    throw new InvalidDataException("Invalid protobuf field number.");
                int valueStart = position;
                switch (wire)
                {
                    case 0: ReadVarint(bytes, ref position, end); break;
                    case 1: position += CheckedOffset(8, end - position); break;
                    case 2:
                        ulong size = ReadVarint(bytes, ref position, end);
                        valueStart = position;
                        position += CheckedOffset(size, end - position);
                        break;
                    case 5: position += CheckedOffset(4, end - position); break;
                    default: throw new InvalidDataException("Unsupported protobuf wire type.");
                }
                if (field != (uint)number)
                    continue;
                if (match >= 0 || wire != expectedWire)
                    throw new InvalidDataException("The requested slot field is duplicated or has an unexpected wire type.");
                match = valueStart;
                length = position - valueStart;
            }
            if (match < 0)
                throw new InvalidDataException("The requested slot field is missing.");
            return match;
        }

        private static ulong ReadVarint(byte[] bytes, ref int position, int end)
        {
            ulong value = 0;
            for (int i = 0; i < 10; i++)
            {
                if (position >= end)
                    throw new InvalidDataException("Truncated protobuf varint.");
                int part = bytes[position++];
                if (i == 9 && part > 1)
                    throw new InvalidDataException("Protobuf varint exceeds 64 bits.");
                value |= (ulong)(part & 0x7f) << (7 * i);
                if ((part & 0x80) == 0)
                    return value;
            }
            throw new InvalidDataException("Protobuf varint exceeds 64 bits.");
        }

        private static int ReadRefByte(byte[] bytes, ref int position, int end)
        {
            if (position >= end)
                throw new InvalidDataException("Truncated RefPack run.");
            return bytes[position++];
        }

        private static int CheckedOffset(ulong value, int maximum)
        {
            if (maximum < 0 || value > (uint)maximum)
                throw new InvalidDataException("A binary field extends beyond its enclosing record.");
            return (int)value;
        }

        private static uint ReadIndexUInt32(byte[] bytes, ref int position)
        {
            if (position > bytes.Length - 4)
                throw new InvalidDataException("Truncated DBPF index.");
            uint value = UInt32(bytes, position);
            position += 4;
            return value;
        }

        private static uint UInt32(byte[] bytes, int position)
        {
            return BitConverter.ToUInt32(bytes, position);
        }

        private static void PutUInt32(byte[] bytes, int position, uint value)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(value), 0, bytes, position, 4);
        }
    }
}
