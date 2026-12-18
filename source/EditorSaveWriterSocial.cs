using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SocialSimReference
    {
        public ulong SimId;
        public string TrayFile;
        public Guid DraftMemberId;
    }

    internal sealed class SocialRelationshipChange
    {
        public SocialSimReference First, Second;
        public int? Friendship, Romance;
        public bool? Dating;
        public SocialSentimentEdit[] Sentiments;
    }

    internal sealed class SocialSentimentEdit
    {
        public ulong Id;
        public bool FromFirst, Add;
    }

    internal sealed class SocialRelationshipSnapshot
    {
        public ulong FirstId, SecondId;
        public float? Friendship, Romance;
        public bool IsDating;
        public ulong[] FirstSentiments, SecondSentiments;
    }

    internal static partial class EditorSaveWriter
    {
        // Track, computed status and steady partner bits from the installed game's tuning.
        private const ulong FriendshipTrack = 16650, RomanceTrack = 16651;
        private const ulong SteadyBit = 15825, EngagedBit = 15816, HaveBeenRomanticBit = 98756;
        private static readonly ulong[] FriendshipBands = { 15796, 15802, 15792, 15797, 15798, 15799, 15800, 15809 };
        private static readonly ulong[] RomanceBands = { 15810, 15826, 15828, 15829, 15830, 15832, 15833, 15834, 15835, 15836, 15837,
            15838, 15839, 15840, 15841, 15842, 15843, 77585, 77633, 77634, 77647, 77648 };

        // Rows follow friendship thresholds 60, 35, -20 and -70. Columns follow
        // romance thresholds 75, 50, 25, 10, -10 and -50. Repeated cells span a wider interval.
        private static readonly ulong[,] RomanceLabels = {
            { 15839, 15837, 15829, 15838, 77634, 15834, 15836 },
            { 15840, 15840, 15829, 15838, 77633, 15826, 15843 },
            { 15837, 15829, 15829, 15838, 77585, 15833, 15835 },
            { 15832, 15832, 15832, 15832, 77647, 15828, 15841 },
            { 15830, 15830, 15832, 15832, 77648, 15841, 15842 }
        };

        private sealed class AppliedSocialRelationship
        {
            public ulong FirstId, SecondId;
            public SocialRelationshipChange Requested;
            public ulong? FriendshipBit, RomanceBit;
        }

        internal static IReadOnlyList<SocialRelationshipSnapshot> ReadSocialRelationships(string source, string sha)
        {
            CheckFingerprint(sha);
            var relations = new List<SocialRelationshipSnapshot>();
            SlotCopy.Read(source, sha, bytes => {
                var root = EditorSaveMessage.Parse(bytes);
                var service = OptionalChild(OptionalChild(root.Message(2), 8), 13);
                if (service == null) return;
                foreach (var pair in service.Messages(1))
                {
                    try
                    {
                        ulong first = pair.Number(1, 0), second = pair.Number(2, 0);
                        var shared = pair.Message(3);
                        if (first == 0 || second == 0 || first == second) continue;
                        float? friendship = ReadSocialTrack(shared, FriendshipTrack);
                        float? romance = ReadSocialTrack(shared, RomanceTrack);
                        bool dating = HasRelationBit(pair, 3, SteadyBit);
                        var firstSentiments = ReadSentimentIds(OptionalChild(pair, 4));
                        var secondSentiments = ReadSentimentIds(OptionalChild(pair, 5));
                        if (friendship.HasValue || romance.HasValue || dating || firstSentiments.Length != 0 || secondSentiments.Length != 0)
                            relations.Add(new SocialRelationshipSnapshot { FirstId = first, SecondId = second,
                                Friendship = friendship, Romance = romance, IsDating = dating,
                                FirstSentiments = firstSentiments, SecondSentiments = secondSentiments });
                    }
                    catch (InvalidDataException) { }
                }
            });
            return relations;
        }

        private static void ValidateSocialRequest(SocialRelationshipChange request)
        {
            ValidateSocialEndpoint(request.First);
            ValidateSocialEndpoint(request.Second);
            if (SocialPairs.IsSameSim(request.First, request.Second))
                throw new InvalidDataException("관계 상대는 다른 심이어야 합니다.");
            bool hasSentiments = request.Sentiments != null && request.Sentiments.Length != 0;
            if ((!request.Friendship.HasValue && !request.Romance.HasValue && !request.Dating.HasValue && !hasSentiments) ||
                request.Friendship < -100 || request.Friendship > 100 || request.Romance < -100 || request.Romance > 100)
                throw new InvalidDataException("사교 관계 변경을 지정하고 우정·로맨스는 -100에서 100 사이로 입력해 주세요.");
            if (hasSentiments) ValidateSentimentEdits(request.Sentiments);
        }

        private static void ValidateSocialEndpoint(SocialSimReference endpoint)
        {
            if (endpoint != null && endpoint.DraftMemberId != Guid.Empty && endpoint.TrayFile == null && endpoint.SimId == 0)
                return;
            if (endpoint == null || endpoint.DraftMemberId != Guid.Empty || endpoint.SimId == 0 || (endpoint.TrayFile != null &&
                (endpoint.TrayFile.Length > 255 || endpoint.TrayFile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !String.Equals(Path.GetExtension(endpoint.TrayFile), ".householdbinary", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("관계에 지정한 심 ID 또는 Tray 파일이 올바르지 않습니다.");
        }

        private static List<AppliedSocialRelationship> ApplySocialRelationships(SaveRecords records,
            SocialRelationshipChange[] requests, Dictionary<string, TrayImport> imports,
            HashSet<Tuple<string, ulong, ulong>> touched, Dictionary<Guid, ulong> addedMembers)
        {
            var applied = new List<AppliedSocialRelationship>();
            if (requests.Length == 0) return applied;
            var gameplay = EnsureChild(records.Root.Message(2, true), 8);
            var tree = ReadPreliveFamilyTree(records.Root, FamilyTree(records), records.Sims);
            foreach (var request in requests)
            {
                ulong firstId = ResolveSocialSim(request.First, imports, addedMembers),
                    secondId = ResolveSocialSim(request.Second, imports, addedMembers);
                var first = RequireHousedSim(records, firstId);
                var second = RequireHousedSim(records, secondId);
                if (firstId == secondId) throw new InvalidDataException("관계 상대는 다른 심이어야 합니다.");
                Reserve(touched, "사교 관계", Math.Min(firstId, secondId), Math.Max(firstId, secondId));
                if (HasLegacyRelationship(first, secondId) || HasLegacyRelationship(second, firstId))
                    throw new InvalidDataException("이 관계에는 이전 버전의 보조 관계 기록이 있습니다.");

                var pair = FindServicePair(records, firstId, secondId);
                bool willSetRomance = request.Dating == true || (request.Romance.HasValue && request.Romance.Value != 0);
                if (willSetRomance && (!CompatibleRomanceAges(first, second) || HaveSocialKinship(tree, pair, firstId, secondId)))
                    throw new InvalidDataException("로맨스는 가족 관계가 없는 청소년끼리 또는 성인끼리 설정할 수 있습니다.");
                if (request.Dating.HasValue && (HasRelationBit(pair, 3, MarriedBit) || HasRelationBit(pair, 3, EngagedBit) ||
                    first.Number(15, 1) == secondId || second.Number(15, 1) == firstId ||
                    first.Number(68, 1) == secondId || second.Number(68, 1) == firstId))
                    throw new InvalidDataException("배우자나 약혼자 사이에는 연인 상태를 별도로 변경할 수 없습니다.");

                var result = new AppliedSocialRelationship { FirstId = firstId, SecondId = secondId, Requested = request };
                bool addSentiment = request.Sentiments != null && request.Sentiments.Any(edit => edit.Add);
                if (request.Friendship.HasValue || request.Romance.HasValue || request.Dating == true ||
                    (pair != null && request.Dating.HasValue) || addSentiment)
                {
                    pair = pair ?? EnsureServicePair(records, firstId, secondId);
                    var shared = EnsureChild(pair, 3);
                    if (shared.IsEmpty) shared.SetFloat(5, 0);
                    ChangeRelationBit(pair, 3, HasMetBit, true);
                    if (request.Friendship.HasValue)
                    {
                        SetSocialTrack(shared, FriendshipTrack, request.Friendship.Value);
                        bool evilVariant = HasRelationBit(pair, 3, 15798) || HasRelationBit(pair, 3, 15800);
                        result.FriendshipBit = FriendshipLabel(request.Friendship.Value, evilVariant);
                        ReplaceSocialLabel(pair, FriendshipBands, result.FriendshipBit.Value);
                    }
                    if (request.Romance.HasValue) SetSocialTrack(shared, RomanceTrack, request.Romance.Value);
                    float? romance = ReadSocialTrack(shared, RomanceTrack);
                    if (romance.HasValue && (request.Romance.HasValue || request.Friendship.HasValue))
                    {
                        float friendship = ReadSocialTrack(shared, FriendshipTrack) ?? 0;
                        result.RomanceBit = RomanceLabel(friendship, romance.Value);
                        ReplaceSocialLabel(pair, RomanceBands, result.RomanceBit.Value);
                    }
                    if (request.Romance >= 10 || request.Dating == true)
                        ChangeRelationBit(pair, 3, HaveBeenRomanticBit, true);
                    if (request.Dating.HasValue) ChangeRelationBit(pair, 3, SteadyBit, request.Dating.Value);
                    pair.SetNumber(6, 0, gameplay.Number(1, 0));
                    pair.SetNumber(12, 0, 0);
                }
                if (pair != null && request.Sentiments != null) ApplySentimentEdits(pair, firstId, request.Sentiments);
                if (request.Dating.HasValue)
                {
                    SetSteadyPartner(first, secondId, request.Dating.Value);
                    SetSteadyPartner(second, firstId, request.Dating.Value);
                    UpdateSteadyTree(FamilyTree(records), firstId, secondId, request.Dating.Value);
                    CaptureImportedSocialEdit(records.Root, imports, request.First, firstId, first);
                    CaptureImportedSocialEdit(records.Root, imports, request.Second, secondId, second);
                }
                applied.Add(result);
            }
            return applied;
        }

        private static ulong ResolveSocialSim(SocialSimReference endpoint, Dictionary<string, TrayImport> imports,
            Dictionary<Guid, ulong> addedMembers)
        {
            ulong id;
            if (endpoint.DraftMemberId != Guid.Empty)
            {
                if (!addedMembers.TryGetValue(endpoint.DraftMemberId, out id))
                    throw new InvalidDataException("가구에 추가한 심의 저장 ID를 확인할 수 없습니다.");
                return id;
            }
            if (endpoint.TrayFile == null) return endpoint.SimId;
            TrayImport household;
            if (!imports.TryGetValue(endpoint.TrayFile, out household) || !household.SimIdMap.TryGetValue(endpoint.SimId, out id))
                throw new InvalidDataException("관계에 지정된 Tray 심의 입주 예약을 확인할 수 없습니다.");
            return id;
        }

        private static EditorSaveMessage RequireHousedSim(SaveRecords records, ulong id, bool allowConvertedGhost = false)
        {
            var sim = Find(records.Sims, id, "관계 대상 심");
            ulong householdId = sim.Number(4, 1);
            EditorSaveMessage household, zone;
            bool convertedGhost = (allowConvertedGhost || records.NewlyConvertedGhosts.Contains(id)) && sim.Number(60, 0) <= 1;
            if ((!CanEditRelationshipOf(sim) && !convertedGhost) || !records.Families.TryGetValue(householdId, out household) ||
                household.Number(26, 0) != 0 || household.Number(35, 0) != 0 ||
                !records.Zones.TryGetValue(household.Number(4, 1), out zone) || zone.Number(6, 1) != householdId ||
                household.Message(11) == null || !household.Message(11).FixedIds(1).Contains(id))
                throw new InvalidDataException("입주가 확인된 가구의 생존 인간 심을 선택해 주세요.");
            return sim;
        }

        private static bool CompatibleRomanceAges(EditorSaveMessage first, EditorSaveMessage second)
        {
            return (first.Number(8, 0) == 8 && second.Number(8, 0) == 8) || (IsAdult(first) && IsAdult(second));
        }

        private static bool HaveSocialKinship(EditorSaveMessage tree, EditorSaveMessage pair, ulong first, ulong second)
        {
            return (tree != null && AreRelatedByBlood(tree, first, second)) || HasRelationBit(pair, 3, SiblingBit) ||
                HasRelationBit(pair, 3, HalfSiblingBit) || HasRelationBit(pair, 3, StepSiblingBit) ||
                HasRelationBit(pair, 4, ParentBit) || HasRelationBit(pair, 4, ChildBit) ||
                HasRelationBit(pair, 5, ParentBit) || HasRelationBit(pair, 5, ChildBit) ||
                HasRelationBit(pair, 4, ParentSiblingSpouseBit) || HasRelationBit(pair, 5, ParentSiblingSpouseBit);
        }

        private static EditorSaveMessage FindSocialTrack(EditorSaveMessage shared, ulong id)
        {
            return shared == null ? null : SingleRelationship(shared.Messages(3).Where(row => row.Number(1, 0) == id));
        }

        private static float? ReadSocialTrack(EditorSaveMessage shared, ulong id)
        {
            var track = FindSocialTrack(shared, id);
            if (track == null) return null;
            float points = track.Float(2);
            if (Single.IsNaN(points) || Single.IsInfinity(points))
                throw new InvalidDataException("이 관계의 기존 점수를 확인할 수 없습니다.");
            return points;
        }

        private static void SetSocialTrack(EditorSaveMessage shared, ulong id, int points)
        {
            var track = FindSocialTrack(shared, id);
            if (track != null)
            {
                track.SetFloat(2, points);
                track.SetNumber(3, 0, points != 0 || id == FriendshipTrack ? 1UL : 0UL);
                return;
            }
            track = EditorSaveMessage.Parse(new byte[0]);
            track.SetNumber(1, 0, id);
            track.SetFloat(2, points);
            track.SetNumber(3, 0, points != 0 || id == FriendshipTrack ? 1UL : 0UL);
            track.SetFloat(4, -1);
            shared.AppendMessage(3, track);
        }

        private static ulong FriendshipLabel(float points, bool evilVariant)
        {
            if (points >= 60) return evilVariant ? 15800UL : 15799UL;
            if (points >= 35) return evilVariant ? 15798UL : 15797UL;
            if (points >= -20) return 15792;
            return points >= -70 ? 15802UL : 15796UL;
        }

        private static ulong RomanceLabel(float friendship, float romance)
        {
            int row = friendship >= 60 ? 0 : friendship >= 35 ? 1 : friendship >= -20 ? 2 : friendship >= -70 ? 3 : 4;
            int column = romance >= 75 ? 0 : romance >= 50 ? 1 : romance >= 25 ? 2 : romance >= 10 ? 3 : romance >= -10 ? 4 : romance >= -50 ? 5 : 6;
            return RomanceLabels[row, column];
        }

        private static void ReplaceSocialLabel(EditorSaveMessage pair, IEnumerable<ulong> alternatives, ulong label)
        {
            var bits = pair.Message(3, true).VarintList(1);
            foreach (ulong previous in bits.Where(bit => bit != label && alternatives.Contains(bit)).Distinct())
                ChangeRelationBit(pair, 3, previous, false);
            ChangeRelationBit(pair, 3, label, true);
        }

        private static bool HasSteadyPartner(EditorSaveMessage sim, ulong partnerId)
        {
            var list = sim.Message(72);
            return list != null && list.FixedIds(1).Contains(partnerId);
        }

        private static void SetSteadyPartner(EditorSaveMessage sim, ulong partnerId, bool active)
        {
            var list = sim.Message(72);
            if (list == null && !active) return;
            list = list ?? EnsureChild(sim, 72);
            var ids = list.FixedIds(1);
            if (ids.Contains(partnerId) == active) return;
            if (active) ids.Add(partnerId);
            else ids.RemoveAll(id => id == partnerId);
            list.SetFixedIds(1, ids);
        }

        private static void UpdateSteadyTree(EditorSaveMessage tree, ulong firstId, ulong secondId, bool active)
        {
            var first = FindTreeNode(tree, firstId);
            var second = FindTreeNode(tree, secondId);
            if (first == null || second == null) return; // Pre-live graphs are rebuilt from SimInfo on game load.
            UpdateSteadyTreeEdge(first, firstId, secondId, active);
            UpdateSteadyTreeEdge(second, secondId, firstId, active);
        }

        private static void UpdateSteadyTreeEdge(EditorSaveMessage node, ulong owner, ulong other, bool active)
        {
            const ulong steadyFlag = 16;
            var row = TreeEdge(node, other);
            if (row == null)
            {
                if (active) AddTreeEdge(node, owner, other, steadyFlag);
                return;
            }
            ulong flags = row.Number(3, 0);
            ulong updated = active ? flags | steadyFlag : flags & ~steadyFlag;
            if (updated == flags) return;
            if (updated == 0) node.RemoveMessage(4, row);
            else row.SetNumber(3, 0, updated);
        }

        private static void CaptureImportedSocialEdit(EditorSaveMessage root, Dictionary<string, TrayImport> imports, SocialSimReference source,
            ulong id, EditorSaveMessage result)
        {
            if (source.TrayFile == null) return;
            var import = imports[source.TrayFile];
            if (!import.Sims[id].WithoutFields(72).Serialize().SequenceEqual(result.WithoutFields(72).Serialize()))
                throw new InvalidDataException("사교 관계와 무관한 Tray 심 데이터가 변경되었습니다.");
            import.Sims[id] = EditorSaveMessage.Parse(result.Serialize());
            import.CaptureAppliedSocialTree(root, id);
        }

        private static void VerifySocialRelationship(SaveRecords records, AppliedSocialRelationship edit)
        {
            var pair = FindServicePair(records, edit.FirstId, edit.SecondId);
            var shared = OptionalChild(pair, 3);
            var requested = edit.Requested;
            if ((requested.Friendship.HasValue && ReadSocialTrack(shared, FriendshipTrack) != requested.Friendship.Value) ||
                (requested.Romance.HasValue && ReadSocialTrack(shared, RomanceTrack) != requested.Romance.Value) ||
                (edit.FriendshipBit.HasValue && !HasRelationBit(pair, 3, edit.FriendshipBit.Value)) ||
                (edit.RomanceBit.HasValue && !HasRelationBit(pair, 3, edit.RomanceBit.Value)) ||
                (requested.Dating.HasValue && (HasRelationBit(pair, 3, SteadyBit) != requested.Dating.Value ||
                    HasSteadyPartner(records.Sims[edit.FirstId], edit.SecondId) != requested.Dating.Value ||
                    HasSteadyPartner(records.Sims[edit.SecondId], edit.FirstId) != requested.Dating.Value)))
                throw new InvalidDataException("저장된 사교 관계를 다시 읽은 결과가 일치하지 않습니다.");
            if (requested.Sentiments != null) VerifySentimentEdits(pair, edit.FirstId, requested.Sentiments);
        }
    }
}
