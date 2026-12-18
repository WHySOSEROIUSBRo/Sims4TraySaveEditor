using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimsTrayPlanner
{
    internal sealed class DraftRecoveryState
    {
        internal const int MaximumCareerEdits = 32;
        private const int MaximumChanges = 8192;
        private const int MaximumSettings = 64;
        internal const int MaximumSentimentEdits = 64;
        internal const int MaximumTraitEdits = 32;
        private static readonly Regex Sha256 = new Regex("\\A[0-9a-fA-F]{64}\\z", RegexOptions.CultureInvariant);
        private readonly Placement[] placements;
        private readonly EditorSaveChange[] changes;
        private readonly Dictionary<string, string> settings;

        internal DraftRecoveryState(string sourcePath, string fingerprint, IEnumerable<Placement> placements,
            IEnumerable<EditorSaveChange> changes, string selectedWorld, ulong? selectedZone, string language,
            IDictionary<string, string> settings = null)
        {
            if (!IsSha256(fingerprint)) throw new InvalidDataException("기준 세이브 SHA-256이 올바르지 않습니다.");
            if (!IsAbsolutePath(sourcePath))
                throw new InvalidDataException("자동 저장에 절대 세이브 경로가 필요합니다.");
            SourcePath = Path.GetFullPath(sourcePath);
            Fingerprint = fingerprint.ToLowerInvariant();
            SelectedWorld = CheckText(selectedWorld);
            SelectedZone = selectedZone == 0 ? null : selectedZone;
            Language = CheckText(language);
            this.placements = (placements ?? Enumerable.Empty<Placement>()).Take(MaximumChanges + 1).Select(CopyPlacement).ToArray();
            this.changes = (changes ?? Enumerable.Empty<EditorSaveChange>()).Take(MaximumChanges + 1).Select(CopyChange).ToArray();
            this.settings = settings == null ? new Dictionary<string, string>(StringComparer.Ordinal) :
                new Dictionary<string, string>(settings, StringComparer.Ordinal);
            if (this.placements.Length > MaximumChanges || this.changes.Length > MaximumChanges || this.settings.Count > MaximumSettings)
                throw new InvalidDataException("자동 저장의 변경 또는 설정 개수를 초과했습니다.");
            var zones = new HashSet<ulong>();
            var trayFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Placement item in this.placements)
            {
                if (item.ZoneId == 0 || !zones.Add(item.ZoneId) || !trayFiles.Add(item.TrayFile) ||
                    !IsTrayFileName(item.TrayFile) ||
                    !IsSha256(item.TrayDigest))
                    throw new InvalidDataException("자동 저장의 Tray 항목 또는 부지 예약이 올바르지 않습니다.");
            }
            var evictedZones = new HashSet<ulong>();
            var evictedHouseholds = new HashSet<ulong>();
            var addedMembers = new Dictionary<Guid, TrayMemberAddition>();
            var removedMembers = new HashSet<ulong>();
            var unplacedFundsPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hasPlayStart = false;
            foreach (EditorSaveChange item in this.changes)
            {
                if (item.PlayStart != null) {
                    if (hasPlayStart) throw new InvalidDataException("자동 저장의 시작 가구가 중복됩니다.");
                    hasPlayStart = true;
                    continue;
                }
                if (item.MemberRemoval != null) {
                    if (!removedMembers.Add(item.MemberRemoval.SimId))
                        throw new InvalidDataException("같은 심의 가구 분리 작업이 중복됩니다.");
                    continue;
                }
                if (item.TrayMember != null)
                {
                    if (addedMembers.ContainsKey(item.TrayMember.WorkId))
                        throw new InvalidDataException("자동 저장의 새 구성원 작업 ID가 중복됩니다.");
                    addedMembers.Add(item.TrayMember.WorkId, item.TrayMember);
                    continue;
                }
                if (item.Social != null || item.FamilyRelation != null || item.SimState != null) continue;
                bool import = item.TrayPath != null || item.TrayExpectedSha256 != null;
                if (item.EvictZoneId.HasValue && (item.EvictZoneId.Value == 0 || item.HouseholdId == 0 ||
                    !evictedZones.Add(item.EvictZoneId.Value) || !evictedHouseholds.Add(item.HouseholdId) || import ||
                    item.ZoneId.HasValue || item.Funds.HasValue || item.SimId.HasValue || item.SkillId.HasValue || item.SkillXp.HasValue ||
                    item.RemoveSkill || item.RelationTargetId.HasValue || item.RelationEdit != SimRelationEdit.None || item.TrayMemberEdits != null ||
                    item.HouseholdName != null || item.Description != null || item.FirstName != null || item.LastName != null))
                    throw new InvalidDataException("자동 저장의 퇴거 예약이 올바르지 않습니다.");
                if ((!import && item.HouseholdId == 0) || item.ZoneId == 0 || item.SimId == 0 || item.SkillId == 0 ||
                    (item.ZoneId.HasValue && !zones.Add(item.ZoneId.Value)) ||
                    (item.SkillXp.HasValue && (Single.IsNaN(item.SkillXp.Value) || Single.IsInfinity(item.SkillXp.Value))))
                    throw new InvalidDataException("자동 저장의 편집 ID 또는 기술 값이 올바르지 않습니다.");
                if (import && (item.HouseholdId != 0 || (!item.ZoneId.HasValue && !item.IsUnplacedTrayFunds) || item.SimId.HasValue || item.SkillId.HasValue ||
                    item.SkillXp.HasValue || item.FirstName != null || item.LastName != null ||
                    !IsSha256(item.TrayExpectedSha256) || !IsAbsolutePath(item.TrayPath) ||
                    !String.Equals(Path.GetExtension(item.TrayPath), ".householdbinary", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("자동 저장의 직접 등록 Tray 항목이 올바르지 않습니다.");
                if (!import && item.TrayMemberEdits != null)
                    throw new InvalidDataException("자동 저장의 Tray 가구원 편집 대상이 올바르지 않습니다.");
                if (import)
                {
                    item.TrayPath = Path.GetFullPath(item.TrayPath);
                    if (!item.IsUnplacedTrayFunds) trayFiles.Add(Path.GetFileName(item.TrayPath));
                    else if (item.HouseholdName != null || item.Description != null || item.TrayMemberEdits != null ||
                        item.RelationTargetId.HasValue || item.RemoveSkill || !unplacedFundsPaths.Add(item.TrayPath))
                        throw new InvalidDataException("자동 저장의 미배치 Tray 자금 항목이 올바르지 않습니다.");
                }
            }
            CheckRelationshipPairs(this.changes.Where(item => item.Social != null)
                .Select(item => Tuple.Create(item.Social.First, item.Social.Second)), trayFiles, addedMembers);
            var familyChanges = this.changes.Where(item => item.FamilyRelation != null).Select(item => item.FamilyRelation).ToArray();
            var familyTrayFiles = new HashSet<string>(trayFiles, StringComparer.OrdinalIgnoreCase);
            familyTrayFiles.UnionWith(addedMembers.Values.Select(item => item.RecipientTrayFile).Where(file => file != null));
            CheckRelationshipPairs(familyChanges.Select(item => Tuple.Create(item.First, item.Second)), familyTrayFiles, addedMembers);
            foreach (var change in familyChanges.Where(item => item.GroupCenter != null))
                CheckRelationSim(change.GroupCenter, familyTrayFiles, addedMembers);
            var simStateKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in this.changes.Where(change => change.SimState != null)) {
                CheckRelationSim(item.SimState.Sim, familyTrayFiles, addedMembers);
                if (!simStateKeys.Add(SocialSimKey(item.SimState.Sim)))
                    throw new InvalidDataException("같은 심의 상태 편집이 자동 저장에 중복됩니다.");
            }
            foreach (var pair in this.settings)
            {
                if (String.IsNullOrWhiteSpace(pair.Key)) throw new InvalidDataException("자동 저장의 설정 이름이 비어 있습니다.");
                CheckText(pair.Key);
                CheckText(pair.Value);
            }
        }

        internal string SourcePath { get; private set; }
        internal string Fingerprint { get; private set; }
        internal string SelectedWorld { get; private set; }
        internal ulong? SelectedZone { get; private set; }
        internal string Language { get; private set; }
        internal bool HasEdits { get { return placements.Length != 0 || changes.Length != 0; } }

        internal Placement[] CopyPlacements() { return placements.Select(CopyPlacement).ToArray(); }
        internal EditorSaveChange[] CopyChanges() { return changes.Select(CopyChange).ToArray(); }
        internal Dictionary<string, string> CopySettings() { return new Dictionary<string, string>(settings, StringComparer.Ordinal); }

        internal static bool IsSha256(string value) { return value != null && Sha256.IsMatch(value); }

        internal static bool IsAbsolutePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || path.Length < 3) return false;
            if (Char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/')) return true;
            return path.Length > 4 && path.StartsWith("\\\\", StringComparison.Ordinal) && path[2] != '?' && path[2] != '.';
        }

        private static string CheckText(string value)
        {
            if (value != null && (value.Length > 32768 || value.IndexOf('\0') >= 0))
                throw new InvalidDataException("자동 저장의 문자열 범위를 벗어났습니다.");
            return value;
        }

        private static bool IsTrayFileName(string value)
        {
            return !String.IsNullOrEmpty(value) && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                Path.GetFileName(value) == value &&
                String.Equals(Path.GetExtension(value), ".householdbinary", StringComparison.OrdinalIgnoreCase);
        }

        internal static Placement CopyPlacement(Placement item)
        {
            if (item == null) throw new InvalidDataException("빈 Tray 항목은 기록할 수 없습니다.");
            return new Placement {
                SourceName = CheckText(item.SourceName), TrayFile = CheckText(item.TrayFile), TrayDigest = CheckText(item.TrayDigest),
                Members = CheckText(item.Members), ZoneId = item.ZoneId, World = CheckText(item.World),
                TargetName = CheckText(item.TargetName), DesiredName = CheckText(item.DesiredName) ?? String.Empty,
                DesiredFunds = item.DesiredFunds, DesiredDescription = CheckText(item.DesiredDescription),
                MemberEdits = CopyMemberEdits(item.MemberEdits), TrayExcludedSimIds = CopyExcludedSims(item.TrayExcludedSimIds)
            };
        }

        internal static EditorSaveChange CopyChange(EditorSaveChange item)
        {
            if (item == null) throw new InvalidDataException("빈 편집은 기록할 수 없습니다.");
            if (item.Social != null || item.FamilyRelation != null || item.TrayMember != null || item.MemberRemoval != null ||
                item.SimState != null || item.PlayStart != null)
            {
                if (new[] { item.Social != null, item.FamilyRelation != null, item.TrayMember != null, item.MemberRemoval != null,
                        item.SimState != null, item.PlayStart != null }
                        .Count(present => present) != 1 ||
                    item.HouseholdId != 0 || item.Funds.HasValue || item.ZoneId.HasValue || item.EvictZoneId.HasValue ||
                    item.SimId.HasValue || item.SkillId.HasValue || item.SkillXp.HasValue || item.RemoveSkill ||
                    item.RelationTargetId.HasValue || item.RelationEdit != SimRelationEdit.None || item.HouseholdName != null ||
                    item.Description != null || item.FirstName != null || item.LastName != null || item.TrayPath != null ||
                    item.TrayExpectedSha256 != null || item.TrayMemberEdits != null || item.TrayExcludedSimIds != null)
                    throw new InvalidDataException("자동 저장의 구성원 추가 또는 심 간 관계에 다른 편집이 포함돼 있습니다.");
                if (item.PlayStart != null)
                    return new EditorSaveChange { PlayStart = CopyPlayStart(item.PlayStart) };
                if (item.TrayMember != null)
                    return new EditorSaveChange { TrayMember = CopyTrayMember(item.TrayMember) };
                if (item.SimState != null)
                    return new EditorSaveChange { SimState = CopySimState(item.SimState) };
                if (item.MemberRemoval != null) {
                    if (item.MemberRemoval.HouseholdId == 0 || item.MemberRemoval.SimId == 0)
                        throw new InvalidDataException("자동 저장의 가구 분리 대상이 올바르지 않습니다.");
                    return new EditorSaveChange { MemberRemoval = new SavedMemberRemoval {
                        HouseholdId = item.MemberRemoval.HouseholdId, SimId = item.MemberRemoval.SimId
                    } };
                }
                return item.Social != null ? new EditorSaveChange { Social = CopySocial(item.Social) } :
                    new EditorSaveChange { FamilyRelation = CopyFamilyRelationship(item.FamilyRelation) };
            }
            if (!Enum.IsDefined(typeof(SimRelationEdit), item.RelationEdit) ||
                (item.RelationEdit != SimRelationEdit.None) != item.RelationTargetId.HasValue ||
                (item.RelationTargetId.HasValue && (item.RelationTargetId.Value == 0 || !item.SimId.HasValue || item.RelationTargetId == item.SimId)) ||
                (item.RemoveSkill && (!item.SimId.HasValue || !item.SkillId.HasValue || item.SkillXp.HasValue)))
                throw new InvalidDataException("자동 저장의 가구원 편집이 올바르지 않습니다.");
            return new EditorSaveChange {
                HouseholdId = item.HouseholdId, Funds = item.Funds, ZoneId = item.ZoneId, EvictZoneId = item.EvictZoneId, SimId = item.SimId,
                SkillId = item.SkillId, SkillXp = item.SkillXp, HouseholdName = CheckText(item.HouseholdName),
                Description = CheckText(item.Description), FirstName = CheckText(item.FirstName), LastName = CheckText(item.LastName),
                TrayPath = CheckText(item.TrayPath), TrayExpectedSha256 = CheckText(item.TrayExpectedSha256),
                RemoveSkill = item.RemoveSkill, RelationTargetId = item.RelationTargetId, RelationEdit = item.RelationEdit,
                TrayMemberEdits = CopyMemberEdits(item.TrayMemberEdits)
            };
        }

        private static PlayStartChange CopyPlayStart(PlayStartChange choice)
        {
            if (choice.Clear) {
                if (choice.ZoneId != 0 || choice.HouseholdId != 0 || choice.TrayFile != null || choice.TraySha256 != null)
                    throw new InvalidDataException("자동 저장의 시작 가구 해제에 가구 또는 부지 지정이 포함되어 있습니다.");
                return new PlayStartChange { Clear = true };
            }
            bool validTarget = choice.HouseholdId == 0 ? IsTrayFileName(choice.TrayFile) && IsSha256(choice.TraySha256) :
                choice.TrayFile == null && choice.TraySha256 == null;
            if (choice.ZoneId == 0 || !validTarget)
                throw new InvalidDataException("자동 저장의 시작 가구가 올바르지 않습니다.");
            return new PlayStartChange { HouseholdId = choice.HouseholdId, ZoneId = choice.ZoneId,
                TrayFile = CheckText(choice.TrayFile), TraySha256 = CheckText(choice.TraySha256) };
        }

        private static ulong[] CopyExcludedSims(ulong[] ids)
        {
            if (ids == null || ids.Length == 0) return null;
            if (ids.Length > 8 || ids.Any(id => id == 0) || ids.Distinct().Count() != ids.Length)
                throw new InvalidDataException("예약 가구에서 뺀 심 목록이 올바르지 않습니다.");
            return (ulong[])ids.Clone();
        }

        private static EditorSaveChange[] CopyMemberEdits(EditorSaveChange[] edits)
        {
            if (edits == null || edits.Length == 0) return null;
            if (edits.Length > 1024 || edits.Any(edit => edit == null || edit.Social != null || edit.FamilyRelation != null ||
                edit.TrayMember != null || edit.MemberRemoval != null || edit.SimState != null || edit.PlayStart != null || edit.HouseholdId != 0 ||
                !edit.SimId.HasValue || edit.SimId.Value == 0 || edit.TrayMemberEdits != null || edit.TrayPath != null ||
                edit.TrayExpectedSha256 != null || edit.EvictZoneId.HasValue || edit.ZoneId.HasValue ||
                edit.Funds.HasValue || edit.HouseholdName != null || edit.Description != null ||
                (edit.SkillXp.HasValue && (Single.IsNaN(edit.SkillXp.Value) || Single.IsInfinity(edit.SkillXp.Value)))))
                throw new InvalidDataException("자동 저장의 Tray 가구원 편집이 올바르지 않습니다.");
            return edits.Select(CopyChange).ToArray();
        }

        private static SocialRelationshipChange CopySocial(SocialRelationshipChange relationship)
        {
            var first = CopySocialSim(relationship.First);
            var second = CopySocialSim(relationship.Second);
            var sentiments = CopySocialSentiments(relationship.Sentiments);
            if ((!relationship.Friendship.HasValue && !relationship.Romance.HasValue && !relationship.Dating.HasValue && sentiments == null) ||
                relationship.Friendship < -100 || relationship.Friendship > 100 ||
                relationship.Romance < -100 || relationship.Romance > 100 || SocialSimKey(first) == SocialSimKey(second))
                throw new InvalidDataException("자동 저장의 사회 관계 편집 대상이나 값이 올바르지 않습니다.");
            return new SocialRelationshipChange {
                First = first, Second = second, Friendship = relationship.Friendship,
                Romance = relationship.Romance, Dating = relationship.Dating, Sentiments = sentiments
            };
        }

        private static FamilyRelationshipChange CopyFamilyRelationship(FamilyRelationshipChange relationship)
        {
            var first = CopySocialSim(relationship.First);
            var second = CopySocialSim(relationship.Second);
            if (!Enum.IsDefined(typeof(SimRelationEdit), relationship.Operation) || relationship.Operation == SimRelationEdit.None ||
                SocialSimKey(first) == SocialSimKey(second))
                throw new InvalidDataException("자동 저장의 직접 가족 관계 편집이 올바르지 않습니다.");
            return new FamilyRelationshipChange { First = first, Second = second, Operation = relationship.Operation,
                GroupId = relationship.GroupId, GroupCenter = relationship.GroupCenter == null ? null : CopySocialSim(relationship.GroupCenter),
                Maternal = relationship.Maternal };
        }

        private static TrayMemberAddition CopyTrayMember(TrayMemberAddition addition)
        {
            var copy = new TrayMemberAddition { WorkId = addition.WorkId, RecipientHouseholdId = addition.RecipientHouseholdId,
                DonorSimId = addition.DonorSimId, RecipientTrayFile = CheckText(addition.RecipientTrayFile),
                RecipientTraySha256 = CheckText(addition.RecipientTraySha256), DonorPath = CheckText(addition.DonorPath),
                DonorSha256 = CheckText(addition.DonorSha256), MemberEdits = CopyMemberEdits(addition.MemberEdits) };
            copy.Validate();
            copy.DonorPath = Path.GetFullPath(copy.DonorPath);
            return copy;
        }

        private static SimStateChange CopySimState(SimStateChange change)
        {
            var motives = change.Motives;
            if ((change.ElapsedDays.HasValue && (Single.IsNaN(change.ElapsedDays.Value) || Single.IsInfinity(change.ElapsedDays.Value) ||
                change.ElapsedDays < 0)) ||
                (motives != null && (motives.Length > 6 || motives.Any(item => item == null || item.Id == 0 ||
                    Single.IsNaN(item.Value) || Single.IsInfinity(item.Value) || item.Value < -100 || item.Value > 100) ||
                    motives.Select(item => item.Id).Distinct().Count() != motives.Length)))
                throw new InvalidDataException("자동 저장의 심 상태 값이 올바르지 않습니다.");
            var traits = change.Traits;
            if (traits != null && (traits.Length > MaximumTraitEdits || traits.Any(item => item == null || item.Id == 0) ||
                traits.Select(item => item.Id).Distinct().Count() != traits.Length))
                throw new InvalidDataException("자동 저장의 특성 편집 ID가 올바르지 않습니다.");
            var careers = change.Careers;
            if (careers != null && (careers.Length > MaximumCareerEdits ||
                careers.Any(item => item == null || item.CareerId == 0 || item.TrackId == 0 || item.Level < 1) ||
                careers.Select(item => item.CareerId).Distinct().Count() != careers.Length))
                throw new InvalidDataException("자동 저장의 직업 편집 ID가 올바르지 않습니다.");
            if (change.SchoolGrade.HasValue && (change.SchoolGrade.Value < 1 || change.SchoolGrade.Value > 5 || change.SchoolDroppedOut == true ||
                (change.AgeStage.HasValue && !SimSchoolCatalog.IsStudentAge(change.AgeStage.Value))))
                throw new InvalidDataException("자동 저장의 학교 성적 또는 재학 상태가 올바르지 않습니다.");
            return new SimStateChange { Sim = CopySocialSim(change.Sim), AgeStage = change.AgeStage, OccultType = change.OccultType,
                ElapsedDays = change.ElapsedDays, MoodPresetId = change.MoodPresetId,
                SchoolDroppedOut = change.SchoolDroppedOut,
                SchoolGrade = change.SchoolGrade,
                Motives = motives == null ? null : motives.Select(item => new SimMotiveChange { Id = item.Id, Value = item.Value }).ToArray(),
                Traits = traits == null ? null : traits.Select(item => new SimTraitChange { Id = item.Id, Add = item.Add }).ToArray(),
                Careers = careers == null ? null : careers.Select(item => new SimCareerChange {
                    CareerId = item.CareerId, TrackId = item.TrackId, Level = item.Level, Remove = item.Remove }).ToArray() };
        }

        private static SocialSentimentEdit[] CopySocialSentiments(SocialSentimentEdit[] sentiments)
        {
            if (sentiments == null || sentiments.Length == 0) return null;
            if (sentiments.Length > MaximumSentimentEdits)
                throw new InvalidDataException("자동 저장의 감정 편집 개수를 초과했습니다.");
            var keys = new HashSet<Tuple<ulong, bool>>();
            var edits = new SocialSentimentEdit[sentiments.Length];
            for (int index = 0; index < edits.Length; index++) {
                var edit = sentiments[index];
                if (edit == null || edit.Id == 0 || !keys.Add(Tuple.Create(edit.Id, edit.FromFirst)))
                    throw new InvalidDataException("자동 저장의 감정 편집이 올바르지 않거나 중복됩니다.");
                edits[index] = new SocialSentimentEdit { Id = edit.Id, FromFirst = edit.FromFirst, Add = edit.Add };
            }
            return edits;
        }

        private static SocialSimReference CopySocialSim(SocialSimReference sim)
        {
            if (sim == null || (sim.DraftMemberId == Guid.Empty
                    ? sim.SimId == 0 || (sim.TrayFile != null && !IsTrayFileName(sim.TrayFile))
                    : sim.SimId != 0 || sim.TrayFile != null))
                throw new InvalidDataException("자동 저장의 관계에 유효하지 않은 심이 있습니다.");
            return new SocialSimReference { SimId = sim.SimId, TrayFile = CheckText(sim.TrayFile), DraftMemberId = sim.DraftMemberId };
        }

        private static string SocialSimKey(SocialSimReference sim)
        {
            return sim.DraftMemberId != Guid.Empty ? sim.DraftMemberId.ToString("N") :
                (sim.TrayFile ?? String.Empty).ToUpperInvariant() + "|" + sim.SimId.ToString(CultureInfo.InvariantCulture);
        }

        private static void CheckRelationSim(SocialSimReference sim, HashSet<string> trayFiles, Dictionary<Guid, TrayMemberAddition> additions)
        {
            if (sim.TrayFile != null && !trayFiles.Contains(sim.TrayFile))
                throw new InvalidDataException("자동 저장의 관계에 확인된 가구가 없는 Tray 심이 있습니다.");
            if (sim.DraftMemberId != Guid.Empty && !additions.ContainsKey(sim.DraftMemberId))
                throw new InvalidDataException("자동 저장의 관계에 추가 작업이 없는 심이 있습니다.");
        }

        private static void CheckRelationshipPairs(IEnumerable<Tuple<SocialSimReference, SocialSimReference>> entries, HashSet<string> trayFiles,
            Dictionary<Guid, TrayMemberAddition> additions)
        {
            var pairs = new HashSet<Tuple<string, string>>();
            foreach (var relationship in entries)
            {
                CheckRelationSim(relationship.Item1, trayFiles, additions);
                CheckRelationSim(relationship.Item2, trayFiles, additions);
                string first = SocialSimKey(relationship.Item1), second = SocialSimKey(relationship.Item2);
                var pair = String.CompareOrdinal(first, second) < 0 ? Tuple.Create(first, second) : Tuple.Create(second, first);
                if (!pairs.Add(pair)) throw new InvalidDataException("자동 저장에 같은 두 심의 관계 편집이 중복돼 있습니다.");
            }
        }
    }

    internal sealed class DraftRecoveryCheckpoint
    {
        internal DraftRecoveryCheckpoint(DraftRecoveryState state, string generation, DateTime createdUtc, string snapshotPath)
        {
            State = state;
            Generation = generation;
            CreatedUtc = createdUtc;
            SnapshotPath = snapshotPath;
        }

        internal DraftRecoveryState State { get; private set; }
        internal string Generation { get; private set; }
        internal DateTime CreatedUtc { get; private set; }
        internal string SnapshotPath { get; private set; }
    }
}
