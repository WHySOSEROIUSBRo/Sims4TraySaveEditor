using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SimsTrayPlanner
{
    // A bounded protobuf editor. Unmodified fields are written from the original byte ranges.
    internal sealed class EditorSaveMessage
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly List<Field> fields = new List<Field>();
        private readonly EditorSaveMessage parent;
        private bool changed;

        private sealed class Field
        {
            internal int Number, Wire, Start, TagEnd, ValueStart, End;
            internal byte[] Input, Replacement;
            internal ulong Integer;
            internal EditorSaveMessage Child;

            internal void Write(Stream output)
            {
                if (Input != null && Replacement == null && (Child == null || !Child.changed))
                {
                    output.Write(Input, Start, End - Start);
                    return;
                }
                byte[] value = Replacement ?? Child.Serialize();
                if (Input == null) WriteVarint(output, ((ulong)Number << 3) | (uint)Wire);
                else output.Write(Input, Start, TagEnd - Start);
                if (Wire == 2) WriteVarint(output, (ulong)value.Length);
                output.Write(value, 0, value.Length);
            }
        }

        private EditorSaveMessage(EditorSaveMessage parent)
        {
            this.parent = parent;
        }

        internal static EditorSaveMessage Parse(byte[] input)
        {
            return Parse(input, 0, input.Length, null);
        }

        internal EditorSaveMessage SelectFields(params int[] numbers)
        {
            var selected = new HashSet<int>(numbers);
            using (var stream = new MemoryStream())
            {
                foreach (Field field in fields.Where(item => selected.Contains(item.Number))) field.Write(stream);
                return Parse(stream.ToArray());
            }
        }

        internal EditorSaveMessage WithoutFields(params int[] numbers)
        {
            var excluded = new HashSet<int>(numbers);
            using (var stream = new MemoryStream())
            {
                foreach (Field field in fields.Where(item => !excluded.Contains(item.Number))) field.Write(stream);
                return Parse(stream.ToArray());
            }
        }

        internal bool IsEmpty { get { return fields.Count == 0; } }

        internal void SetMessage(int number, EditorSaveMessage message)
        {
            SetBytes(number, message.Serialize());
        }

        private static EditorSaveMessage Parse(byte[] input, int start, int end, EditorSaveMessage parent)
        {
            var result = new EditorSaveMessage(parent);
            int position = start;
            while (position < end)
            {
                int tagStart = position;
                ulong tag = ReadVarint(input, ref position, end);
                if ((tag >> 3) == 0 || (tag >> 3) > 0x1fffffff)
                    throw new InvalidDataException("올바르지 않은 세이브 필드 번호입니다.");
                var field = new Field {
                    Input = input, Start = tagStart, TagEnd = position, ValueStart = position,
                    Number = (int)(tag >> 3), Wire = (int)(tag & 7)
                };
                switch (field.Wire)
                {
                    case 0: field.Integer = ReadVarint(input, ref position, end); break;
                    case 1:
                        position = Advance(position, end, 8);
                        field.Integer = BitConverter.ToUInt64(input, field.ValueStart);
                        break;
                    case 2:
                        ulong length = ReadVarint(input, ref position, end);
                        field.ValueStart = position;
                        position = Advance(position, end, length);
                        break;
                    case 5: position = Advance(position, end, 4); break;
                    default: throw new InvalidDataException("지원하지 않는 세이브 필드 형식입니다.");
                }
                field.End = position;
                result.fields.Add(field);
            }
            return result;
        }

        internal EditorSaveMessage Message(int number, bool required = false)
        {
            Field field = Single(number, 2, required);
            return field == null ? null : Child(field);
        }

        internal IEnumerable<EditorSaveMessage> Messages(int number)
        {
            foreach (Field field in fields.Where(item => item.Number == number))
            {
                RequireWire(field, 2);
                yield return Child(field);
            }
        }

        private EditorSaveMessage Child(Field field)
        {
            if (field.Child == null)
            {
                field.Child = field.Replacement == null
                    ? Parse(field.Input, field.ValueStart, field.End, this)
                    : Parse(field.Replacement, 0, field.Replacement.Length, this);
                // A newly appended/replaced message can subsequently be edited in the same batch.
                if (field.Replacement != null)
                {
                    field.Child.changed = true;
                    field.Replacement = null;
                }
            }
            return field.Child;
        }

        internal ulong Number(int number, int wire, bool required = false)
        {
            Field field = Single(number, wire, required);
            return field == null ? 0 : field.Integer;
        }

        internal byte[] Bytes(int number, bool required = false)
        {
            Field field = Single(number, 2, required);
            if (field == null) return null;
            if (field.Replacement != null) return field.Replacement;
            if (field.Child != null && field.Child.changed) return field.Child.Serialize();
            var bytes = new byte[field.End - field.ValueStart];
            Buffer.BlockCopy(field.Input, field.ValueStart, bytes, 0, bytes.Length);
            return bytes;
        }

        internal string Text(int number)
        {
            byte[] bytes = Bytes(number);
            return bytes == null ? null : Utf8.GetString(bytes);
        }

        internal bool IsEmptyOrDefaultCurfew()
        {
            // GameplayZoneData.curfew_setting has proto2 default -1 (all one bits on the wire).
            return fields.Count == 0 || (fields.Count == 1 && fields[0].Number == 15 && Number(15, 0, true) == UInt64.MaxValue);
        }

        internal float Float(int number)
        {
            Field field = Single(number, 5, true);
            return field.Replacement == null
                ? BitConverter.ToSingle(field.Input, field.ValueStart) : BitConverter.ToSingle(field.Replacement, 0);
        }

        internal List<ulong> FixedIds(int number)
        {
            var result = new List<ulong>();
            foreach (Field field in fields.Where(item => item.Number == number))
            {
                if (field.Wire == 1) { result.Add(field.Integer); continue; }
                RequireWire(field, 2);
                byte[] input = field.Replacement ?? field.Input;
                int start = field.Replacement == null ? field.ValueStart : 0;
                int end = field.Replacement == null ? field.End : input.Length;
                if ((end - start) % 8 != 0)
                    throw new InvalidDataException("가족 명단의 저장 형식이 예상과 다릅니다.");
                for (int at = start; at < end; at += 8)
                    result.Add(BitConverter.ToUInt64(input, at));
            }
            return result;
        }

        internal void SetFixedIds(int number, IEnumerable<ulong> values)
        {
            fields.RemoveAll(item => item.Number == number);
            using (var bytes = new MemoryStream())
            using (var writer = new BinaryWriter(bytes))
            {
                foreach (ulong value in values) writer.Write(value);
                if (bytes.Length != 0) Add(number, 2).Replacement = bytes.ToArray();
            }
            MarkChanged();
        }

        internal void SetNumber(int number, int wire, ulong value)
        {
            Field field = Single(number, wire);
            if (field != null && field.Integer == value) return;
            if (field == null) field = Add(number, wire);
            field.Integer = value;
            if (wire == 1) field.Replacement = BitConverter.GetBytes(value);
            else
            {
                using (var stream = new MemoryStream(10))
                {
                    WriteVarint(stream, value);
                    field.Replacement = stream.ToArray();
                }
            }
            MarkChanged();
        }

        internal void SetText(int number, string value) { SetBytes(number, Utf8.GetBytes(value)); }

        internal void SetBytes(int number, byte[] bytes)
        {
            Field field = Single(number, 2) ?? Add(number, 2);
            field.Replacement = bytes;
            field.Child = null;
            MarkChanged();
        }

        internal void AppendMessage(int number, EditorSaveMessage message)
        {
            Add(number, 2).Replacement = message.Serialize();
            MarkChanged();
        }

        internal void SetFloat(int number, float value)
        {
            var field = Single(number, 5) ?? Add(number, 5);
            field.Replacement = BitConverter.GetBytes(value);
            MarkChanged();
        }

        internal void RemoveMessage(int number)
        {
            Remove(number, 2);
        }

        internal void RemoveMessage(int number, EditorSaveMessage child)
        {
            var field = fields.FirstOrDefault(item => item.Number == number && item.Wire == 2 && ReferenceEquals(item.Child, child));
            if (field == null) throw new InvalidDataException("지울 반복 레코드를 확인할 수 없습니다.");
            fields.Remove(field);
            MarkChanged();
        }

        internal List<ulong> VarintList(int number)
        {
            var values = new List<ulong>();
            foreach (var field in fields.Where(item => item.Number == number))
            {
                if (field.Wire == 0) { values.Add(field.Integer); continue; }
                RequireWire(field, 2);
                var input = field.Replacement ?? field.Input;
                int position = field.Replacement == null ? field.ValueStart : 0;
                int end = field.Replacement == null ? field.End : input.Length;
                while (position < end) values.Add(ReadVarint(input, ref position, end));
            }
            return values;
        }

        internal void SetVarintList(int number, IEnumerable<ulong> values)
        {
            fields.RemoveAll(item => item.Number == number);
            using (var bytes = new MemoryStream())
            {
                foreach (ulong value in values) WriteVarint(bytes, value);
                if (bytes.Length != 0) Add(number, 2).Replacement = bytes.ToArray();
            }
            MarkChanged();
        }

        // Retain each surviving integer’s original payload and packing, including unrecognized IDs.
        internal void EditVarintMembers(int number, ISet<ulong> removed, IEnumerable<ulong> appended)
        {
            bool edited = false;
            if (removed != null && removed.Count != 0)
                foreach (var field in fields.Where(item => item.Number == number).ToArray())
                {
                    if (field.Wire == 0)
                    {
                        if (removed.Contains(field.Integer)) { fields.Remove(field); edited = true; }
                        continue;
                    }
                    RequireWire(field, 2);
                    var source = field.Replacement ?? field.Input;
                    int position = field.Replacement == null ? field.ValueStart : 0;
                    int end = field.Replacement == null ? field.End : source.Length;
                    int length = end - position;
                    using (var payload = new MemoryStream(length))
                    {
                        while (position < end)
                        {
                            int start = position;
                            if (!removed.Contains(ReadVarint(source, ref position, end)))
                                payload.Write(source, start, position - start);
                        }
                        if (payload.Length == length) continue;
                        if (payload.Length == 0) fields.Remove(field);
                        else field.Replacement = payload.ToArray();
                        edited = true;
                    }
                }
            if (appended != null)
                using (var payload = new MemoryStream())
                {
                    foreach (ulong id in appended) WriteVarint(payload, id);
                    if (payload.Length != 0)
                    {
                        Add(number, 2).Replacement = payload.ToArray();
                        edited = true;
                    }
                }
            if (edited) MarkChanged();
        }

        internal void RemoveNumber(int number, int wire)
        {
            Remove(number, wire);
        }

        private void Remove(int number, int wire)
        {
            Field field = Single(number, wire);
            if (field == null) return;
            fields.Remove(field);
            MarkChanged();
        }

        private Field Add(int number, int wire)
        {
            var field = new Field { Number = number, Wire = wire };
            fields.Add(field);
            return field;
        }

        private Field Single(int number, int wire, bool required = false)
        {
            Field result = null;
            foreach (Field field in fields.Where(item => item.Number == number))
            {
                if (result != null) throw new InvalidDataException("단일 세이브 필드가 중복됩니다. " + number);
                RequireWire(field, wire);
                result = field;
            }
            if (required && result == null) throw new InvalidDataException("필수 세이브 필드가 없습니다. " + number);
            return result;
        }

        private static void RequireWire(Field field, int wire)
        {
            if (field.Wire != wire) throw new InvalidDataException("세이브 필드 형식이 예상과 다릅니다. " + field.Number);
        }

        private void MarkChanged()
        {
            if (changed) return;
            changed = true;
            if (parent != null) parent.MarkChanged();
        }

        internal byte[] Serialize()
        {
            using (var stream = new MemoryStream())
            {
                foreach (Field field in fields) field.Write(stream);
                return stream.ToArray();
            }
        }

        private static int Advance(int position, int end, ulong amount)
        {
            if (amount > (ulong)(end - position)) throw new InvalidDataException("세이브 필드 길이가 레코드 범위를 벗어났습니다.");
            return position + (int)amount;
        }

        private static ulong ReadVarint(byte[] input, ref int position, int end)
        {
            ulong result = 0;
            for (int shift = 0; shift < 70; shift += 7)
            {
                if (position == end) throw new InvalidDataException("세이브 필드 값이 중간에 끊겼습니다.");
                int part = input[position++];
                if (shift == 63 && part > 1) throw new InvalidDataException("세이브 정수 범위를 초과했습니다.");
                result |= (ulong)(part & 0x7f) << shift;
                if (part < 128) return result;
            }
            throw new InvalidDataException("지원하는 세이브 정수 범위를 초과했습니다.");
        }

        private static void WriteVarint(Stream output, ulong value)
        {
            while (value >= 128)
            {
                output.WriteByte((byte)((value & 127) | 128));
                value >>= 7;
            }
            output.WriteByte((byte)value);
        }
    }
}
