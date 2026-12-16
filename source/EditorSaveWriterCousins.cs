using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        // The game stores this grade of kinship as a single shared relationship bit.
        private const ulong CousinBit = 8826;

        private sealed class CousinBranch
        {
            public EditorSaveMessage FirstParent, SecondParent, Grandparent, Second;
            public bool Maternal;
        }

        private static bool IsPrivateAnonymousParent(EditorSaveMessage parent, ulong childId,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            return AnonymousParent(parent, sims) && TreeRelatives(parent, TreeChild).SequenceEqual(new[] { childId });
        }

        private static IEnumerable<CousinBranch> CousinBranches(EditorSaveMessage first, EditorSaveMessage firstSim,
            IDictionary<ulong, EditorSaveMessage> nodes, IDictionary<ulong, EditorSaveMessage> sims)
        {
            ulong firstId = NodeId(first);
            foreach (var firstParent in GraphParents(first, nodes).Where(parent => IsPrivateAnonymousParent(parent, firstId, sims)))
            {
                ulong? side = KnownParentSlot(firstSim, NodeId(firstParent));
                if (!side.HasValue) continue;
                foreach (var grandparent in GraphParents(firstParent, nodes).Where(node => AnonymousParent(node, sims) && node.Messages(4).Count() == 2))
                {
                    var parents = TreeRelatives(grandparent, TreeChild).Where(id => id != NodeId(firstParent)).ToArray();
                    EditorSaveMessage secondParent, second;
                    if (parents.Length != 1 || !nodes.TryGetValue(parents[0], out secondParent) || !ReciprocalParent(secondParent, grandparent)) continue;
                    var children = TreeRelatives(secondParent, TreeChild).ToArray();
                    if (children.Length != 1 || children[0] == firstId || !nodes.TryGetValue(children[0], out second) ||
                        !IsPrivateAnonymousParent(secondParent, children[0], sims) || !CanReadRelative(sims, second) ||
                        !ReciprocalParent(second, secondParent) || !KnownParentSlot(sims[children[0]], NodeId(secondParent)).HasValue) continue;
                    yield return new CousinBranch { FirstParent = firstParent, SecondParent = secondParent, Grandparent = grandparent,
                        Second = second, Maternal = side.Value == 0 };
                }
            }
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadCousinBranches(EditorSaveMessage first, EditorSaveMessage firstSim,
            IDictionary<ulong, EditorSaveMessage> nodes, IDictionary<ulong, EditorSaveMessage> sims)
        {
            ulong firstId = NodeId(first);
            foreach (var branch in CousinBranches(first, firstSim, nodes, sims).Where(branch => firstId < NodeId(branch.Second))
                .GroupBy(branch => NodeId(branch.Second)).Where(group => group.Count() == 1).Select(group => group.Single()))
                yield return new FamilyRelationshipSnapshot { FirstId = firstId, SecondId = NodeId(branch.Second),
                    Operation = SimRelationEdit.AddCousin, Maternal = branch.Maternal };
        }

        private static bool TryCousinParent(EditorSaveMessage child, EditorSaveMessage childSim, ulong side,
            IDictionary<ulong, EditorSaveMessage> nodes, IDictionary<ulong, EditorSaveMessage> sims, out EditorSaveMessage parent)
        {
            parent = SingleRelationship(GraphParents(child, nodes).Where(node => KnownParentSlot(childSim, NodeId(node)) == side));
            if (parent != null)
                // A preexisting parent needs another retained connection so removing the cousin
                // can safely prune an orphan without removing an original placeholder.
                return IsPrivateAnonymousParent(parent, NodeId(child), sims) && parent.Messages(4).Count() > 1 &&
                    TreeRelatives(parent, TreeParent).Count() < 2;
            var tracker = OptionalChild(childSim.Message(30), 14);
            return TreeRelatives(child, TreeParent).Count() < 2 && (tracker == null ||
                (tracker.Messages(1).Count(IsParentRow) < 2 && !tracker.Messages(1).Any(row => row.Number(1, 0) == side)));
        }

        private static EditorSaveMessage AttachCousinParent(EditorSaveMessage tree, EditorSaveMessage child, EditorSaveMessage childSim,
            ulong side, byte[] save, HashSet<ulong> reserved)
        {
            var parent = AppendAnonymousParent(tree, save, reserved, NodeId(child), side == 0 ? 8192UL : 4096UL);
            LinkParentNodes(child, parent);
            WriteKinshipTracker(childSim, side, NodeId(parent));
            return parent;
        }

        private static void ApplyCousinBranch(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage first, EditorSaveMessage second,
            EditorSaveMessage firstSim, EditorSaveMessage secondSim, FamilyRelationshipChange edit, byte[] save, HashSet<ulong> reserved)
        {
            ulong firstId = NodeId(first), secondId = NodeId(second), side = edit.Maternal ? 0UL : 1UL;
            var nodes = IndexTree(tree);
            var pair = FindServicePair(records, firstId, secondId);
            if (!SpecialFamilyLinks.IsAdding(edit.Operation))
            {
                var matches = CousinBranches(first, firstSim, nodes, records.Sims)
                    .Where(candidate => NodeId(candidate.Second) == secondId).Take(2).ToArray();
                if (matches.Length != 1)
                    throw KinshipProblem("해제할 수 있는 사촌의 공통 조부모 가지를 찾을 수 없습니다.",
                        "Could not find one private common-grandparent branch to disconnect.");
                var match = matches[0];
                UnlinkParentNodes(match.FirstParent, match.Grandparent);
                UnlinkParentNodes(match.SecondParent, match.Grandparent);
                tree.RemoveMessage(1, match.Grandparent);
                RemoveUnusedBridge(tree, first, match.FirstParent, firstSim);
                RemoveUnusedBridge(tree, second, match.SecondParent, secondSim);
                if (pair != null) ChangeRelationBit(pair, 3, CousinBit, false);
                return;
            }

            if (HasLegacyRelationship(firstSim, secondId) || HasLegacyRelationship(secondSim, firstId) ||
                AreRelatedByBlood(tree, firstId, secondId) || HasRomanticKinshipConflict(pair, firstSim, secondSim) ||
                HasAffinalBit(pair, firstId) || HasAffinalBit(pair, secondId) || HasRelationBit(pair, 3, CousinBit))
                throw KinshipProblem("두 심의 기존 혈연·인척 또는 연애 관계를 먼저 확인해 주세요.",
                    "Review these Sims’ existing family, in-law, or romantic relationship before linking them as cousins.");

            EditorSaveMessage firstParent, secondParent;
            if (!TryCousinParent(first, firstSim, side, nodes, records.Sims, out firstParent))
                throw KinshipProblem("중심 심의 이쪽 부모 가지에는 익명 부모를 연결할 자리가 없습니다.",
                    "The center Sim’s parent branch on this side has no available place for the anonymous link.");
            ulong otherSide = side;
            if (!TryCousinParent(second, secondSim, otherSide, nodes, records.Sims, out secondParent))
            {
                otherSide = 1 - side;
                if (!TryCousinParent(second, secondSim, otherSide, nodes, records.Sims, out secondParent))
                    throw KinshipProblem("선택한 심의 부모 가지에는 익명 부모를 연결할 자리가 없습니다.",
                        "The selected Sim has no available parent branch for the anonymous link.");
            }
            firstParent = firstParent ?? AttachCousinParent(tree, first, firstSim, side, save, reserved);
            secondParent = secondParent ?? AttachCousinParent(tree, second, secondSim, otherSide, save, reserved);
            var grandparent = AppendAnonymousParent(tree, save, reserved, firstId);
            LinkParentNodes(firstParent, grandparent);
            LinkParentNodes(secondParent, grandparent);

            pair = pair ?? EnsureServicePair(records, firstId, secondId);
            ChangeRelationBit(pair, 3, HasMetBit, true);
            ChangeRelationBit(pair, 3, CousinBit, true);
        }

        private static void VerifyCousinBranch(SaveRecords records, FamilyRelationshipSnapshot expected)
        {
            bool adding = SpecialFamilyLinks.IsAdding(expected.Operation);
            var nodes = IndexTree(FamilyTree(records));
            bool linked = CousinBranches(nodes[expected.FirstId], records.Sims[expected.FirstId], nodes, records.Sims)
                .Any(branch => NodeId(branch.Second) == expected.SecondId && (!adding || branch.Maternal == expected.Maternal));
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            if (linked != adding || HasRelationBit(pair, 3, CousinBit) != adding)
                throw KinshipProblem("다시 읽은 세이브에서 사촌의 공통 조부모와 관계를 확인할 수 없습니다.",
                    "The cousin relationship and its common grandparent could not be verified in the new slot.");
        }
    }
}
