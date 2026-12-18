using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SimsTrayPlanner
{
    internal sealed class DraftRecoveryFile
    {
        private const uint LegacyFormat = 0x31524453; // SDR1
        private const uint EvictionFormat = 0x32524453; // SDR2 adds queued evictions.
        private const uint MemberEditFormat = 0x33524453; // SDR3 adds queued member edits.
        private const uint SocialEditFormat = 0x34524453; // SDR4 adds social relationships.
        private const uint SentimentFormat = 0x35524453; // SDR5 adds directional sentiment changes.
        private const uint FamilyRelationshipFormat = 0x36524453; // SDR6 adds direct family relationships between lots.
        private const uint TrayMemberFormat = 0x37524453; // SDR7 adds individual Tray Sims and grouped family links.
        private const uint KinshipFormat = 0x38524453; // SDR8 records the side of an indirect family relationship.
        private const uint RosterEditFormat = 0x39524453; // SDR9 adds individual roster removals.
        private const uint StateEditFormat = 0x41524453; // SDRA adds state changes and individual Tray addition edits.
        private const uint TraitEditFormat = 0x42524453; // SDRB adds selective trait edits.
        private const uint LifeStageFormat = 0x43524453; // SDRC adds life stage and occult form choices.
        private const uint PlayStartFormat = 0x44524453; // SDRD adds the starting household choice.
        private const uint PlayStartClearFormat = 0x45524453; // SDRE adds explicit clearing of the starting household.
        private const uint CareerEditFormat = 0x46524453; // SDRF adds career edits.
        private const uint SchoolEnrollmentFormat = 0x47524453; // SDRG adds high school enrollment edits.
        private const uint Format = 0x48524453; // SDRH adds school grade edits.
        private const int DigestLength = 32;
        private const int MaximumBytes = 16 * 1024 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal DraftRecoveryState State;
        internal byte[] Payload;
        internal string Generation, SnapshotSha256;
        internal DateTime CreatedUtc;
        private uint storageFormat = Format;

        internal static bool SamePlacement(Placement first, Placement second)
        {
            return String.Equals(EditSignature(writer => WritePlacement(writer, first)),
                EditSignature(writer => WritePlacement(writer, second)), StringComparison.Ordinal);
        }

        internal static bool SameEdits(IEnumerable<EditorSaveChange> first, IEnumerable<EditorSaveChange> second)
        {
            return first.Select(item => EditSignature(writer => WriteChange(writer, item)))
                .SequenceEqual(second.Select(item => EditSignature(writer => WriteChange(writer, item))), StringComparer.Ordinal);
        }

        private static string EditSignature(Action<BinaryWriter> write)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Utf8)) {
                write(writer);
                writer.Flush();
                return Convert.ToBase64String(stream.ToArray());
            }
        }

        internal static byte[] EncodeState(DraftRecoveryState state)
        {
            using (var payload = new MemoryStream())
            using (var writer = new BinaryWriter(payload, Utf8, true))
            {
                writer.Write(state.SourcePath);
                writer.Write(state.Fingerprint);
                WriteText(writer, state.SelectedWorld);
                WriteNumber(writer, state.SelectedZone);
                WriteText(writer, state.Language);
                var placements = state.CopyPlacements();
                writer.Write(placements.Length);
                foreach (Placement item in placements) WritePlacement(writer, item);
                var changes = state.CopyChanges();
                writer.Write(changes.Length);
                foreach (EditorSaveChange item in changes) WriteChange(writer, item);
                var settings = state.CopySettings();
                writer.Write(settings.Count);
                foreach (var pair in settings.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    writer.Write(pair.Key);
                    WriteText(writer, pair.Value);
                }
                writer.Flush();
                if (payload.Length > MaximumBytes - 512) throw new InvalidDataException("자동 저장의 크기 상한을 초과했습니다.");
                return payload.ToArray();
            }
        }

        internal void Write(Stream output)
        {
            using (var encoded = new MemoryStream())
            using (var writer = new BinaryWriter(encoded, Utf8, true))
            {
                writer.Write(storageFormat);
                writer.Write(Generation);
                writer.Write(CreatedUtc.Ticks);
                WriteText(writer, SnapshotSha256);
                writer.Write(Payload.Length);
                writer.Write(Payload);
                writer.Flush();
                byte[] body = encoded.ToArray();
                byte[] digest = Hash(body, body.Length);
                output.Write(body, 0, body.Length);
                output.Write(digest, 0, digest.Length);
            }
        }

        internal static DraftRecoveryFile Read(Stream stream)
        {
            if (stream.Length <= DigestLength || stream.Length > MaximumBytes)
                throw new InvalidDataException("자동 저장의 파일 길이가 올바르지 않습니다.");
            using (var input = new BinaryReader(stream, Utf8, true))
            {
                byte[] bytes = input.ReadBytes((int)stream.Length);
                int bodyLength = bytes.Length - DigestLength;
                if (bodyLength <= 0 || !Hash(bytes, bodyLength).SequenceEqual(bytes.Skip(bodyLength)))
                    throw new InvalidDataException("자동 저장의 파일 내용이 변경되었습니다.");
                using (var body = new MemoryStream(bytes, 0, bodyLength, false))
                using (var reader = new BinaryReader(body, Utf8, true))
                {
                    uint storedFormat = reader.ReadUInt32();
                    if (storedFormat != Format && storedFormat != SchoolEnrollmentFormat && storedFormat != CareerEditFormat && storedFormat != PlayStartClearFormat && storedFormat != PlayStartFormat && storedFormat != LifeStageFormat &&
                        storedFormat != TraitEditFormat && storedFormat != StateEditFormat &&
                        storedFormat != RosterEditFormat && storedFormat != KinshipFormat && storedFormat != TrayMemberFormat &&
                        storedFormat != FamilyRelationshipFormat && storedFormat != SentimentFormat &&
                        storedFormat != SocialEditFormat && storedFormat != MemberEditFormat &&
                        storedFormat != EvictionFormat && storedFormat != LegacyFormat)
                        throw new InvalidDataException("지원하는 자동 저장 버전이 아닙니다.");
                    string generation = reader.ReadString();
                    DateTime createdUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
                    string snapshotSha256 = ReadText(reader);
                    if (!IsGeneration(generation) || (snapshotSha256 != null && !DraftRecoveryState.IsSha256(snapshotSha256)))
                        throw new InvalidDataException("자동 저장의 세대 또는 사본 SHA-256이 올바르지 않습니다.");
                    int payloadLength = reader.ReadInt32();
                    if (payloadLength < 1 || payloadLength != body.Length - body.Position)
                        throw new InvalidDataException("자동 저장의 기록 길이가 올바르지 않습니다.");
                    byte[] payload = reader.ReadBytes(payloadLength);
                    return new DraftRecoveryFile {
                        State = DecodeState(payload, storedFormat), Payload = payload, Generation = generation, storageFormat = storedFormat,
                        CreatedUtc = createdUtc, SnapshotSha256 = snapshotSha256
                    };
                }
            }
        }

        internal static bool IsGeneration(string value)
        {
            Guid result;
            return Guid.TryParseExact(value, "N", out result) && result != Guid.Empty;
        }

        private static DraftRecoveryState DecodeState(byte[] bytes, uint storedFormat)
        {
            using (var payload = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(payload, Utf8, true))
            {
                string source = reader.ReadString();
                string fingerprint = reader.ReadString();
                string world = ReadText(reader);
                ulong? zone = ReadNumber(reader);
                string language = ReadText(reader);
                int placementCount = ReadCount(reader, 8192);
                var placements = new Placement[placementCount];
                for (int index = 0; index < placements.Length; index++) placements[index] = ReadPlacement(reader, storedFormat);
                int changeCount = ReadCount(reader, 8192);
                var changes = new EditorSaveChange[changeCount];
                for (int index = 0; index < changes.Length; index++) changes[index] = ReadChange(reader, storedFormat);
                int settingCount = ReadCount(reader, 64);
                var settings = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int index = 0; index < settingCount; index++) settings.Add(reader.ReadString(), ReadText(reader));
                if (payload.Position != payload.Length) throw new InvalidDataException("자동 저장에 추가 데이터가 있습니다.");
                return new DraftRecoveryState(source, fingerprint, placements, changes, world, zone, language, settings);
            }
        }

        private static void WritePlacement(BinaryWriter writer, Placement item)
        {
            WriteText(writer, item.SourceName);
            writer.Write(item.TrayFile);
            writer.Write(item.TrayDigest);
            WriteText(writer, item.Members);
            writer.Write(item.ZoneId);
            WriteText(writer, item.World);
            WriteText(writer, item.TargetName);
            writer.Write(item.DesiredName);
            WriteNumber(writer, item.DesiredFunds);
            WriteText(writer, item.DesiredDescription);
            WriteMemberEdits(writer, item.MemberEdits);
            writer.Write(item.TrayExcludedSimIds == null ? 0 : item.TrayExcludedSimIds.Length);
            if (item.TrayExcludedSimIds != null)
                foreach (var id in item.TrayExcludedSimIds) writer.Write(id);
        }

        private static Placement ReadPlacement(BinaryReader reader, uint storedFormat)
        {
            return new Placement {
                SourceName = ReadText(reader), TrayFile = reader.ReadString(), TrayDigest = reader.ReadString(),
                Members = ReadText(reader), ZoneId = reader.ReadUInt64(), World = ReadText(reader),
                TargetName = ReadText(reader), DesiredName = reader.ReadString(), DesiredFunds = ReadNumber(reader),
                DesiredDescription = HasMemberEdits(storedFormat) ? ReadText(reader) : null,
                MemberEdits = HasMemberEdits(storedFormat) ? ReadMemberEdits(reader, storedFormat) : null,
                TrayExcludedSimIds = storedFormat >= RosterEditFormat ? ReadTrayExclusions(reader) : null
            };
        }

        private static void WriteChange(BinaryWriter writer, EditorSaveChange item, bool topLevel = true)
        {
            writer.Write(item.HouseholdId);
            WriteNumber(writer, item.Funds);
            WriteNumber(writer, item.ZoneId);
            WriteNumber(writer, item.SimId);
            WriteNumber(writer, item.SkillId);
            writer.Write(item.SkillXp.HasValue);
            if (item.SkillXp.HasValue) writer.Write(item.SkillXp.Value);
            WriteText(writer, item.HouseholdName);
            WriteText(writer, item.Description);
            WriteText(writer, item.FirstName);
            WriteText(writer, item.LastName);
            WriteText(writer, item.TrayPath);
            WriteText(writer, item.TrayExpectedSha256);
            WriteNumber(writer, item.EvictZoneId);
            writer.Write(item.RemoveSkill);
            WriteNumber(writer, item.RelationTargetId);
            writer.Write((int)item.RelationEdit);
            if (topLevel)
            {
                WriteMemberEdits(writer, item.TrayMemberEdits);
                WriteSocial(writer, item.Social);
                WriteFamilyRelationship(writer, item.FamilyRelation);
                WriteTrayMember(writer, item.TrayMember);
                writer.Write(item.MemberRemoval != null);
                if (item.MemberRemoval != null) {
                    writer.Write(item.MemberRemoval.HouseholdId);
                    writer.Write(item.MemberRemoval.SimId);
                }
                WriteSimState(writer, item.SimState);
                writer.Write(item.PlayStart != null);
                if (item.PlayStart != null) {
                    writer.Write(item.PlayStart.ZoneId);
                    writer.Write(item.PlayStart.HouseholdId);
                    WriteText(writer, item.PlayStart.TrayFile);
                    WriteText(writer, item.PlayStart.TraySha256);
                    writer.Write(item.PlayStart.Clear);
                }
            }
        }

        private static EditorSaveChange ReadChange(BinaryReader reader, uint storedFormat, bool topLevel = true)
        {
            return new EditorSaveChange {
                HouseholdId = reader.ReadUInt64(), Funds = ReadNumber(reader), ZoneId = ReadNumber(reader),
                SimId = ReadNumber(reader), SkillId = ReadNumber(reader),
                SkillXp = reader.ReadBoolean() ? reader.ReadSingle() : (float?)null,
                HouseholdName = ReadText(reader), Description = ReadText(reader),
                FirstName = ReadText(reader), LastName = ReadText(reader),
                TrayPath = ReadText(reader), TrayExpectedSha256 = ReadText(reader),
                EvictZoneId = storedFormat != LegacyFormat ? ReadNumber(reader) : null,
                RemoveSkill = HasMemberEdits(storedFormat) && reader.ReadBoolean(),
                RelationTargetId = HasMemberEdits(storedFormat) ? ReadNumber(reader) : null,
                RelationEdit = HasMemberEdits(storedFormat) ? (SimRelationEdit)reader.ReadInt32() : SimRelationEdit.None,
                TrayMemberEdits = HasMemberEdits(storedFormat) && topLevel ? ReadMemberEdits(reader, storedFormat) : null,
                Social = topLevel && storedFormat >= SocialEditFormat ? ReadSocial(reader, storedFormat) : null,
                FamilyRelation = topLevel && storedFormat >= FamilyRelationshipFormat ? ReadFamilyRelationship(reader, storedFormat) : null,
                TrayMember = topLevel && storedFormat >= TrayMemberFormat ? ReadTrayMember(reader, storedFormat) : null,
                MemberRemoval = topLevel && storedFormat >= RosterEditFormat && reader.ReadBoolean()
                    ? new SavedMemberRemoval { HouseholdId = reader.ReadUInt64(), SimId = reader.ReadUInt64() } : null,
                SimState = topLevel && storedFormat >= StateEditFormat ? ReadSimState(reader, storedFormat) : null,
                PlayStart = topLevel && storedFormat >= PlayStartFormat && reader.ReadBoolean() ? new PlayStartChange {
                    ZoneId = reader.ReadUInt64(), HouseholdId = reader.ReadUInt64(),
                    TrayFile = ReadText(reader), TraySha256 = ReadText(reader),
                    Clear = storedFormat >= PlayStartClearFormat && reader.ReadBoolean()
                } : null
            };
        }

        private static bool HasMemberEdits(uint format)
        {
            return format >= MemberEditFormat;
        }

        private static ulong[] ReadTrayExclusions(BinaryReader reader)
        {
            int count = ReadCount(reader, 8);
            if (count == 0) return null;
            var ids = new ulong[count];
            for (int index = 0; index < ids.Length; index++) ids[index] = reader.ReadUInt64();
            return ids;
        }

        private static void WriteMemberEdits(BinaryWriter writer, EditorSaveChange[] members)
        {
            writer.Write(members == null ? 0 : members.Length);
            if (members != null)
                foreach (var member in members) WriteChange(writer, member, false);
        }

        private static EditorSaveChange[] ReadMemberEdits(BinaryReader reader, uint storedFormat)
        {
            int count = ReadCount(reader, 1024);
            if (count == 0) return null;
            var members = new EditorSaveChange[count];
            for (int index = 0; index < count; index++) members[index] = ReadChange(reader, storedFormat, false);
            return members;
        }

        private static void WriteSocial(BinaryWriter writer, SocialRelationshipChange relationship)
        {
            writer.Write(relationship != null);
            if (relationship == null) return;
            WriteSocialSim(writer, relationship.First);
            WriteSocialSim(writer, relationship.Second);
            writer.Write(relationship.Friendship.HasValue);
            if (relationship.Friendship.HasValue) writer.Write(relationship.Friendship.Value);
            writer.Write(relationship.Romance.HasValue);
            if (relationship.Romance.HasValue) writer.Write(relationship.Romance.Value);
            writer.Write(relationship.Dating.HasValue);
            if (relationship.Dating.HasValue) writer.Write(relationship.Dating.Value);
            var sentiments = relationship.Sentiments;
            writer.Write(sentiments == null ? 0 : sentiments.Length);
            if (sentiments != null)
                foreach (var sentiment in sentiments) {
                    writer.Write(sentiment.Id);
                    writer.Write(sentiment.FromFirst);
                    writer.Write(sentiment.Add);
                }
        }

        private static SocialRelationshipChange ReadSocial(BinaryReader reader, uint storedFormat)
        {
            if (!reader.ReadBoolean()) return null;
            return new SocialRelationshipChange {
                First = ReadSocialSim(reader, storedFormat), Second = ReadSocialSim(reader, storedFormat),
                Friendship = reader.ReadBoolean() ? reader.ReadInt32() : (int?)null,
                Romance = reader.ReadBoolean() ? reader.ReadInt32() : (int?)null,
                Dating = reader.ReadBoolean() ? reader.ReadBoolean() : (bool?)null,
                Sentiments = storedFormat >= SentimentFormat ? ReadSentiments(reader) : null
            };
        }

        private static void WriteFamilyRelationship(BinaryWriter writer, FamilyRelationshipChange relationship)
        {
            writer.Write(relationship != null);
            if (relationship == null) return;
            WriteSocialSim(writer, relationship.First);
            WriteSocialSim(writer, relationship.Second);
            writer.Write((int)relationship.Operation);
            writer.Write(relationship.GroupId.ToByteArray());
            writer.Write(relationship.GroupCenter != null);
            if (relationship.GroupCenter != null) WriteSocialSim(writer, relationship.GroupCenter);
            writer.Write(relationship.Maternal);
        }

        private static FamilyRelationshipChange ReadFamilyRelationship(BinaryReader reader, uint storedFormat)
        {
            if (!reader.ReadBoolean()) return null;
            return new FamilyRelationshipChange { First = ReadSocialSim(reader, storedFormat), Second = ReadSocialSim(reader, storedFormat),
                Operation = (SimRelationEdit)reader.ReadInt32(), GroupId = storedFormat >= TrayMemberFormat ? ReadGuid(reader) : Guid.Empty,
                GroupCenter = storedFormat >= TrayMemberFormat && reader.ReadBoolean() ? ReadSocialSim(reader, storedFormat) : null,
                Maternal = storedFormat >= KinshipFormat && reader.ReadBoolean() };
        }

        private static void WriteTrayMember(BinaryWriter writer, TrayMemberAddition addition)
        {
            writer.Write(addition != null);
            if (addition == null) return;
            writer.Write(addition.WorkId.ToByteArray());
            writer.Write(addition.RecipientHouseholdId);
            WriteText(writer, addition.RecipientTrayFile);
            WriteText(writer, addition.RecipientTraySha256);
            writer.Write(addition.DonorPath);
            writer.Write(addition.DonorSha256);
            writer.Write(addition.DonorSimId);
            WriteMemberEdits(writer, addition.MemberEdits);
        }

        private static TrayMemberAddition ReadTrayMember(BinaryReader reader, uint storedFormat)
        {
            if (!reader.ReadBoolean()) return null;
            return new TrayMemberAddition { WorkId = ReadGuid(reader), RecipientHouseholdId = reader.ReadUInt64(),
                RecipientTrayFile = ReadText(reader), RecipientTraySha256 = ReadText(reader), DonorPath = reader.ReadString(),
                DonorSha256 = reader.ReadString(), DonorSimId = reader.ReadUInt64(),
                MemberEdits = storedFormat >= StateEditFormat ? ReadMemberEdits(reader, storedFormat) : null };
        }

        private static void WriteSimState(BinaryWriter writer, SimStateChange change)
        {
            writer.Write(change != null);
            if (change == null) return;
            WriteSocialSim(writer, change.Sim);
            writer.Write(change.ElapsedDays.HasValue);
            if (change.ElapsedDays.HasValue) writer.Write(change.ElapsedDays.Value);
            WriteNumber(writer, change.MoodPresetId);
            writer.Write(change.Motives == null ? 0 : change.Motives.Length);
            if (change.Motives != null)
                foreach (var motive in change.Motives) { writer.Write(motive.Id); writer.Write(motive.Value); }
            writer.Write(change.Traits == null ? 0 : change.Traits.Length);
            if (change.Traits != null)
                foreach (var trait in change.Traits) { writer.Write(trait.Id); writer.Write(trait.Add); }
            WriteNumber(writer, change.AgeStage);
            WriteNumber(writer, change.OccultType);
            writer.Write(change.Careers == null ? 0 : change.Careers.Length);
            if (change.Careers != null)
                foreach (var career in change.Careers) {
                    writer.Write(career.CareerId);
                    writer.Write(career.TrackId);
                    writer.Write(career.Level);
                    writer.Write(career.Remove);
                }
            writer.Write(change.SchoolDroppedOut.HasValue);
            if (change.SchoolDroppedOut.HasValue) writer.Write(change.SchoolDroppedOut.Value);
            writer.Write(change.SchoolGrade.HasValue);
            if (change.SchoolGrade.HasValue) writer.Write(change.SchoolGrade.Value);
        }

        private static SimStateChange ReadSimState(BinaryReader reader, uint storedFormat)
        {
            if (!reader.ReadBoolean()) return null;
            var change = new SimStateChange { Sim = ReadSocialSim(reader, storedFormat),
                ElapsedDays = reader.ReadBoolean() ? reader.ReadSingle() : (float?)null, MoodPresetId = ReadNumber(reader) };
            int count = ReadCount(reader, 6);
            if (count != 0) {
                change.Motives = new SimMotiveChange[count];
                for (int index = 0; index < count; index++)
                    change.Motives[index] = new SimMotiveChange { Id = reader.ReadUInt64(), Value = reader.ReadSingle() };
            }
            int traits = storedFormat >= TraitEditFormat ? ReadCount(reader, DraftRecoveryState.MaximumTraitEdits) : 0;
            if (traits != 0) {
                change.Traits = new SimTraitChange[traits];
                for (int index = 0; index < traits; index++)
                    change.Traits[index] = new SimTraitChange { Id = reader.ReadUInt64(), Add = reader.ReadBoolean() };
            }
            if (storedFormat >= LifeStageFormat) {
                change.AgeStage = ReadNumber(reader);
                change.OccultType = ReadNumber(reader);
            }
            if (storedFormat >= CareerEditFormat) {
                int careers = ReadCount(reader, DraftRecoveryState.MaximumCareerEdits);
                if (careers != 0) {
                    change.Careers = new SimCareerChange[careers];
                    for (int index = 0; index < careers; index++)
                        change.Careers[index] = new SimCareerChange {
                            CareerId = reader.ReadUInt64(), TrackId = reader.ReadUInt64(),
                            Level = reader.ReadInt32(), Remove = reader.ReadBoolean()
                        };
                }
            }
            if (storedFormat >= SchoolEnrollmentFormat && reader.ReadBoolean()) change.SchoolDroppedOut = reader.ReadBoolean();
            if (storedFormat >= Format && reader.ReadBoolean()) change.SchoolGrade = reader.ReadInt32();
            return change;
        }

        private static SocialSentimentEdit[] ReadSentiments(BinaryReader reader)
        {
            int count = ReadCount(reader, DraftRecoveryState.MaximumSentimentEdits);
            if (count == 0) return null;
            var edits = new SocialSentimentEdit[count];
            for (int index = 0; index < count; index++) edits[index] = new SocialSentimentEdit {
                Id = reader.ReadUInt64(), FromFirst = reader.ReadBoolean(), Add = reader.ReadBoolean()
            };
            return edits;
        }

        private static void WriteSocialSim(BinaryWriter writer, SocialSimReference sim)
        {
            writer.Write(sim.SimId);
            WriteText(writer, sim.TrayFile);
            writer.Write(sim.DraftMemberId.ToByteArray());
        }

        private static SocialSimReference ReadSocialSim(BinaryReader reader, uint storedFormat)
        {
            return new SocialSimReference { SimId = reader.ReadUInt64(), TrayFile = ReadText(reader),
                DraftMemberId = storedFormat >= TrayMemberFormat ? ReadGuid(reader) : Guid.Empty };
        }

        private static Guid ReadGuid(BinaryReader reader)
        {
            byte[] bytes = reader.ReadBytes(16);
            if (bytes.Length != 16) throw new EndOfStreamException();
            return new Guid(bytes);
        }

        private static void WriteText(BinaryWriter writer, string value)
        {
            writer.Write(value != null);
            if (value != null) writer.Write(value);
        }

        private static string ReadText(BinaryReader reader)
        {
            return reader.ReadBoolean() ? reader.ReadString() : null;
        }

        private static void WriteNumber(BinaryWriter writer, ulong? value)
        {
            writer.Write(value.HasValue);
            if (value.HasValue) writer.Write(value.Value);
        }

        private static ulong? ReadNumber(BinaryReader reader)
        {
            return reader.ReadBoolean() ? reader.ReadUInt64() : (ulong?)null;
        }

        private static int ReadCount(BinaryReader reader, int upperBound)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > upperBound) throw new InvalidDataException("자동 저장의 기록 수가 올바르지 않습니다.");
            return count;
        }

        private static byte[] Hash(byte[] value, int count)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(value, 0, count);
        }
    }
}
