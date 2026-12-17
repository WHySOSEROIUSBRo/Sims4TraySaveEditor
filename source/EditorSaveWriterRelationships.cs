using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class FamilyRelationshipChange
    {
        public SocialSimReference First, Second;
        public Guid GroupId;
        public SocialSimReference GroupCenter;
        public bool Maternal, IsDerived;
        // A parent edit is always stored as child -> parent.
        public SimRelationEdit Operation;
    }

    internal sealed class FamilyRelationshipSnapshot
    {
        public ulong FirstId, SecondId;
        public SimRelationEdit Operation;
        public bool Maternal, IsDerived;
    }

    internal static partial class EditorSaveWriter
    {
        // Field values are from the game's own Goth/Pancakes relationships and official tuning.
        private const ulong TreeChild = 1, TreeParent = 2, TreeSpouse = 4, TreeAdopted = 32;
        private const ulong HasMetBit = 15803, MarriedBit = 15822, ParentBit = 8809, ChildBit = 8805, SiblingBit = 8802;

        internal static IReadOnlyList<FamilyRelationshipSnapshot> ReadFamilyRelationships(string source, string sha)
        {
            CheckFingerprint(sha);
            var relationships = new List<FamilyRelationshipSnapshot>();
            SlotCopy.Read(source, sha, bytes => {
                var root = EditorSaveMessage.Parse(bytes);
                var activeSims = root.Messages(6).Where(sim => sim.Number(1, 1) != 0)
                    .GroupBy(sim => sim.Number(1, 1)).Where(group => group.Count() == 1)
                    .ToDictionary(group => group.Key, group => group.Single());
                var tree = OptionalChild(OptionalChild(OptionalChild(root.Message(2), 8), 62), 1);
                tree = ReadPreliveFamilyTree(root, tree, activeSims);
                if (tree == null) return;
                var nodes = tree.Messages(1).Where(row => row.Number(9, 0) == 0 && row.Number(1, 0) != 0)
                    .ToLookup(row => row.Number(1, 0));
                foreach (var node in nodes.Where(entry => entry.Count() == 1).Select(entry => entry.Single()))
                {
                    ulong firstId = node.Number(1, 0);
                    foreach (var edges in node.Messages(4).GroupBy(edge => edge.Number(2, 0)).Where(entry => entry.Count() == 1))
                    {
                        ulong secondId = edges.Key;
                        if (firstId == secondId || nodes[secondId].Count() != 1) continue;
                        var edge = edges.Single();
                        ulong flag = edge.Number(3, 0);
                        if (edge.Number(1, 0) != firstId || (flag != TreeParent && (flag != TreeSpouse || firstId > secondId))) continue;
                        var reciprocal = nodes[secondId].Single().Messages(4).Where(row => row.Number(2, 0) == firstId).Take(2).ToArray();
                        if (reciprocal.Length != 1 || reciprocal[0].Number(1, 0) != secondId ||
                            reciprocal[0].Number(3, 0) != (flag == TreeParent ? TreeChild : TreeSpouse)) continue;
                        relationships.Add(new FamilyRelationshipSnapshot { FirstId = firstId, SecondId = secondId,
                            Operation = flag == TreeParent ? SimRelationEdit.AddParent : SimRelationEdit.AddSpouse });
                    }
                }
                relationships.AddRange(ReadSpecialFamilyRelationships(tree, activeSims));
                relationships.AddRange(ReadSiblingBranches(tree, activeSims));
                relationships.AddRange(ReadStepSiblings(tree, activeSims));
                relationships.AddRange(ReadAdoption(tree, activeSims));
            });
            return relationships;
        }

        private static void ValidateFamilyRelationship(FamilyRelationshipChange relationship)
        {
            ValidateSocialEndpoint(relationship.First);
            ValidateSocialEndpoint(relationship.Second);
            if (!Enum.IsDefined(typeof(SimRelationEdit), relationship.Operation) || relationship.Operation == SimRelationEdit.None ||
                ((SpecialFamilyLinks.IsSibling(relationship.Operation) || SpecialFamilyLinks.IsStepSibling(relationship.Operation)) &&
                    (relationship.Maternal || relationship.GroupCenter != null)) ||
                SocialPairs.IsSameSim(relationship.First, relationship.Second))
                throw new InvalidDataException("가족 관계를 변경할 두 심과 연결 유형을 확인해 주세요.");
        }

        private static List<FamilyRelationshipSnapshot> ApplyFamilyRelationships(SaveRecords records, FamilyRelationshipChange[] changes,
            Dictionary<string, TrayImport> imports, HashSet<Tuple<string, ulong, ulong>> touched,
            Dictionary<Guid, ulong> addedMembers, byte[] originalSave, HashSet<ulong> reserved)
        {
            var applied = new List<FamilyRelationshipSnapshot>();
            var changedImports = new Dictionary<TrayImport, HashSet<ulong>>();
            var pairs = new HashSet<Tuple<ulong, ulong, bool>>();
            foreach (var change in changes.OrderBy(item => IsAddingRelationship(item.Operation)))
            {
                ulong firstId = ResolveSocialSim(change.First, imports, addedMembers),
                    secondId = ResolveSocialSim(change.Second, imports, addedMembers);
                if (firstId == secondId || !pairs.Add(Tuple.Create(Math.Min(firstId, secondId), Math.Max(firstId, secondId), IsAddingRelationship(change.Operation))))
                    throw new InvalidDataException("같은 두 심 사이에는 가족 연결 추가 한 건과 해제 한 건을 저장할 수 있습니다.");
                var first = RequireHousedSim(records, firstId);
                var second = RequireHousedSim(records, secondId);
                ulong grandparentId = 0;
                if (SpecialFamilyLinks.IsSpecial(change.Operation))
                    grandparentId = ApplySpecialFamilyRelationship(records, first, second, change, originalSave, reserved);
                else ApplyRelationship(records, first, second, firstId, secondId, change.Operation, touched);
                MarkFamilyImport(changedImports, imports, change.First, firstId);
                MarkFamilyImport(changedImports, imports, change.Second, secondId);
                if (grandparentId != 0)
                    foreach (var import in imports.Values.Where(import => import.SimIdMap.ContainsValue(grandparentId)))
                        MarkFamilyImport(changedImports, import, grandparentId);
                applied.Add(new FamilyRelationshipSnapshot { FirstId = firstId, SecondId = secondId, Operation = change.Operation,
                    Maternal = change.Maternal, IsDerived = change.IsDerived });
            }
            foreach (var entry in changedImports)
                entry.Key.CaptureAppliedEdits(records.Root, records.Sims, entry.Value);
            return applied;
        }

        private static void MarkFamilyImport(Dictionary<TrayImport, HashSet<ulong>> changedImports,
            Dictionary<string, TrayImport> imports, SocialSimReference endpoint, ulong simId)
        {
            if (endpoint.TrayFile == null) return;
            MarkFamilyImport(changedImports, imports[endpoint.TrayFile], simId);
        }

        private static void MarkFamilyImport(Dictionary<TrayImport, HashSet<ulong>> changedImports, TrayImport import, ulong simId)
        {
            HashSet<ulong> ids;
            if (!changedImports.TryGetValue(import, out ids)) changedImports.Add(import, ids = new HashSet<ulong>());
            ids.Add(simId);
        }

        private static void ApplyRelationships(SaveRecords records, List<EditorSaveChange> edits,
            HashSet<Tuple<string, ulong, ulong>> touched)
        {
            foreach (var edit in edits.OrderBy(edit => IsAddingRelationship(edit.RelationEdit)))
            {
                ulong simId = edit.SimId.Value, relativeId = edit.RelationTargetId.Value;
                var sim = records.Sims[simId];
                var relative = Find(records.Sims, relativeId, "관계 대상 심");
                if (relative.Number(4, 1) != edit.HouseholdId || !CanEditRelationshipOf(sim) || !CanEditRelationshipOf(relative))
                    throw new InvalidDataException("같은 가구에 속한 생존 인간 심끼리의 직접 관계를 편집할 수 있습니다.");
                ApplyRelationship(records, sim, relative, simId, relativeId, edit.RelationEdit, touched);
            }
        }

        private static void ApplyRelationship(SaveRecords records, EditorSaveMessage sim, EditorSaveMessage relative,
            ulong simId, ulong relativeId, SimRelationEdit operation, HashSet<Tuple<string, ulong, ulong>> touched)
        {
            if (HasLegacyRelationship(sim, relativeId) || HasLegacyRelationship(relative, simId))
                throw new InvalidDataException("이 관계에는 이전 버전의 보조 관계 기록이 있습니다.");
            bool spouse = IsSpouseEdit(operation), add = IsAddingRelationship(operation);
            if (spouse) Reserve(touched, "배우자 관계", Math.Min(simId, relativeId), Math.Max(simId, relativeId));
            else Reserve(touched, "부모 관계", simId, relativeId);
            var tree = EnsureChild(EnsureChild(EnsureChild(records.Root.Message(2, true), 8), 62), 1);
            var firstNode = add && !spouse ? EnsureSiblingEndpoint(records, tree, sim) : FindTreeNode(tree, simId);
            var secondNode = add && !spouse ? EnsureSiblingEndpoint(records, tree, relative) : FindTreeNode(tree, relativeId);
            if (firstNode == null || secondNode == null || firstNode.Number(9, 0) != 0 || secondNode.Number(9, 0) != 0)
                throw new InvalidDataException("두 심의 활성 가계도 노드를 확인할 수 없습니다.");
            if (add && !spouse && IsPreliveFamilySource(records.Root)) CheckSiblingParentRecords(sim, firstNode, IndexTree(tree));
            var first = TreeEdge(firstNode, relativeId);
            var second = TreeEdge(secondNode, simId);
            var pair = FindServicePair(records, simId, relativeId);
            ulong leftFlag = spouse ? TreeSpouse : TreeParent;
            ulong rightFlag = spouse ? TreeSpouse : TreeChild;
            if (add && (first != null || second != null))
                throw new InvalidDataException("두 심 사이에 기존 가계도 연결이 있습니다. 먼저 해당 직접 관계를 해제하세요.");
            if (!add && (first == null || second == null || first.Number(1, 0) != simId || second.Number(1, 0) != relativeId ||
                first.Number(3, 0) != leftFlag || second.Number(3, 0) != rightFlag))
                throw new InvalidDataException("두 심의 가계도에 일치하는 직접 관계가 없습니다.");
            if (spouse) SetSpouse(records, tree, pair, sim, relative, add);
            else SetParent(records, tree, pair, sim, relative, add);
            if (add)
            {
                AddTreeEdge(firstNode, simId, relativeId, leftFlag);
                AddTreeEdge(secondNode, relativeId, simId, rightFlag);
            }
            else
            {
                firstNode.RemoveMessage(4, first);
                secondNode.RemoveMessage(4, second);
            }
        }

        private static bool CanEditRelationshipOf(EditorSaveMessage sim)
        {
            var death = OptionalChild(sim.Message(30), 7);
            return sim.Number(60, 0) <= 1 && (death == null || death.Number(1, 0) == 0);
        }

        private static bool IsSpouseEdit(SimRelationEdit edit)
        {
            return edit == SimRelationEdit.AddSpouse || edit == SimRelationEdit.RemoveSpouse;
        }

        private static bool IsAddingRelationship(SimRelationEdit edit)
        {
            return edit == SimRelationEdit.AddSpouse || edit == SimRelationEdit.AddParent || SpecialFamilyLinks.IsAdding(edit);
        }

        private static bool HasLegacyRelationship(EditorSaveMessage sim, ulong relativeId)
        {
            var legacy = OptionalChild(sim.Message(30), 1);
            return legacy != null && legacy.Messages(1).Any(row => row.Number(1, 0) == relativeId);
        }

        private static EditorSaveMessage FindTreeNode(EditorSaveMessage tree, ulong id)
        {
            return tree == null ? null : SingleRelationship(tree.Messages(1).Where(row => row.Number(1, 0) == id));
        }

        private static EditorSaveMessage TreeEdge(EditorSaveMessage node, ulong targetId)
        {
            return node == null ? null : SingleRelationship(node.Messages(4).Where(row => row.Number(2, 0) == targetId));
        }

        private static void AddTreeEdge(EditorSaveMessage node, ulong simId, ulong targetId, ulong flags)
        {
            var row = EditorSaveMessage.Parse(new byte[0]);
            row.SetNumber(1, 0, simId);
            row.SetNumber(2, 0, targetId);
            row.SetNumber(3, 0, flags);
            node.AppendMessage(4, row);
        }

        private static EditorSaveMessage FindServicePair(SaveRecords records, ulong a, ulong b)
        {
            var service = OptionalChild(SlotGameplay(records), 13);
            return service == null ? null : SingleRelationship(service.Messages(1).Where(row =>
                (row.Number(1, 0) == a && row.Number(2, 0) == b) || (row.Number(1, 0) == b && row.Number(2, 0) == a)));
        }

        private static EditorSaveMessage SingleRelationship(IEnumerable<EditorSaveMessage> rows)
        {
            var candidates = rows.Take(2).ToList();
            if (candidates.Count > 1) throw new InvalidDataException("같은 심 사이에 중복된 관계 기록이 있습니다.");
            return candidates.Count == 0 ? null : candidates[0];
        }

        private static EditorSaveMessage EnsureServicePair(SaveRecords records, ulong simId, ulong relativeId)
        {
            var service = EnsureChild(SlotGameplay(records), 13);
            var row = EditorSaveMessage.Parse(new byte[0]);
            row.SetNumber(1, 0, Math.Min(simId, relativeId));
            row.SetNumber(2, 0, Math.Max(simId, relativeId));
            service.AppendMessage(1, row);
            return service.Messages(1).Last();
        }

        private static int DirectionTo(EditorSaveMessage pair, ulong fromId)
        {
            return pair.Number(1, 0) == fromId ? 4 : 5;
        }

        private static bool HasRelationBit(EditorSaveMessage pair, int direction, ulong bit)
        {
            var data = OptionalChild(pair, direction);
            return data != null && data.VarintList(1).Contains(bit);
        }

        private static void ChangeRelationBit(EditorSaveMessage pair, int direction, ulong bit, bool add)
        {
            var data = add ? EnsureChild(pair, direction) : OptionalChild(pair, direction);
            if (data == null) return;
            var bits = data.VarintList(1);
            if (add && !bits.Contains(bit)) { bits.Add(bit); data.SetVarintList(1, bits); }
            if (!add && bits.RemoveAll(value => value == bit) != 0)
            {
                if (data.Messages(2).Any(timeout => timeout.Number(1, 0) == bit) ||
                    (direction != 3 && data.VarintList(4).Contains(bit)))
                    throw new InvalidDataException("선택한 관계에 만료 시간이나 효과가 연결되어 있습니다.");
                data.SetVarintList(1, bits);
            }
        }

        private static void SetSpouse(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage pair,
            EditorSaveMessage sim, EditorSaveMessage other, bool add)
        {
            ulong simId = sim.Number(1, 1), otherId = other.Number(1, 1);
            if (add)
            {
                if (!IsAdult(sim) || !IsAdult(other) || sim.Number(15, 1) != 0 || other.Number(15, 1) != 0 ||
                    sim.Number(68, 1) != 0 || other.Number(68, 1) != 0 ||
                    OptionalChild(sim, 72) != null && sim.Message(72).FixedIds(1).Count != 0 ||
                    OptionalChild(other, 72) != null && other.Message(72).FixedIds(1).Count != 0 ||
                    HasAnonymousMarriage(records, tree, simId) || HasAnonymousMarriage(records, tree, otherId) ||
                    AreRelatedByBlood(tree, simId, otherId) || HasRelationBit(pair, 3, MarriedBit) ||
                    HasRelationBit(pair, 3, SiblingBit) || HasRelationBit(pair, 3, HalfSiblingBit) || HasRelationBit(pair, 3, StepSiblingBit) ||
                    HasAffinalBit(pair, simId) || HasAffinalBit(pair, otherId))
                    throw new InvalidDataException("성인인 두 심에게 기존 배우자·연인·약혼자나 혈연 연결이 없어야 합니다.");
                pair = pair ?? EnsureServicePair(records, simId, otherId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }
            else if (sim.Number(15, 1) != otherId || other.Number(15, 1) != simId)
                throw new InvalidDataException("두 심의 배우자 기록이 서로 일치하지 않습니다.");
            if (pair != null) ChangeRelationBit(pair, 3, MarriedBit, add);
            sim.SetNumber(15, 1, add ? otherId : 0UL);
            other.SetNumber(15, 1, add ? simId : 0UL);
        }

        private static bool IsAdult(EditorSaveMessage sim)
        {
            ulong age = sim.Number(8, 0);
            return age == 16 || age == 32 || age == 64;
        }

        private static void SetParent(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage pair,
            EditorSaveMessage child, EditorSaveMessage parent, bool add)
        {
            ulong childId = child.Number(1, 1), parentId = parent.Number(1, 1);
            if (child.Number(15, 1) == parentId || parent.Number(15, 1) == childId ||
                child.Number(68, 1) == parentId || parent.Number(68, 1) == childId)
                throw new InvalidDataException("배우자나 약혼자를 직접 부모로 지정할 수 없습니다.");
            var genealogy = OptionalChild(child.Message(30), 14);
            var current = ParentRow(genealogy, parentId);
            if (genealogy != null && (genealogy.Messages(2).Any(row => row.Number(1, 0) == parentId) ||
                genealogy.Messages(3).Concat(genealogy.Messages(4)).Any(row => row.Number(1, 0) == parentId)))
                throw new InvalidDataException("특수 관계나 보관된 가족 기록이 연결되어 있습니다.");
            if (add)
            {
                if (current != null || (!IsAdult(parent) && parent.Number(8, 0) != 8) ||
                    !IsOlderGeneration(parent, child) || (genealogy != null && genealogy.Messages(1).Count(IsParentRow) >= 2) ||
                    AreRelatedByBlood(tree, childId, parentId))
                    throw new InvalidDataException("부모는 자녀보다 나이 단계가 높고, 기존 혈연 연결과 충돌하지 않아야 합니다. 부모는 최대 두 명입니다.");
                genealogy = EnsureChild(EnsureChild(child, 30), 14);
                var row = EditorSaveMessage.Parse(new byte[0]);
                ulong type = parent.Number(7, 0) == 8192 ? 0UL : 1UL;
                if (genealogy.Messages(1).Any(existing => existing.Number(1, 0) == type)) type = 1 - type;
                row.SetNumber(1, 0, type);
                row.SetNumber(2, 0, parentId);
                genealogy.AppendMessage(1, row);
                pair = pair ?? EnsureServicePair(records, childId, parentId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }
            else
            {
                if (current == null) throw new InvalidDataException("자녀 심에 해당 부모의 직접 관계 기록이 없습니다.");
                genealogy.RemoveMessage(1, current);
            }
            if (pair != null)
            {
                ChangeRelationBit(pair, DirectionTo(pair, childId), ParentBit, add);
                ChangeRelationBit(pair, DirectionTo(pair, parentId), ChildBit, add);
            }
            UpdateSiblingBits(records, tree, childId, parentId, add);
        }

        private static void UpdateSiblingBits(SaveRecords records, EditorSaveMessage tree, ulong childId, ulong parentId, bool add)
        {
            // Called before changing the graph. A second, distinct parent can turn an existing
            // full sibling into a half-sibling even when they do not share the edited parent.
            var before = new HashSet<ulong>(TreeRelatives(FindTreeNode(tree, childId), TreeParent));
            var projected = new HashSet<ulong>(before);
            if (add) projected.Add(parentId);
            else projected.Remove(parentId);
            var affected = before.Concat(projected).Distinct().SelectMany(id => TreeRelatives(FindTreeNode(tree, id), TreeChild))
                .Where(id => id != childId && records.Sims.ContainsKey(id)).Distinct();
            foreach (ulong sibling in affected)
            {
                ulong[] otherParents = TreeRelatives(FindTreeNode(tree, sibling), TreeParent).ToArray();
                ulong previous = NativeSiblingBit(before, otherParents), next = NativeSiblingBit(projected, otherParents);
                if (previous == next) continue;
                var pair = FindServicePair(records, childId, sibling);
                if (pair == null && previous == 0 && next != 0)
                {
                    pair = EnsureServicePair(records, childId, sibling);
                    ChangeRelationBit(pair, 3, HasMetBit, true);
                }
                SetSiblingBits(pair, next);
            }
        }

        private static IEnumerable<ulong> TreeRelatives(EditorSaveMessage node, ulong flags)
        {
            return node == null ? Enumerable.Empty<ulong>() : node.Messages(4).Where(row => HasTreeFlag(row, flags))
                .Select(row => row.Number(2, 0, true));
        }

        private static bool IsParentRow(EditorSaveMessage row)
        {
            ulong type = row.Number(1, 0, true);
            return type == 0 || type == 1 || type == 7;
        }

        private static EditorSaveMessage ParentRow(EditorSaveMessage genealogy, ulong parentId)
        {
            return genealogy == null ? null : SingleRelationship(genealogy.Messages(1)
                .Where(row => IsParentRow(row) && row.Number(2, 0, true) == parentId));
        }

        private static bool IsOlderGeneration(EditorSaveMessage parent, EditorSaveMessage child)
        {
            ulong childAge = child.Number(8, 0);
            return childAge == 128 || (childAge != 0 && parent.Number(8, 0) > childAge);
        }

        private static bool AreRelatedByBlood(EditorSaveMessage tree, ulong a, ulong b)
        {
            var nodes = tree.Messages(1).ToLookup(row => row.Number(1, 0));
            return Ancestors(nodes, a).Overlaps(Ancestors(nodes, b));
        }

        private static HashSet<ulong> Ancestors(ILookup<ulong, EditorSaveMessage> nodes, ulong simId)
        {
            var visited = new HashSet<ulong>();
            var pending = new Stack<ulong>();
            pending.Push(simId);
            while (pending.Count > 0)
            {
                ulong current = pending.Pop();
                if (!visited.Add(current)) continue;
                var node = SingleRelationship(nodes[current]);
                if (node == null) continue;
                foreach (var parent in node.Messages(4).Where(row => (row.Number(3, 0) & TreeParent) != 0))
                    pending.Push(parent.Number(2, 0, true));
            }
            return visited;
        }

        private static void VerifyRelationship(SaveRecords records, EditorSaveChange edit)
        {
            VerifyRelationship(records, edit.SimId.Value, edit.RelationTargetId.Value, edit.RelationEdit);
        }

        private static void VerifyRelationship(SaveRecords records, ulong simId, ulong otherId, SimRelationEdit operation)
        {
            var sim = records.Sims[simId];
            var other = records.Sims[otherId];
            var tree = FamilyTree(records);
            var first = TreeEdge(FindTreeNode(tree, simId), otherId);
            var second = TreeEdge(FindTreeNode(tree, otherId), simId);
            var pair = FindServicePair(records, simId, otherId);
            bool add = IsAddingRelationship(operation), spouse = IsSpouseEdit(operation);
            ulong left = spouse ? TreeSpouse : TreeParent, right = spouse ? TreeSpouse : TreeChild;
            if (HasTreeFlag(first, left) != add || HasTreeFlag(second, right) != add)
                throw new InvalidDataException("가계도에서 변경한 직접 관계를 다시 확인할 수 없습니다.");
            if (spouse)
            {
                if ((sim.Number(15, 1) == otherId) != add || (other.Number(15, 1) == simId) != add ||
                    HasRelationBit(pair, 3, MarriedBit) != add)
                    throw new InvalidDataException("두 심의 배우자 변경을 다시 읽은 결과가 일치하지 않습니다.");
            }
            else if ((ParentRow(OptionalChild(sim.Message(30), 14), otherId) != null) != add ||
                (pair == null ? add : HasRelationBit(pair, DirectionTo(pair, simId), ParentBit) != add ||
                    HasRelationBit(pair, DirectionTo(pair, otherId), ChildBit) != add))
                throw new InvalidDataException("부모와 자녀의 관계 변경을 다시 읽은 결과가 일치하지 않습니다.");
        }

        private static bool HasTreeFlag(EditorSaveMessage edge, ulong flag)
        {
            return edge != null && (edge.Number(3, 0) & flag) != 0;
        }
    }
}
