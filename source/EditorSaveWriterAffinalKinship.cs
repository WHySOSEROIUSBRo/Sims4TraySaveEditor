using System;
using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        // The game classifies this as a unidirectional bit and assigns it to each living endpoint.
        private const ulong ParentSiblingSpouseBit = 474025;

        private sealed class AffinalBranch
        {
            public EditorSaveMessage Grandparent, Uncle, Aunt;
        }

        private static bool ReciprocalSpouse(EditorSaveMessage left, EditorSaveMessage right)
        {
            var forward = TreeEdge(left, NodeId(right));
            var reverse = TreeEdge(right, NodeId(left));
            return forward != null && reverse != null && forward.Number(1, 0) == NodeId(left) &&
                reverse.Number(1, 0) == NodeId(right) && forward.Number(3, 0) == TreeSpouse && reverse.Number(3, 0) == TreeSpouse;
        }

        private static IEnumerable<AffinalBranch> AffinalBranches(EditorSaveMessage parent, IDictionary<ulong, EditorSaveMessage> nodes,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            foreach (var grandparent in GraphParents(parent, nodes))
            foreach (ulong uncleId in TreeRelatives(grandparent, TreeChild).Where(id => id != NodeId(parent)).Distinct())
            {
                EditorSaveMessage uncle;
                if (!nodes.TryGetValue(uncleId, out uncle) || !AnonymousParent(uncle, sims) ||
                    !ReciprocalParent(uncle, grandparent) || uncle.Messages(4).Count() != 2) continue;
                foreach (ulong auntId in TreeRelatives(uncle, TreeSpouse).Distinct())
                {
                    EditorSaveMessage aunt;
                    if (nodes.TryGetValue(auntId, out aunt) && CanReadRelative(sims, aunt) && ReciprocalSpouse(uncle, aunt))
                        yield return new AffinalBranch { Grandparent = grandparent, Uncle = uncle, Aunt = aunt };
                }
            }
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadAffinalBranches(EditorSaveMessage child, EditorSaveMessage childSim,
            IDictionary<ulong, EditorSaveMessage> nodes, IDictionary<ulong, EditorSaveMessage> sims)
        {
            var emitted = new HashSet<Tuple<ulong, ulong>>();
            foreach (var parent in GraphParents(child, nodes))
            {
                ulong? side = KnownParentSlot(childSim, NodeId(parent));
                if (!side.HasValue) continue;
                foreach (var branch in AffinalBranches(parent, nodes, sims))
                {
                    ulong auntId = NodeId(branch.Aunt);
                    if (auntId != NodeId(child) && emitted.Add(Tuple.Create(auntId, side.Value)))
                        yield return new FamilyRelationshipSnapshot { FirstId = NodeId(child), SecondId = auntId,
                            Operation = SimRelationEdit.AddParentSiblingSpouse, Maternal = side == 0 };
                }
            }
        }

        private static ulong ApplyAffinalBranch(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage child, EditorSaveMessage aunt,
            EditorSaveMessage childSim, EditorSaveMessage auntSim, FamilyRelationshipChange edit, byte[] save, HashSet<ulong> reserved)
        {
            ulong childId = NodeId(child), auntId = NodeId(aunt), side = edit.Maternal ? 0UL : 1UL;
            var nodes = IndexTree(tree);
            var parent = SingleRelationship(GraphParents(child, nodes).Where(node => KnownParentSlot(childSim, NodeId(node)) == side));
            var pair = FindServicePair(records, childId, auntId);
            if (!SpecialFamilyLinks.IsAdding(edit.Operation))
                return RemoveAffinalBranch(records, tree, child, childSim, aunt, parent, nodes, pair);

            var steady = auntSim.Message(72);
            if (!IsAdult(auntSim) || auntSim.Number(7, 0) != 8192 || auntSim.Number(15, 1) != 0 || auntSim.Number(68, 1) != 0 ||
                (steady != null && steady.FixedIds(1).Any(id => id != 0)) || TreeRelatives(aunt, TreeSpouse | 8 | 16).Any())
                throw KinshipProblem("작은어머니로 지정할 성인 여성 심에게 배우자·약혼자·연인이 없어야 합니다.",
                    "Choose an adult woman with no existing spouse, fiancé, or steady partner.");
            if (HasLegacyRelationship(childSim, auntId) || HasLegacyRelationship(auntSim, childId) ||
                AreRelatedByBlood(tree, childId, auntId) || HasRomanticKinshipConflict(pair, childSim, auntSim) ||
                HasAffinalBit(pair, childId) || HasAffinalBit(pair, auntId))
                throw KinshipProblem("두 심의 기존 혈연·인척 또는 연애 관계를 먼저 확인해 주세요.",
                    "Review the Sims’ existing blood, in-law, or romantic relationship before creating this link.");

            if (parent == null)
            {
                CheckParentSlot(childSim, child, side);
                parent = AppendAnonymousParent(tree, save, reserved, childId, side == 0 ? 8192UL : 4096UL);
                LinkParentNodes(child, parent);
                WriteKinshipTracker(childSim, side, NodeId(parent));
            }
            // Attaching to an existing shared parent would change every child’s kinship too. A separate
            // editable branch can be created only when its effect is limited to the chosen Sim.
            if (TreeRelatives(parent, TreeChild).Count() != 1)
                throw KinshipProblem("다른 심도 이 부모를 공유합니다. 함께 영향받는 가족의 연결을 먼저 확인해 주세요.",
                    "Other Sims share this parent. Review the relatives who would also inherit this marriage link.");
            var ancestors = GraphParents(parent, nodes).ToArray();
            var grandparent = ancestors.FirstOrDefault(node => AnonymousParent(node, records.Sims));
            if (grandparent == null)
            {
                if (AnonymousParent(parent, records.Sims))
                {
                    CheckGraphParentCapacity(parent);
                    grandparent = AppendAnonymousParent(tree, save, reserved, childId);
                    LinkParentNodes(parent, grandparent);
                }
                else
                {
                    var verified = ancestors.Where(node => CanReadRelative(records.Sims, node) &&
                        TreeRelatives(node, TreeChild).SequenceEqual(new[] { NodeId(parent) })).ToArray();
                    if (verified.Length != 1)
                        throw KinshipProblem("등록된 부모 쪽에서 다른 가구에 영향 없이 사용할 조부모 한 명을 확인할 수 없습니다.",
                            "Could not identify one existing grandparent whose branch can be used without affecting other households.");
                    grandparent = verified[0];
                }
            }
            var uncle = AppendAnonymousParent(tree, save, reserved, childId);
            LinkParentNodes(uncle, grandparent);
            AddTreeEdge(uncle, NodeId(uncle), auntId, TreeSpouse);
            AddTreeEdge(aunt, auntId, NodeId(uncle), TreeSpouse);

            pair = pair ?? EnsureServicePair(records, childId, auntId);
            ChangeRelationBit(pair, 3, HasMetBit, true);
            ChangeRelationBit(pair, DirectionTo(pair, childId), ParentSiblingSpouseBit, true);
            ChangeRelationBit(pair, DirectionTo(pair, auntId), ParentSiblingSpouseBit, true);
            return CanReadRelative(records.Sims, grandparent) ? NodeId(grandparent) : 0;
        }

        private static ulong RemoveAffinalBranch(SaveRecords records, EditorSaveMessage tree, EditorSaveMessage child,
            EditorSaveMessage childSim, EditorSaveMessage aunt, EditorSaveMessage parent,
            IDictionary<ulong, EditorSaveMessage> nodes, EditorSaveMessage pair)
        {
            var branches = parent == null ? new AffinalBranch[0] : AffinalBranches(parent, nodes, records.Sims)
                .Where(candidate => NodeId(candidate.Aunt) == NodeId(aunt)).Take(2).ToArray();
            if (branches.Length != 1 || TreeRelatives(parent, TreeChild).Count() != 1)
                throw KinshipProblem("해제할 수 있는 익명 혼인 가지 하나를 확인할 수 없습니다.",
                    "Could not identify one anonymous marriage branch that can be disconnected safely.");
            var branch = branches[0];
            branch.Uncle.RemoveMessage(4, TreeEdge(branch.Uncle, NodeId(aunt)));
            aunt.RemoveMessage(4, TreeEdge(aunt, NodeId(branch.Uncle)));
            UnlinkParentNodes(branch.Uncle, branch.Grandparent);
            tree.RemoveMessage(1, branch.Uncle);
            if (AnonymousParent(parent, records.Sims) && AnonymousParent(branch.Grandparent, records.Sims))
                RemoveUnusedBridge(tree, parent, branch.Grandparent, null);
            if (AnonymousParent(parent, records.Sims)) RemoveUnusedBridge(tree, child, parent, childSim);
            if (pair != null)
            {
                ChangeRelationBit(pair, DirectionTo(pair, NodeId(child)), ParentSiblingSpouseBit, false);
                ChangeRelationBit(pair, DirectionTo(pair, NodeId(aunt)), ParentSiblingSpouseBit, false);
            }
            return CanReadRelative(records.Sims, branch.Grandparent) ? NodeId(branch.Grandparent) : 0;
        }

        private static bool HasAffinalBit(EditorSaveMessage pair, ulong owner)
        {
            return pair != null && HasRelationBit(pair, DirectionTo(pair, owner), ParentSiblingSpouseBit);
        }

        private static bool HasAnonymousMarriage(SaveRecords records, EditorSaveMessage tree, ulong simId)
        {
            return TreeRelatives(FindTreeNode(tree, simId), TreeSpouse)
                .Any(id => !records.Sims.ContainsKey(id) && AnonymousParent(FindTreeNode(tree, id), records.Sims));
        }

        private static void VerifyAffinalBranch(SaveRecords records, FamilyRelationshipSnapshot expected)
        {
            bool added = SpecialFamilyLinks.IsAdding(expected.Operation);
            var tree = FamilyTree(records);
            var nodes = IndexTree(tree);
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            bool linked = ReadAffinalBranches(nodes[expected.FirstId], records.Sims[expected.FirstId], nodes, records.Sims)
                .Any(branch => branch.SecondId == expected.SecondId && branch.Maternal == expected.Maternal);
            if (linked != added || HasAffinalBit(pair, expected.FirstId) != added || HasAffinalBit(pair, expected.SecondId) != added ||
                (added && records.Sims[expected.SecondId].Number(15, 1) != 0))
                throw KinshipProblem("다시 읽은 세이브에서 작은어머니의 족보와 인척 관계를 확인할 수 없습니다.",
                    "The anonymous marriage and in-law relationship could not be verified in the new slot.");
        }
    }
}
