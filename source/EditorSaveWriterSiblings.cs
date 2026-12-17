using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        // The native game distinguishes a shared parent from a second, different parent.
        private const ulong HalfSiblingBit = 468542;

        private static EditorSaveMessage EnsureSiblingEndpoint(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage sim)
        {
            ulong id = NativeSimId(sim);
            var node = FindTreeNode(tree, id);
            if (node != null) return node;

            // The pre-live default has no family tree yet. Seed only a known living Sim with
            // no existing family record that would be omitted by creating a bare node.
            var genealogy = OptionalChild(sim.Message(30), 14);
            ulong gender = sim.Number(7, 0);
            string first = sim.Text(5);
            if ((gender != 4096 && gender != 8192) || String.IsNullOrWhiteSpace(first) ||
                (genealogy != null && !genealogy.IsEmpty) || sim.Number(15, 1) != 0 || sim.Number(68, 1) != 0 ||
                (sim.Message(72) != null && !sim.Message(72).IsEmpty) ||
                tree.Messages(1).SelectMany(row => row.Messages(4)).Any(edge => edge.Number(2, 0) == id) ||
                records.Sims.Values.Any(other => NativeSimId(other) != id && IsKnownRelativeWithoutTree(other, id)))
                throw KinshipProblem("기존 가족 기록을 확인할 수 없어 이 심의 족보를 새로 만들 수 없습니다.",
                    "The Sim has family records that could not be matched to a family tree.");

            node = NewFamilyNode(sim);
            tree.AppendMessage(1, node);
            return tree.Messages(1).Last();
        }

        private static bool IsKnownRelativeWithoutTree(EditorSaveMessage sim, ulong id)
        {
            var genealogy = OptionalChild(sim.Message(30), 14);
            return HasSavedPartner(sim, id) || (genealogy != null &&
                (genealogy.Messages(1).Any(row => row.Number(2, 0) == id) ||
                 genealogy.Messages(2).Concat(genealogy.Messages(3)).Concat(genealogy.Messages(4))
                     .Any(row => row.Number(1, 0) == id)));
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadSiblingBranches(EditorSaveMessage tree,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            var nodes = IndexTree(tree);
            foreach (var parent in nodes.Values.Where(node => IsIsolatedSiblingParent(node, sims)))
            {
                ulong[] children = TreeRelatives(parent, TreeChild).OrderBy(id => id).ToArray();
                EditorSaveMessage first, second;
                if (children[0] == children[1] || !nodes.TryGetValue(children[0], out first) ||
                    !nodes.TryGetValue(children[1], out second) || !CanReadRelative(sims, first) || !CanReadRelative(sims, second)) continue;
                if (SiblingBranches(first, second, sims[children[0]], sims[children[1]], nodes, sims).Count() != 1) continue;
                yield return new FamilyRelationshipSnapshot { FirstId = children[0], SecondId = children[1],
                    Operation = SimRelationEdit.AddSibling };
            }
        }

        private static bool IsIsolatedSiblingParent(EditorSaveMessage parent, IDictionary<ulong, EditorSaveMessage> sims)
        {
            return AnonymousParent(parent, sims) && parent.Messages(4).Count() == 2 &&
                TreeRelatives(parent, TreeChild).Count() == 2;
        }

        private static IEnumerable<EditorSaveMessage> SiblingBranches(EditorSaveMessage first, EditorSaveMessage second,
            EditorSaveMessage firstSim, EditorSaveMessage secondSim, IDictionary<ulong, EditorSaveMessage> nodes,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            foreach (var parent in GraphParents(first, nodes))
            {
                ulong id = NodeId(parent);
                if (IsIsolatedSiblingParent(parent, sims) && ReciprocalParent(second, parent) &&
                    !HasTreeFlag(TreeEdge(first, id), TreeAdopted) && !HasTreeFlag(TreeEdge(second, id), TreeAdopted) &&
                    KnownParentSlot(firstSim, id).HasValue && KnownParentSlot(secondSim, id).HasValue)
                    yield return parent;
            }
        }

        private static bool SiblingParentSlotIsFree(EditorSaveMessage sim, EditorSaveMessage node, ulong side)
        {
            var tracker = OptionalChild(sim.Message(30), 14);
            return TreeRelatives(node, TreeParent).Count() < 2 && (tracker == null ||
                (tracker.Messages(1).Count(IsParentRow) < 2 && !tracker.Messages(1).Any(row => row.Number(1, 0) == side)));
        }

        private static void CheckSiblingParentRecords(EditorSaveMessage sim, EditorSaveMessage node,
            IDictionary<ulong, EditorSaveMessage> nodes)
        {
            var tracker = OptionalChild(sim.Message(30), 14);
            ulong[] graph = TreeRelatives(node, TreeParent).OrderBy(id => id).ToArray();
            var expected = tracker == null ? Enumerable.Empty<ulong>() : tracker.Messages(1).Where(IsParentRow)
                .Select(row => row.Number(2, 0));
            if (!graph.SequenceEqual(expected.OrderBy(id => id)) || graph.Length > 2 ||
                graph.Distinct().Count() != graph.Length || GraphParents(node, nodes).Count() != graph.Length)
                throw KinshipProblem("저장된 부모 정보와 족보가 일치하지 않습니다.",
                    "The saved parent records do not match the family tree.");
        }

        private static void ApplySiblingBranch(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage first,
            EditorSaveMessage second, EditorSaveMessage firstSim, EditorSaveMessage secondSim, FamilyRelationshipChange edit,
            byte[] save, HashSet<ulong> reserved)
        {
            ulong firstId = NodeId(first), secondId = NodeId(second);
            var nodes = IndexTree(tree);
            var pair = FindServicePair(records, firstId, secondId);
            CheckSiblingParentRecords(firstSim, first, nodes);
            CheckSiblingParentRecords(secondSim, second, nodes);

            if (!SpecialFamilyLinks.IsAdding(edit.Operation))
            {
                var matches = SiblingBranches(first, second, firstSim, secondSim, nodes, records.Sims).Take(2).ToArray();
                if (matches.Length != 1)
                    throw KinshipProblem("다른 가족 관계와 구분되는 공통 미확인 부모를 찾을 수 없습니다.",
                        "Could not identify an isolated shared unknown parent to disconnect.");
                var parent = matches[0];
                ulong parentId = NodeId(parent);
                if (records.Sims.Values.Any(sim => NativeSimId(sim) != firstId && NativeSimId(sim) != secondId &&
                    IsKnownRelativeWithoutTree(sim, parentId)))
                    throw KinshipProblem("다른 심도 이 미확인 부모와 연결되어 있습니다.",
                        "This unknown parent is still referenced by another Sim.");
                UpdateSiblingBits(records, tree, firstId, parentId, false);
                UnlinkParentNodes(first, parent);
                UpdateSiblingBits(records, tree, secondId, parentId, false);
                UnlinkParentNodes(second, parent);
                RemoveKinshipTracker(firstSim, parentId, true);
                RemoveKinshipTracker(secondSim, parentId, true);
                tree.RemoveMessage(1, parent);
            }
            else
            {
                if (TreeEdge(first, secondId) != null || TreeEdge(second, firstId) != null ||
                    HasLegacyRelationship(firstSim, secondId) || HasLegacyRelationship(secondSim, firstId) ||
                    HaveSocialKinship(tree, pair, firstId, secondId) || HasRomanticKinshipConflict(pair, firstSim, secondSim))
                    throw KinshipProblem("두 심은 이미 혈연·인척 관계이거나 연애 관계가 연결되어 있습니다.",
                        "These Sims already share a family, in-law, or romantic connection.");
                ulong[] firstSlots = new[] { 0UL, 1UL }.Where(side => SiblingParentSlotIsFree(firstSim, first, side)).ToArray();
                ulong[] secondSlots = new[] { 0UL, 1UL }.Where(side => SiblingParentSlotIsFree(secondSim, second, side)).ToArray();
                if (firstSlots.Length == 0 || secondSlots.Length == 0)
                    throw KinshipProblem("두 심에게 각각 비어 있는 부모 자리가 필요합니다.", "Each Sim needs a free parent slot.");
                ulong? sameSlot = firstSlots.Intersect(secondSlots).Select(side => (ulong?)side).FirstOrDefault();
                ulong firstSlot = sameSlot ?? firstSlots[0], secondSlot = sameSlot ?? secondSlots[0];
                var parent = AppendAnonymousParent(tree, save, reserved, firstId, firstSlot == 0 && secondSlot == 0 ? 8192UL : 4096UL);
                UpdateSiblingBits(records, tree, firstId, NodeId(parent), true);
                LinkParentNodes(first, parent);
                UpdateSiblingBits(records, tree, secondId, NodeId(parent), true);
                LinkParentNodes(second, parent);
                WriteKinshipTracker(firstSim, firstSlot, NodeId(parent));
                WriteKinshipTracker(secondSim, secondSlot, NodeId(parent));
                pair = pair ?? FindServicePair(records, firstId, secondId) ?? EnsureServicePair(records, firstId, secondId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }

            SetSiblingBits(pair, NativeSiblingBit(TreeRelatives(first, TreeParent), TreeRelatives(second, TreeParent)));
        }

        private static ulong NativeSiblingBit(IEnumerable<ulong> first, IEnumerable<ulong> second)
        {
            var firstParents = new HashSet<ulong>(first);
            var secondParents = new HashSet<ulong>(second);
            int common = firstParents.Count(secondParents.Contains);
            if (common == 0) return 0;
            return common == 1 && (firstParents.Count > 1 || secondParents.Count > 1) ? HalfSiblingBit : SiblingBit;
        }

        private static void SetSiblingBits(EditorSaveMessage pair, ulong expected)
        {
            if (pair == null) return;
            ChangeRelationBit(pair, 3, SiblingBit, expected == SiblingBit);
            ChangeRelationBit(pair, 3, HalfSiblingBit, expected == HalfSiblingBit);
        }

        private static void VerifySiblingBranch(SaveRecords records, FamilyRelationshipSnapshot expected)
        {
            var tree = FamilyTree(records);
            var nodes = IndexTree(tree);
            var first = nodes[expected.FirstId];
            var second = nodes[expected.SecondId];
            var firstSim = records.Sims[expected.FirstId];
            var secondSim = records.Sims[expected.SecondId];
            CheckSiblingParentRecords(firstSim, first, nodes);
            CheckSiblingParentRecords(secondSim, second, nodes);
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            ulong bit = NativeSiblingBit(TreeRelatives(first, TreeParent), TreeRelatives(second, TreeParent));
            int links = SiblingBranches(first, second, firstSim, secondSim, nodes, records.Sims).Count();
            if (links != (SpecialFamilyLinks.IsAdding(expected.Operation) ? 1 : 0) ||
                HasRelationBit(pair, 3, SiblingBit) != (bit == SiblingBit) ||
                HasRelationBit(pair, 3, HalfSiblingBit) != (bit == HalfSiblingBit))
                throw KinshipProblem("새 슬롯에서 두 심의 형제자매 연결을 확인할 수 없습니다.",
                    "The sibling relationship could not be verified in the new slot.");
        }
    }
}
