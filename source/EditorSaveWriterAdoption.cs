using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private const ulong AdoptedByBit = 310896, AdoptedChildBit = 310897;

        private static bool AdoptiveParent(EditorSaveMessage child, EditorSaveMessage parent)
        {
            return ReciprocalParent(child, parent) && HasTreeFlag(TreeEdge(child, NodeId(parent)), TreeAdopted);
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadAdoption(EditorSaveMessage tree,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            var nodes = IndexTree(tree);
            var siblings = new List<FamilyRelationshipSnapshot>();
            foreach (var child in nodes.Values.Where(node => CanReadRelative(sims, node)))
            {
                ulong childId = NodeId(child);
                foreach (var parent in GraphParents(child, nodes).Where(node => AdoptiveParent(child, node)))
                {
                    ulong parentId = NodeId(parent);
                    if (CanReadRelative(sims, parent))
                        yield return new FamilyRelationshipSnapshot { FirstId = childId, SecondId = parentId,
                            Operation = SimRelationEdit.AddAdoptedChild };

                    foreach (var siblingId in TreeRelatives(parent, TreeChild).Where(id => id != childId))
                    {
                        EditorSaveMessage sibling;
                        if (!nodes.TryGetValue(siblingId, out sibling) || !CanReadRelative(sims, sibling) ||
                            !ReciprocalParent(sibling, parent)) continue;
                        siblings.Add(new FamilyRelationshipSnapshot { FirstId = siblingId, SecondId = childId,
                            Operation = SimRelationEdit.AddAdoptedSibling,
                            IsDerived = !CanDisconnectAdoptedSiblings(sibling, child, parent, sims) });
                    }
                }
            }
            foreach (var group in siblings.GroupBy(link => System.Tuple.Create(System.Math.Min(link.FirstId, link.SecondId),
                System.Math.Max(link.FirstId, link.SecondId))))
            {
                var writable = group.Where(link => !link.IsDerived).Take(2).ToArray();
                var result = writable.Length == 1 ? writable[0] : group.First();
                result.IsDerived = writable.Length != 1;
                yield return result;
            }
        }

        private static bool CanDisconnectAdoptedSiblings(EditorSaveMessage first, EditorSaveMessage second,
            EditorSaveMessage parent, IDictionary<ulong, EditorSaveMessage> sims)
        {
            ulong id = NodeId(parent);
            return IsIsolatedSiblingParent(parent, sims) && !AdoptiveParent(first, parent) && AdoptiveParent(second, parent) &&
                KnownParentSlot(sims[NodeId(first)], id).HasValue && KnownParentSlot(sims[NodeId(second)], id).HasValue;
        }

        private static void ApplyAdoption(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage subjectNode,
            EditorSaveMessage relativeNode, EditorSaveMessage subject, EditorSaveMessage relative, FamilyRelationshipChange edit,
            byte[] originalSave, HashSet<ulong> reserved)
        {
            if (SpecialFamilyLinks.IsAdoptedChild(edit.Operation))
                ApplyAdoptiveParent(records, tree, subjectNode, relativeNode, subject, relative, SpecialFamilyLinks.IsAdding(edit.Operation));
            else ApplyAdoptedSibling(records, tree, subjectNode, relativeNode, subject, relative, SpecialFamilyLinks.IsAdding(edit.Operation),
                originalSave, reserved);
        }

        private static void ApplyAdoptiveParent(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage child,
            EditorSaveMessage parent, EditorSaveMessage childSim, EditorSaveMessage parentSim, bool add)
        {
            ulong childId = NodeId(child), parentId = NodeId(parent);
            var pair = FindServicePair(records, childId, parentId);
            CheckSiblingParentRecords(childSim, child, IndexTree(tree));
            if (add)
            {
                if (!IsAdult(parentSim) || !IsOlderGeneration(parentSim, childSim))
                    throw KinshipProblem("양부모는 입양 자녀보다 나이 단계가 높은 성인 심이어야 합니다.",
                        "Choose an adult adoptive parent in an older life stage than the child.");
                if (HaveSocialKinship(tree, pair, childId, parentId) || HasRomanticKinshipConflict(pair, childSim, parentSim) ||
                    HasLegacyRelationship(childSim, parentId) || HasLegacyRelationship(parentSim, childId) ||
                    TreeEdge(child, parentId) != null || TreeEdge(parent, childId) != null)
                    throw KinshipProblem("기존 가족 또는 연애 관계와 충돌해 입양 부모로 연결할 수 없습니다.",
                        "An existing family or romantic link prevents this adoption.");

                // Native add_parent uses the unused legacy side, even when two parents have the same gender.
                ulong side = parentSim.Number(7, 0) == 8192 ? 0UL : 1UL;
                if (!SiblingParentSlotIsFree(childSim, child, side)) side = 1 - side;
                CheckParentSlot(childSim, child, side);
                WriteKinshipTracker(childSim, side, parentId);
                UpdateSiblingBits(records, tree, childId, parentId, true);
                LinkAdoptiveNodes(child, parent);
                pair = pair ?? EnsureServicePair(records, childId, parentId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }
            else
            {
                if (!AdoptiveParent(child, parent) || !KnownParentSlot(childSim, parentId).HasValue)
                    throw KinshipProblem("해제할 수 있는 입양 부모 연결을 확인할 수 없습니다.",
                        "Could not find the adoptive parent link to disconnect.");
                UpdateSiblingBits(records, tree, childId, parentId, false);
                UnlinkParentNodes(child, parent);
                RemoveKinshipTracker(childSim, parentId, true);
            }
            if (pair != null)
            {
                ChangeRelationBit(pair, DirectionTo(pair, childId), ParentBit, add);
                ChangeRelationBit(pair, DirectionTo(pair, childId), AdoptedByBit, add);
                ChangeRelationBit(pair, DirectionTo(pair, parentId), ChildBit, add);
                ChangeRelationBit(pair, DirectionTo(pair, parentId), AdoptedChildBit, add);
            }
        }

        private static void ApplyAdoptedSibling(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage first,
            EditorSaveMessage second, EditorSaveMessage firstSim, EditorSaveMessage secondSim, bool add, byte[] originalSave,
            HashSet<ulong> reserved)
        {
            ulong firstId = NodeId(first), secondId = NodeId(second);
            var pair = FindServicePair(records, firstId, secondId);
            var nodes = IndexTree(tree);
            CheckSiblingParentRecords(firstSim, first, nodes);
            CheckSiblingParentRecords(secondSim, second, nodes);
            if (add)
            {
                if (HaveSocialKinship(tree, pair, firstId, secondId) || HasRomanticKinshipConflict(pair, firstSim, secondSim) ||
                    HasLegacyRelationship(firstSim, secondId) || HasLegacyRelationship(secondSim, firstId) ||
                    TreeEdge(first, secondId) != null || TreeEdge(second, firstId) != null)
                    throw KinshipProblem("두 심의 기존 가족 또는 연애 관계와 충돌합니다.",
                        "An existing family or romantic link prevents this adoption.");

                ulong firstSide = AvailableParentSlot(firstSim, first), secondSide = AvailableParentSlot(secondSim, second);
                var parent = AppendAnonymousParent(tree, originalSave, reserved, firstId, firstSide == 0 ? 8192UL : 4096UL);
                ulong parentId = NodeId(parent);
                UpdateSiblingBits(records, tree, firstId, parentId, true);
                LinkParentNodes(first, parent);
                UpdateSiblingBits(records, tree, secondId, parentId, true);
                LinkAdoptiveNodes(second, parent);
                WriteKinshipTracker(firstSim, firstSide, parentId);
                WriteKinshipTracker(secondSim, secondSide, parentId);
                pair = pair ?? FindServicePair(records, firstId, secondId) ?? EnsureServicePair(records, firstId, secondId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }
            else
            {
                var parents = GraphParents(first, nodes).Where(parent => CanDisconnectAdoptedSiblings(first, second, parent, records.Sims))
                    .Take(2).ToArray();
                if (parents.Length != 1)
                    throw KinshipProblem("기록된 부모와 자녀의 입양 관계입니다. 양부모 가지에서 수정하세요.",
                        "This relationship follows an adoption by a known parent. Edit it on the adoptive parent branch.");
                var removedParent = parents[0];
                ulong parentId = NodeId(removedParent);
                UpdateSiblingBits(records, tree, firstId, parentId, false);
                UnlinkParentNodes(first, removedParent);
                UpdateSiblingBits(records, tree, secondId, parentId, false);
                UnlinkParentNodes(second, removedParent);
                RemoveKinshipTracker(firstSim, parentId, true);
                RemoveKinshipTracker(secondSim, parentId, true);
                tree.RemoveMessage(1, removedParent);
            }
            SetSiblingBits(pair, NativeSiblingBit(TreeRelatives(first, TreeParent), TreeRelatives(second, TreeParent)));
        }

        private static void LinkAdoptiveNodes(EditorSaveMessage child, EditorSaveMessage parent)
        {
            AddTreeEdge(child, NodeId(child), NodeId(parent), TreeParent | TreeAdopted);
            AddTreeEdge(parent, NodeId(parent), NodeId(child), TreeChild | TreeAdopted);
        }

        private static void VerifyAdoption(SaveRecords records, EditorSaveMessage tree, FamilyRelationshipSnapshot expected)
        {
            var nodes = IndexTree(tree);
            var first = nodes[expected.FirstId];
            var second = nodes[expected.SecondId];
            var firstSim = records.Sims[expected.FirstId];
            bool added = SpecialFamilyLinks.IsAdding(expected.Operation);
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            CheckSiblingParentRecords(firstSim, first, nodes);
            bool matches;
            if (SpecialFamilyLinks.IsAdoptedChild(expected.Operation))
            {
                matches = AdoptiveParent(first, second) == added && KnownParentSlot(firstSim, expected.SecondId).HasValue == added &&
                    (pair == null ? !added :
                        HasRelationBit(pair, DirectionTo(pair, expected.FirstId), AdoptedByBit) == added &&
                        HasRelationBit(pair, DirectionTo(pair, expected.FirstId), ParentBit) == added &&
                        HasRelationBit(pair, DirectionTo(pair, expected.SecondId), AdoptedChildBit) == added &&
                        HasRelationBit(pair, DirectionTo(pair, expected.SecondId), ChildBit) == added);
            }
            else
            {
                CheckSiblingParentRecords(records.Sims[expected.SecondId], second, nodes);
                bool linked = GraphParents(first, nodes).Any(parent => CanDisconnectAdoptedSiblings(first, second, parent, records.Sims));
                ulong bit = NativeSiblingBit(TreeRelatives(first, TreeParent), TreeRelatives(second, TreeParent));
                matches = linked == added && HasRelationBit(pair, 3, SiblingBit) == (bit == SiblingBit) &&
                    HasRelationBit(pair, 3, HalfSiblingBit) == (bit == HalfSiblingBit);
            }
            if (!matches)
                throw KinshipProblem("새 슬롯에서 입양과 부모 연결을 확인할 수 없습니다.",
                    "Could not verify the adoption and parent records in the new slot.");
        }
    }
}
