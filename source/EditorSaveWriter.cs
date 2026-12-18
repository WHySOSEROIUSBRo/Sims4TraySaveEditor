using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SimsTrayPlanner
{
    internal enum SimRelationEdit {
        None, AddSpouse, RemoveSpouse, AddParent, RemoveParent,
        AddGrandparent, RemoveGrandparent, AddParentSibling, RemoveParentSibling,
        AddParentSiblingSpouse, RemoveParentSiblingSpouse, AddCousin, RemoveCousin,
        AddSibling, RemoveSibling, AddStepSibling, RemoveStepSibling,
        AddAdoptedChild, RemoveAdoptedChild, AddAdoptedSibling, RemoveAdoptedSibling
    }

    internal sealed class EditorSaveChange
    {
        public ulong HouseholdId;
        public ulong? Funds, ZoneId, SimId, SkillId, EvictZoneId, RelationTargetId;
        public float? SkillXp;
        public bool RemoveSkill;
        public SimRelationEdit RelationEdit;
        public string HouseholdName, Description, FirstName, LastName;
        public string TrayPath, TrayExpectedSha256;
        public EditorSaveChange[] TrayMemberEdits;
        public ulong[] TrayExcludedSimIds;
        public TrayMemberAddition TrayMember;
        public SavedMemberRemoval MemberRemoval;
        public SocialRelationshipChange Social;
        public FamilyRelationshipChange FamilyRelation;
        public SimStateChange SimState;
        public PlayStartChange PlayStart;

        // An editor-only amount for a Tray household that has yet to receive a lot.
        internal bool IsUnplacedTrayFunds {
            get {
                return HouseholdId == 0 && TrayPath != null && TrayExpectedSha256 != null && !ZoneId.HasValue && Funds.HasValue;
            }
        }
    }

    internal static partial class EditorSaveWriter
    {
        internal const string SupportedBuild = "1.129.39.1030";
        private const ulong StandardResidentialVenue = 28614;
        internal static bool TryGetSkillLimit(ulong skillId, out float maxXp)
        {
            int currentLevel, maximumLevel;
            maxXp = 0;
            return SkillCatalog.TryGetLevel(skillId, 0, out currentLevel, out maximumLevel) &&
                SkillCatalog.TryGetLevelStart(skillId, maximumLevel, out maxXp);
        }

        internal static string Fingerprint(string source) { return SlotCopy.Fingerprint(source); }

        internal static void Write(string source, string target, uint nextSlot, string expectedSourceSha256,
            IEnumerable<EditorSaveChange> requested)
        {
            WriteCore(source, target, nextSlot, expectedSourceSha256, requested, null);
        }

        internal static SavedTrayLinks WriteWithTrayLinks(string source, string target, uint nextSlot, string expectedSourceSha256,
            IEnumerable<EditorSaveChange> requested)
        {
            var links = new SavedTrayLinks();
            WriteCore(source, target, nextSlot, expectedSourceSha256, requested, links);
            return links;
        }

        private static void WriteCore(string source, string target, uint nextSlot, string expectedSourceSha256,
            IEnumerable<EditorSaveChange> requested, SavedTrayLinks links)
        {
            EditorSaveChange[] changes = CheckRequests(expectedSourceSha256, requested);
            if (changes.Length == 0)
            {
                SlotCopy.Write(source, target, nextSlot, expectedSourceSha256, null);
                return;
            }
            SlotCopy.Write(source, target, nextSlot, expectedSourceSha256, raw => Apply(raw, changes, links));
        }

        internal static void Validate(string source, string expectedSourceSha256, IEnumerable<EditorSaveChange> requested)
        {
            EditorSaveChange[] changes = CheckRequests(expectedSourceSha256, requested);
            SlotCopy.Read(source, expectedSourceSha256, raw => {
                if (changes.Length != 0) SlotCopy.ValidateDataLength(Apply(raw, changes));
            });
        }

        internal static HashSet<ulong> GetEditableSimNames(string source, string expectedSourceSha256)
        {
            CheckFingerprint(expectedSourceSha256);
            var result = new HashSet<ulong>();
            SlotCopy.Read(source, expectedSourceSha256, raw => {
                var records = new SaveRecords(raw);
                if (records.Account.Text(10) != SupportedBuild) return;
                foreach (var entry in records.Sims)
                {
                    var sim = entry.Value;
                    EditorSaveMessage family;
                    if (records.Families.TryGetValue(sim.Number(4, 1), out family) && family.Number(26, 0) == 0 &&
                        family.Number(35, 0) == 0 && CanRenameSim(records, sim, entry.Key)) result.Add(entry.Key);
                }
            });
            return result;
        }

        private static EditorSaveChange[] CheckRequests(string expectedSourceSha256, IEnumerable<EditorSaveChange> requested)
        {
            CheckFingerprint(expectedSourceSha256);
            if (requested == null) throw new ArgumentNullException("requested");
            EditorSaveChange[] changes = requested.ToArray();
            foreach (EditorSaveChange change in changes) ValidateRequest(change);
            if (changes.Count(change => change.PlayStart != null) > 1)
                throw PlayStartProblem("시작 가구는 한 곳만 지정할 수 있습니다.", "Choose only one starting household.");
            return changes;
        }

        private static void CheckFingerprint(string expectedSourceSha256)
        {
            if (String.IsNullOrEmpty(expectedSourceSha256) || !Regex.IsMatch(expectedSourceSha256, "\\A[0-9a-fA-F]{64}\\z"))
                throw new InvalidDataException("기준 세이브의 SHA-256이 필요합니다.");
        }

        private static void ValidateRequest(EditorSaveChange change)
        {
            if (change == null) throw new InvalidDataException("저장할 변경 기록이 없습니다.");
            if (change.PlayStart != null) {
                ValidatePlayStartRequest(change);
                return;
            }
            if (change.SimState != null) {
                ValidateSimStateRequest(change);
                return;
            }
            if (change.TrayExcludedSimIds != null && (String.IsNullOrWhiteSpace(change.TrayPath) ||
                change.TrayExcludedSimIds.Length > 8 || change.TrayExcludedSimIds.Contains(0UL) ||
                change.TrayExcludedSimIds.Distinct().Count() != change.TrayExcludedSimIds.Length))
                throw new InvalidDataException(EditorLocale.Text("Tray 입주 예약에서 제외할 심 ID를 확인할 수 없습니다.",
                    "The Sim IDs to exclude from the Tray move-in could not be verified."));
            if (change.MemberRemoval != null)
            {
                ValidateMemberRemoval(change);
                return;
            }
            if (change.TrayMember != null)
            {
                ValidateTrayMemberAddition(change);
                return;
            }
            if (change.Social != null || change.FamilyRelation != null)
            {
                if ((change.Social != null && change.FamilyRelation != null) ||
                    change.HouseholdId != 0 || change.ZoneId.HasValue || change.EvictZoneId.HasValue || change.Funds.HasValue ||
                    change.SimId.HasValue || HasMemberChange(change) || change.HouseholdName != null || change.Description != null ||
                    change.TrayPath != null || change.TrayExpectedSha256 != null || change.TrayMemberEdits != null)
                    throw new InvalidDataException("심 간 관계는 별도의 변경 기록으로 추가해 주세요.");
                if (change.Social != null) ValidateSocialRequest(change.Social);
                else ValidateFamilyRelationship(change.FamilyRelation);
                return;
            }
            if (change.EvictZoneId.HasValue)
            {
                if (change.EvictZoneId.Value == 0 || change.HouseholdId == 0 || change.ZoneId.HasValue || change.Funds.HasValue ||
                    change.SimId.HasValue || change.SkillId.HasValue || change.SkillXp.HasValue || change.HouseholdName != null ||
                    change.Description != null || change.FirstName != null || change.LastName != null ||
                    change.TrayPath != null || change.TrayExpectedSha256 != null || change.RemoveSkill ||
                    change.RelationEdit != SimRelationEdit.None || change.RelationTargetId.HasValue || change.TrayMemberEdits != null)
                    throw new InvalidDataException("퇴거에는 현재 거주 가구와 부지 ID가 필요합니다. 다른 편집은 별도의 요청으로 추가해 주세요.");
                return;
            }
            if (change.TrayPath != null || change.TrayExpectedSha256 != null)
            {
                if (String.IsNullOrWhiteSpace(change.TrayPath) || change.HouseholdId != 0 ||
                    !change.ZoneId.HasValue || change.ZoneId.Value == 0 || change.SimId.HasValue ||
                    change.SkillId.HasValue || change.SkillXp.HasValue || change.FirstName != null || change.LastName != null ||
                    change.RemoveSkill || change.RelationEdit != SimRelationEdit.None || change.RelationTargetId.HasValue)
                    throw new InvalidDataException("신규 Tray 등록에는 가족 파일과 비어 있는 주거 부지가 필요합니다.");
                CheckFingerprint(change.TrayExpectedSha256);
                ValidateText(change.HouseholdName, false);
                ValidateText(change.Description, true);
                if (change.TrayMemberEdits != null)
                {
                    if (change.TrayMemberEdits.Length > 2048) throw new InvalidDataException("Tray 심 편집이 너무 많습니다.");
                    foreach (var member in change.TrayMemberEdits) ValidateMemberRequest(member, true);
                }
                return;
            }
            if (change.HouseholdId == 0 || change.TrayMemberEdits != null)
                throw new InvalidDataException("기존 가구 ID가 필요합니다.");
            bool editSim = HasMemberChange(change);
            if (editSim != change.SimId.HasValue || change.ZoneId == 0)
                throw new InvalidDataException("심 또는 부지 ID가 올바르지 않습니다.");
            if (editSim) ValidateMemberRequest(change, false);
            if (!editSim && !change.Funds.HasValue && !change.ZoneId.HasValue &&
                change.HouseholdName == null && change.Description == null)
                throw new InvalidDataException("변경할 가구 또는 심 정보가 없습니다.");
            ValidateText(change.HouseholdName, false);
            ValidateText(change.Description, true);
        }

        private static void ValidateText(string value, bool mayBeBlank)
        {
            if (value == null) return;
            if ((!mayBeBlank && String.IsNullOrWhiteSpace(value)) || value.IndexOf('\0') >= 0 ||
                new UTF8Encoding(false, true).GetByteCount(value) > 32768)
                throw new InvalidDataException("이름 또는 설명의 내용이 저장 가능한 범위를 벗어났습니다.");
        }

        private static byte[] Apply(byte[] data, EditorSaveChange[] changes, SavedTrayLinks links = null)
        {
            var before = new SaveRecords(data);
            if (before.Account.Text(10) != SupportedBuild)
                throw new InvalidDataException("이 세이브의 게임 버전에서 쓰기 동작을 검증하지 않았습니다.");
            if (changes.Any(change => change.FamilyRelation != null || change.RelationEdit != SimRelationEdit.None ||
                change.TrayPath != null || change.TrayMember != null || change.MemberRemoval != null || change.PlayStart != null))
                BootstrapPreliveFamilyTree(before);
            var touched = new HashSet<Tuple<string, ulong, ulong>>();
            var moves = new List<MoveRecord>();
            var registrations = new List<TrayImport>();
            PlayStartChange playStart = changes.Select(change => change.PlayStart).FirstOrDefault(request => request != null);
            TrayImport playStartImport = null;
            var memberEdits = new List<EditorSaveChange>();
            var addedMembers = new Dictionary<Guid, ulong>();
            var requestedAdditions = changes.Where(change => change.TrayMember != null).Select(change => change.TrayMember).ToArray();
            var recipientTrayFiles = new HashSet<string>(requestedAdditions.Select(edit => edit.RecipientTrayFile)
                .Where(file => file != null), StringComparer.OrdinalIgnoreCase);
            var recipientTrays = new Dictionary<string, TrayMemberRecipient>(StringComparer.OrdinalIgnoreCase);
            var reserved = new HashSet<ulong>(before.Families.Keys.Concat(before.Sims.Keys).Concat(before.Zones.Keys));
            var evictions = new List<EvictionRecord>();
            var socialRequests = changes.Where(change => change.Social != null).Select(change => change.Social).ToArray();
            var familyRequests = changes.Where(change => change.FamilyRelation != null).Select(change => change.FamilyRelation).ToArray();
            var stateRequests = changes.Where(change => change.SimState != null).Select(change => change.SimState).ToArray();
            var referencedTrayFiles = new HashSet<string>(socialRequests.SelectMany(edit => new[] { edit.First.TrayFile, edit.Second.TrayFile })
                .Concat(familyRequests.SelectMany(edit => new[] { edit.First.TrayFile, edit.Second.TrayFile,
                    edit.GroupCenter == null ? null : edit.GroupCenter.TrayFile }))
                .Concat(stateRequests.Select(edit => edit.Sim.TrayFile))
                .Where(file => file != null), StringComparer.OrdinalIgnoreCase);
            var relationshipImports = new Dictionary<string, TrayImport>(StringComparer.OrdinalIgnoreCase);
            foreach (EditorSaveChange edit in changes.Where(change => change.EvictZoneId.HasValue))
            {
                ulong zone = edit.EvictZoneId.Value;
                Reserve(touched, "퇴거 부지", zone);
                Reserve(touched, "가구 주소", edit.HouseholdId);
                evictions.Add(EvictFamily(before, edit.HouseholdId, zone));
            }
            foreach (EditorSaveChange edit in changes)
            {
                if (edit.EvictZoneId.HasValue || edit.Social != null || edit.FamilyRelation != null || edit.TrayMember != null ||
                    edit.MemberRemoval != null || edit.SimState != null || edit.PlayStart != null) continue;
                if (edit.TrayPath != null)
                {
                    ulong zone = edit.ZoneId.Value;
                    Reserve(touched, "목적지", zone);
                    string trayFile = Path.GetFileName(edit.TrayPath);
                    var donorMembers = requestedAdditions.Where(addition =>
                        String.Equals(addition.RecipientTrayFile, trayFile, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(addition.RecipientTraySha256, edit.TrayExpectedSha256, StringComparison.OrdinalIgnoreCase)).ToArray();
                    TrayImport imported = TrayImport.Create(edit, data, before.Account.Number(1, 1, true), reserved,
                        donorMembers.Length == 0 ? null : donorMembers);
                    before.Families.Add(imported.HouseholdId, imported.Household);
                    foreach (var row in imported.Sims) before.Sims.Add(row.Key, row.Value);
                    moves.Add(MoveFamily(before, imported.Household, imported.HouseholdId, zone));
                    imported.Append(before.Root);
                    if (playStart != null && playStart.MatchesTray(zone, trayFile, edit.TrayExpectedSha256))
                        playStartImport = imported;
                    bool referenced = referencedTrayFiles.Contains(trayFile);
                    if (recipientTrayFiles.Contains(trayFile))
                    {
                        if (recipientTrays.ContainsKey(trayFile))
                            throw new InvalidDataException("같은 Tray 파일을 가리키는 입주 예약이 둘 이상 있습니다.");
                        recipientTrays.Add(trayFile, new TrayMemberRecipient { Import = imported, Fingerprint = edit.TrayExpectedSha256 });
                    }
                    if (referenced)
                    {
                        if (relationshipImports.ContainsKey(trayFile))
                            throw new InvalidDataException("같은 Tray 파일을 가리키는 입주 예약이 둘 이상 있습니다.");
                        relationshipImports.Add(trayFile, imported);
                    }
                    if (referenced || imported.RosterAnchor != null || (edit.TrayMemberEdits != null && edit.TrayMemberEdits.Length != 0))
                        foreach (var row in before.Root.Messages(6).Where(row => imported.Sims.ContainsKey(row.Number(1, 1))))
                            before.Sims[row.Number(1, 1)] = row;
                    if (edit.TrayMemberEdits != null)
                        foreach (var member in edit.TrayMemberEdits)
                            memberEdits.Add(RemapTrayMemberEdit(member, imported));
                    registrations.Add(imported);
                    if (links != null) links.AddHousehold(Path.GetFullPath(edit.TrayPath), edit.TrayExpectedSha256, imported.HouseholdId, imported.SimIdMap);
                    continue;
                }
                EditorSaveMessage family = Find(before.Families, edit.HouseholdId, "가구");
                if (family.Number(26, 0) != 0 || family.Number(35, 0) != 0)
                    throw new InvalidDataException("숨김 또는 종속 가구의 기록은 편집할 수 없습니다.");
                if (edit.Funds.HasValue)
                {
                    Reserve(touched, "자금", edit.HouseholdId);
                    family.SetNumber(5, 0, edit.Funds.Value);
                }
                if (edit.Description != null)
                {
                    Reserve(touched, "소개", edit.HouseholdId);
                    family.SetText(18, edit.Description);
                }
                if (edit.HouseholdName != null)
                {
                    Reserve(touched, "가구 이름", edit.HouseholdId);
                    RenameFamily(before, family, edit);
                }
                if (edit.ZoneId.HasValue)
                {
                    Reserve(touched, "가구 주소", edit.HouseholdId);
                    Reserve(touched, "목적지", edit.ZoneId.Value);
                    moves.Add(MoveFamily(before, family, edit.HouseholdId, edit.ZoneId.Value));
                }
                if (edit.SimId.HasValue) memberEdits.Add(edit);
            }
            var splits = SplitSavedMembers(before, data, reserved, changes.Where(change => change.MemberRemoval != null)
                .Select(change => change.MemberRemoval), evictions, moves);
            var addedMemberVerification = AddTrayMembers(before, data, requestedAdditions, recipientTrays, reserved, addedMembers);
            var renamedOrTrainedDonors = new HashSet<ulong>();
            foreach (var addition in requestedAdditions.Where(item => item.MemberEdits != null && item.MemberEdits.Length != 0)) {
                ulong id = addedMembers[addition.WorkId], household = before.Sims[id].Number(4, 1);
                renamedOrTrainedDonors.Add(id);
                foreach (var source in addition.MemberEdits) {
                    var edit = DraftRecoveryState.CopyChange(source);
                    edit.HouseholdId = household;
                    edit.SimId = id;
                    memberEdits.Add(edit);
                }
            }
            ApplyMemberEdits(before, memberEdits, touched);
            foreach (var import in registrations)
            {
                var affected = new HashSet<ulong>(memberEdits.Where(edit => edit.HouseholdId == import.HouseholdId)
                    .SelectMany(edit => edit.RelationTargetId.HasValue ? new[] { edit.SimId.Value, edit.RelationTargetId.Value } : new[] { edit.SimId.Value })
                    .Where(id => import.Sims.ContainsKey(id) && (import.RosterAnchor == null || import.RosterAnchor.Id != id)));
                if (affected.Count != 0) import.CaptureAppliedEdits(before.Root, before.Sims, affected);
            }
            foreach (var member in addedMemberVerification.SelectMany(group => group.Members).Where(member => renamedOrTrainedDonors.Contains(member.Id)))
                member.CaptureNameAndSkillEdits(before.Root, before.Sims[member.Id]);
            var states = ApplySimStates(before, stateRequests, relationshipImports, addedMembers, touched);
            var stateById = stateRequests.ToDictionary(edit => ResolveSocialSim(edit.Sim, relationshipImports, addedMembers));
            foreach (var import in registrations) import.CaptureAppliedStates(before.Sims, stateById);
            foreach (var member in addedMemberVerification.SelectMany(group => group.Members).Where(member => stateById.ContainsKey(member.Id)))
                member.CaptureAppliedState(before.Sims[member.Id], stateById[member.Id]);
            var familyEdits = ApplyFamilyRelationships(before, familyRequests, relationshipImports, touched, addedMembers, data, reserved);
            var socialEdits = ApplySocialRelationships(before, socialRequests, relationshipImports, touched, addedMembers);
            var start = ApplyPlayStart(before, playStart, playStartImport);
            if (start != null && !start.Cleared)
                foreach (var group in addedMemberVerification.Where(group => group.HouseholdId == start.Household))
                {
                    var expected = EditorSaveMessage.Parse(group.Household);
                    SetPlayStartHousehold(expected, start);
                    group.Household = expected.Serialize();
                }
            byte[] result = before.Root.Serialize();
            Verify(result, changes, memberEdits, moves, registrations, evictions, familyEdits, socialEdits, addedMemberVerification, splits, states, start);
            if (links != null && (links.Households.Count != 0 || requestedAdditions.Length != 0))
            {
                links.AccountId = before.Account.Number(1, 1, true);
                foreach (var addition in requestedAdditions)
                {
                    ulong simId = addedMembers[addition.WorkId];
                    links.AddMember(addition, before.Sims[simId].Number(4, 1, true), simId);
                }
            }
            return result;
        }

        private static void RenameFamily(SaveRecords records, EditorSaveMessage family, EditorSaveChange edit)
        {
            string prior = family.Text(3);
            var matches = records.Sims.Values.Where(row => row.Number(4, 1) == edit.HouseholdId).ToList();
            foreach (EditorSaveMessage row in matches) RenameMirror(row, 22, prior, edit.HouseholdName);
            foreach (EditorSaveMessage owner in records.AccountPairs().Where(row => row.Number(3, 0) == edit.HouseholdId))
                RenameMirror(owner, 4, prior, edit.HouseholdName);
            family.SetText(3, edit.HouseholdName);
        }

        private static void RenameMirror(EditorSaveMessage row, int field, string before, string after)
        {
            string mirror = row.Text(field);
            if (String.IsNullOrEmpty(mirror)) return;
            if (!String.Equals(mirror, before, StringComparison.Ordinal))
                throw new InvalidDataException("가구 이름의 보조 기록이 원래 이름과 일치하지 않습니다.");
            row.SetText(field, after);
        }

        private static MoveRecord MoveFamily(SaveRecords records, EditorSaveMessage family, ulong familyId, ulong zoneId)
        {
            EditorSaveMessage zone = Find(records.Zones, zoneId, "부지");
            LotLink link = records.GetLot(zoneId, zone);
            EditorSaveMessage lot = link.Lot;
            ulong world = zone.Number(3, 0, true);
            string lotName = zone.Text(2);
            string existingLotName = lot.Text(3);
            if (!IsSupportedResidentialSite(records, zone, lot) || !IsResidentialZoneReady(zone, lot) ||
                String.IsNullOrWhiteSpace(lotName) || (!String.IsNullOrEmpty(existingLotName) && existingLotName != lotName))
                throw new InvalidDataException("주소와 세대 구조가 확인된 빈 주거 부지만 입주에 사용할 수 있습니다. 진행 중인 부지와 특수 임대 부지는 지원하지 않습니다.");
            if (zone.Number(6, 1) != 0 || lot.Messages(4).Any() || records.Families.Values.Any(row => row.Number(4, 1) == zoneId))
                throw new InvalidDataException("부지의 주소·점유·소유 기록이 모두 비어 있어야 합니다.");
            EditorSaveMessage owned = family.Message(12);
            if (family.Number(4, 1) != 0 || (owned != null && owned.FixedIds(1).Count != 0) ||
                records.Zones.Values.Any(row => row.Number(6, 1) == familyId) ||
                records.Lots.SelectMany(row => row.Lot.Messages(4)).Any(row => row.Number(3, 0) == familyId))
                throw new InvalidDataException("소유 또는 주소가 확인된 가구의 이사는 현재 쓰기 범위 밖입니다.");
            ulong account = records.Account.Number(1, 1, true);
            byte[] persona = records.Account.Bytes(2, true);
            if (account == 0 || persona.Length == 0 || family.Number(1, 1) != account || zone.Number(7, 1) != account)
                throw new InvalidDataException("가구와 부지의 계정 소유 기록이 기준 세이브와 일치하지 않습니다.");
            List<ulong> members = VerifiedHouseholdMembers(records, family, familyId);
            if (records.HasTravelConflict(familyId, zoneId, members))
                throw new InvalidDataException("여행 그룹에 가구, 심 또는 부지가 연결되어 있습니다.");

            family.SetNumber(4, 1, zoneId);
            family.SetNumber(28, 0, 1); // Mirrors the game-written Dusty Turf fixture.
            zone.SetNumber(6, 1, familyId);
            if (String.IsNullOrEmpty(existingLotName)) lot.SetText(3, lotName);
            var owner = EditorSaveMessage.Parse(new byte[0]);
            owner.SetNumber(1, 1, account);
            owner.SetBytes(2, persona);
            owner.SetNumber(3, 0, familyId);
            lot.AppendMessage(4, owner);
            foreach (ulong memberId in members)
            {
                EditorSaveMessage sim = records.Sims[memberId];
                ulong revision = sim.Number(31, 0);
                if (revision >= UInt32.MaxValue) throw new InvalidDataException("심의 저장 리비전이 허용 범위를 벗어났습니다.");
                sim.SetNumber(2, 1, zoneId);
                sim.SetNumber(3, 0, world);
                sim.SetNumber(31, 0, revision + 1);
                EditorSaveMessage gameplay = sim.Message(47);
                if (gameplay != null) gameplay.RemoveMessage(1);
            }
            return new MoveRecord {
                Household = familyId, Zone = zoneId, World = world, Members = members,
                ZoneState = zone.WithoutFields(6).Serialize(), LotState = lot.WithoutFields(4).Serialize()
            };
        }

        private static void Verify(byte[] bytes, IEnumerable<EditorSaveChange> changes, IEnumerable<EditorSaveChange> memberEdits, IEnumerable<MoveRecord> moves,
            IEnumerable<TrayImport> registrations, IEnumerable<EvictionRecord> evictions, IEnumerable<FamilyRelationshipSnapshot> familyEdits,
            IEnumerable<AppliedSocialRelationship> socialEdits, IEnumerable<AddedMemberVerification> addedMembers,
            IEnumerable<SavedMemberSplit> splits, IEnumerable<AppliedSimState> states, AppliedPlayStart start)
        {
            var results = new SaveRecords(bytes);
            foreach (EditorSaveChange edit in changes)
            {
                if (edit.TrayPath != null || edit.Social != null || edit.FamilyRelation != null || edit.TrayMember != null ||
                    edit.MemberRemoval != null || edit.SimState != null || edit.PlayStart != null) continue;
                EditorSaveMessage family = results.Families[edit.HouseholdId];
                if ((edit.Funds.HasValue && family.Number(5, 0, true) != edit.Funds.Value) ||
                    (edit.HouseholdName != null && family.Text(3) != edit.HouseholdName) ||
                    (edit.Description != null && family.Text(18) != edit.Description))
                    throw new InvalidDataException("가구 변경을 다시 읽은 값이 일치하지 않습니다.");
            }
            VerifyMemberEdits(results, memberEdits);
            VerifySimStates(results, states);
            VerifyPlayStart(results, start);
            foreach (var family in familyEdits) {
                if (SpecialFamilyLinks.IsSpecial(family.Operation)) VerifySpecialFamilyRelationship(results, family);
                else VerifyRelationship(results, family.FirstId, family.SecondId, family.Operation);
            }
            foreach (var social in socialEdits) VerifySocialRelationship(results, social);
            foreach (MoveRecord move in moves)
            {
                EditorSaveMessage zone = results.Zones[move.Zone];
                EditorSaveMessage lot = results.GetLot(move.Zone, zone).Lot;
                EditorSaveMessage owner = lot.Messages(4).Single();
                if (results.Families[move.Household].Number(4, 1) != move.Zone || zone.Number(6, 1) != move.Household ||
                    owner.Number(3, 0) != move.Household ||
                    !zone.WithoutFields(6).Serialize().SequenceEqual(move.ZoneState) ||
                    !lot.WithoutFields(4).Serialize().SequenceEqual(move.LotState) ||
                    results.Families.Values.Count(family => family.Number(4, 1) == move.Zone) != 1)
                    throw new InvalidDataException("가구·부지·소유 기록을 다시 읽은 결과가 일치하지 않습니다.");
                foreach (ulong member in move.Members)
                {
                    EditorSaveMessage sim = results.Sims[member];
                    EditorSaveMessage gameplay = sim.Message(47);
                    if (sim.Number(2, 1) != move.Zone || sim.Number(3, 0) != move.World ||
                        (gameplay != null && gameplay.Message(1) != null))
                        throw new InvalidDataException("입주한 심의 위치를 다시 읽은 결과가 일치하지 않습니다.");
                }
            }
            foreach (TrayImport import in registrations)
                import.Verify(results.Root, results.Families, results.Sims);
            VerifyTrayMembers(results, addedMembers, familyEdits, socialEdits);
            VerifySavedMemberSplits(results, splits);
            var replacements = new HashSet<ulong>(moves.Select(move => move.Zone));
            foreach (EvictionRecord eviction in evictions) VerifyEviction(results, eviction, replacements.Contains(eviction.Zone));
        }

        private static EditorSaveMessage Find(Dictionary<ulong, EditorSaveMessage> index, ulong key, string label)
        {
            EditorSaveMessage row;
            if (!index.TryGetValue(key, out row)) throw new InvalidDataException(label + " ID를 기준 세이브에서 찾을 수 없습니다.");
            return row;
        }

        private static void Reserve(HashSet<Tuple<string, ulong, ulong>> touched, string field, ulong id, ulong key = 0)
        {
            if (!touched.Add(Tuple.Create(field, id, key))) throw new InvalidDataException(field + " 변경이 같은 대상에 중복됩니다.");
        }

        private sealed class MoveRecord
        {
            public ulong Household, Zone, World;
            public List<ulong> Members;
            public byte[] ZoneState, LotState;
        }

        private sealed class LotLink
        {
            public ulong District;
            public EditorSaveMessage Lot;
        }

        private sealed class SaveRecords
        {
            public readonly EditorSaveMessage Root, Account;
            public readonly Dictionary<ulong, EditorSaveMessage> Families, Zones, Sims;
            public readonly HashSet<ulong> NewlyConvertedGhosts = new HashSet<ulong>();
            public readonly List<LotLink> Lots;
            private readonly List<EditorSaveMessage> districts;

            public SaveRecords(byte[] data)
            {
                Root = EditorSaveMessage.Parse(data);
                Account = Root.Message(3, true);
                Families = Index(Root.Messages(5), 2, false);
                Sims = Index(Root.Messages(6), 1, false);
                Zones = Index(Root.Messages(7), 1, true);
                districts = Root.Messages(4).ToList();
                Lots = districts.SelectMany(district => district.Messages(5).Select(lot => new LotLink {
                    Lot = lot, District = district.Number(1, 1, true)
                })).ToList();
            }

            public LotLink GetLot(ulong zoneId, EditorSaveMessage zone)
            {
                var matches = Lots.Where(row => row.Lot.Number(2, 1) == zoneId).ToList();
                if (matches.Count != 1 || matches[0].District == 0 || matches[0].District != zone.Number(10, 1))
                    throw new InvalidDataException("부지와 동네의 소유 레코드 연결을 확인할 수 없습니다.");
                return matches[0];
            }

            public IEnumerable<EditorSaveMessage> AccountPairs()
            {
                return Lots.SelectMany(row => row.Lot.Messages(4))
                    .Concat(districts.SelectMany(row => row.Messages(7).Concat(row.Messages(8))));
            }

            public bool HasTravelConflict(ulong familyId, ulong zoneId, IEnumerable<ulong> members)
            {
                var memberIds = new HashSet<ulong>(members);
                foreach (EditorSaveMessage group in Root.Messages(9))
                {
                    if (group.Number(3, 1) == zoneId || memberIds.Contains(group.Number(11, 0))) return true;
                    if (group.Messages(2).Any(row => row.Number(1, 1) == familyId || row.FixedIds(2).Any(memberIds.Contains)))
                        return true;
                }
                return false;
            }

            private static Dictionary<ulong, EditorSaveMessage> Index(IEnumerable<EditorSaveMessage> rows, int number, bool skipZero)
            {
                var result = new Dictionary<ulong, EditorSaveMessage>();
                foreach (EditorSaveMessage row in rows)
                {
                    ulong id = row.Number(number, 1);
                    if (id == 0 && skipZero) continue;
                    if (id == 0 || result.ContainsKey(id)) throw new InvalidDataException("기준 세이브 ID가 비어 있거나 중복됩니다.");
                    result.Add(id, row);
                }
                return result;
            }
        }
    }
}
