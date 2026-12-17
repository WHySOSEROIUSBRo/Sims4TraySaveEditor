using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private const ulong StepSiblingBit = 8824;

        private sealed class StepSiblingBranch
        {
            internal EditorSaveMessage FirstParent, SecondParent, SecondChild;
        }

        private static IEnumerable<StepSiblingBranch> FindStepSiblings(EditorSaveMessage child,
            IDictionary<ulong, EditorSaveMessage> nodes, IDictionary<ulong, EditorSaveMessage> sims)
        {
            if (child == null) yield break;
            var parents = GraphParents(child, nodes).ToArray();
            var parentIds = new HashSet<ulong>(parents.Select(NodeId));
            foreach (var parent in parents)
            foreach (var spouseId in TreeRelatives(parent, TreeSpouse))
            {
                EditorSaveMessage spouse;
                if (parentIds.Contains(spouseId) || !nodes.TryGetValue(spouseId, out spouse) || !ReciprocalSpouse(parent, spouse))
                    continue;
                foreach (var relativeId in TreeRelatives(spouse, TreeChild))
                {
                    EditorSaveMessage relative;
                    if (relativeId != NodeId(child) && sims.ContainsKey(relativeId) && nodes.TryGetValue(relativeId, out relative) &&
                        ReciprocalParent(relative, spouse) && !GraphParents(relative, nodes).Any(ancestor => parentIds.Contains(NodeId(ancestor))))
                        yield return new StepSiblingBranch { FirstParent = parent, SecondParent = spouse, SecondChild = relative };
                }
            }
        }

        private static bool CanDisconnectStepBranch(StepSiblingBranch branch, EditorSaveMessage firstChild,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            return IsPrivateAnonymousParent(branch.FirstParent, NodeId(firstChild), sims) &&
                IsPrivateAnonymousParent(branch.SecondParent, NodeId(branch.SecondChild), sims) &&
                branch.FirstParent.Messages(4).Count() == 2 && branch.SecondParent.Messages(4).Count() == 2 &&
                KnownParentSlot(sims[NodeId(firstChild)], NodeId(branch.FirstParent)).HasValue &&
                KnownParentSlot(sims[NodeId(branch.SecondChild)], NodeId(branch.SecondParent)).HasValue;
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadStepSiblings(EditorSaveMessage tree,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            var nodes = IndexTree(tree);
            foreach (var child in nodes.Values.Where(node => CanReadRelative(sims, node)))
            foreach (var group in FindStepSiblings(child, nodes, sims).Where(branch => NodeId(child) < NodeId(branch.SecondChild))
                .GroupBy(branch => NodeId(branch.SecondChild)))
                yield return new FamilyRelationshipSnapshot { FirstId = NodeId(child), SecondId = group.Key,
                    Operation = SimRelationEdit.AddStepSibling, IsDerived = group.Count(branch => CanDisconnectStepBranch(branch, child, sims)) != 1 };
        }

        private static void ApplyStepSiblings(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage subjectNode,
            EditorSaveMessage relativeNode, EditorSaveMessage subject, EditorSaveMessage relative, FamilyRelationshipChange edit,
            byte[] originalSave, HashSet<ulong> reserved)
        {
            ulong subjectId = NodeId(subjectNode), relativeId = NodeId(relativeNode);
            var pair = FindServicePair(records, subjectId, relativeId);
            var nodes = IndexTree(tree);
            CheckSiblingParentRecords(subject, subjectNode, nodes);
            CheckSiblingParentRecords(relative, relativeNode, nodes);
            var branches = FindStepSiblings(subjectNode, nodes, records.Sims)
                .Where(branch => NodeId(branch.SecondChild) == relativeId).ToArray();
            if (!SpecialFamilyLinks.IsAdding(edit.Operation))
            {
                var removable = branches.Where(branch => CanDisconnectStepBranch(branch, subjectNode, records.Sims)).Take(2).ToArray();
                if (removable.Length != 1)
                    throw KinshipProblem("기록된 부모의 혼인으로 이어진 관계입니다. 부모의 혼인 가지에서 확인하세요.",
                        "This relationship follows a recorded marriage. Review it on the parents’ marriage branch.");
                var removed = removable[0];
                removed.FirstParent.RemoveMessage(4, TreeEdge(removed.FirstParent, NodeId(removed.SecondParent)));
                removed.SecondParent.RemoveMessage(4, TreeEdge(removed.SecondParent, NodeId(removed.FirstParent)));
                UpdateSiblingBits(records, tree, subjectId, NodeId(removed.FirstParent), false);
                RemoveUnusedBridge(tree, subjectNode, removed.FirstParent, subject);
                UpdateSiblingBits(records, tree, relativeId, NodeId(removed.SecondParent), false);
                RemoveUnusedBridge(tree, relativeNode, removed.SecondParent, relative);
                if (pair != null && branches.Length == 1) ChangeRelationBit(pair, 3, StepSiblingBit, false);
                return;
            }

            if (HasLegacyRelationship(subject, relativeId) || HasLegacyRelationship(relative, subjectId) ||
                AreRelatedByBlood(tree, subjectId, relativeId) || HasRomanticKinshipConflict(pair, subject, relative))
                throw KinshipProblem("기존 혈연이나 연애 관계와 충돌해 의붓형제자매로 연결할 수 없습니다.",
                    "An existing blood or romantic relationship prevents this stepsibling link.");

            if (branches.Length == 0)
            {
                ulong firstSide = AvailableParentSlot(subject, subjectNode), secondSide = AvailableParentSlot(relative, relativeNode);
                var firstParent = AttachStepParent(records, tree, subjectNode, subject, firstSide, originalSave, reserved);
                var secondParent = AttachStepParent(records, tree, relativeNode, relative, secondSide, originalSave, reserved);
                AddTreeEdge(firstParent, NodeId(firstParent), NodeId(secondParent), TreeSpouse);
                AddTreeEdge(secondParent, NodeId(secondParent), NodeId(firstParent), TreeSpouse);
            }
            pair = pair ?? EnsureServicePair(records, subjectId, relativeId);
            ChangeRelationBit(pair, 3, HasMetBit, true);
            ChangeRelationBit(pair, 3, StepSiblingBit, true);
        }

        private static EditorSaveMessage AttachStepParent(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage child,
            EditorSaveMessage sim, ulong side, byte[] save, HashSet<ulong> reserved)
        {
            var parent = AppendAnonymousParent(tree, save, reserved, NodeId(child), side == 0 ? 8192UL : 4096UL);
            UpdateSiblingBits(records, tree, NodeId(child), NodeId(parent), true);
            LinkParentNodes(child, parent);
            WriteKinshipTracker(sim, side, NodeId(parent));
            return parent;
        }

        private static void VerifyStepSiblings(SaveRecords records, EditorSaveMessage tree, FamilyRelationshipSnapshot expected)
        {
            var nodes = IndexTree(tree);
            var first = nodes[expected.FirstId];
            var matches = FindStepSiblings(first, nodes, records.Sims).Where(branch => NodeId(branch.SecondChild) == expected.SecondId).ToArray();
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            bool valid = SpecialFamilyLinks.IsAdding(expected.Operation) ? matches.Length > 0 :
                !matches.Any(branch => CanDisconnectStepBranch(branch, first, records.Sims));
            if (!valid || HasRelationBit(pair, 3, StepSiblingBit) != (matches.Length > 0))
                throw KinshipProblem("새 슬롯에서 의붓형제자매 연결을 확인할 수 없습니다.",
                    "Could not verify the stepsibling relationship in the new slot.");
        }
    }
}
