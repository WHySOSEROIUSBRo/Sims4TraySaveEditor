using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SimsTrayPlanner
{
    internal static class SpecialFamilyLinks
    {
        internal static bool IsSpecial(SimRelationEdit operation)
        {
            return IsGrandparent(operation) || IsParentSiblingSpouse(operation) || IsCousin(operation) ||
                IsSibling(operation) || IsStepSibling(operation) || IsAdoption(operation) ||
                operation == SimRelationEdit.AddParentSibling || operation == SimRelationEdit.RemoveParentSibling;
        }

        internal static bool IsGrandparent(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddGrandparent || operation == SimRelationEdit.RemoveGrandparent;
        }

        internal static bool IsAdding(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddGrandparent || operation == SimRelationEdit.AddParentSibling ||
                operation == SimRelationEdit.AddParentSiblingSpouse || operation == SimRelationEdit.AddCousin ||
                operation == SimRelationEdit.AddSibling || operation == SimRelationEdit.AddStepSibling ||
                operation == SimRelationEdit.AddAdoptedChild || operation == SimRelationEdit.AddAdoptedSibling;
        }

        internal static bool IsParentSiblingSpouse(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddParentSiblingSpouse || operation == SimRelationEdit.RemoveParentSiblingSpouse;
        }

        internal static bool IsCousin(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddCousin || operation == SimRelationEdit.RemoveCousin;
        }

        internal static bool IsSibling(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddSibling || operation == SimRelationEdit.RemoveSibling;
        }

        internal static bool IsStepSibling(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddStepSibling || operation == SimRelationEdit.RemoveStepSibling;
        }

        internal static bool IsAdoptedChild(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddAdoptedChild || operation == SimRelationEdit.RemoveAdoptedChild;
        }

        internal static bool IsAdoptedSibling(SimRelationEdit operation)
        {
            return operation == SimRelationEdit.AddAdoptedSibling || operation == SimRelationEdit.RemoveAdoptedSibling;
        }

        internal static bool IsAdoption(SimRelationEdit operation) { return IsAdoptedChild(operation) || IsAdoptedSibling(operation); }

        internal static SimRelationEdit Opposite(SimRelationEdit operation)
        {
            if (IsAdoptedChild(operation)) return IsAdding(operation) ? SimRelationEdit.RemoveAdoptedChild : SimRelationEdit.AddAdoptedChild;
            if (IsAdoptedSibling(operation)) return IsAdding(operation) ? SimRelationEdit.RemoveAdoptedSibling : SimRelationEdit.AddAdoptedSibling;
            if (IsStepSibling(operation)) return IsAdding(operation) ? SimRelationEdit.RemoveStepSibling : SimRelationEdit.AddStepSibling;
            if (IsSibling(operation)) return IsAdding(operation) ? SimRelationEdit.RemoveSibling : SimRelationEdit.AddSibling;
            if (IsCousin(operation)) return IsAdding(operation) ? SimRelationEdit.RemoveCousin : SimRelationEdit.AddCousin;
            if (IsParentSiblingSpouse(operation)) return IsAdding(operation)
                ? SimRelationEdit.RemoveParentSiblingSpouse : SimRelationEdit.AddParentSiblingSpouse;
            return IsGrandparent(operation)
                ? IsAdding(operation) ? SimRelationEdit.RemoveGrandparent : SimRelationEdit.AddGrandparent
                : IsAdding(operation) ? SimRelationEdit.RemoveParentSibling : SimRelationEdit.AddParentSibling;
        }

        internal static string Role(SimRelationEdit operation, bool maternal, bool fromSubject)
        {
            if (IsAdoptedChild(operation)) return fromSubject ? L("양부모", "Adoptive parent") : L("입양 자녀", "Adopted child");
            if (IsAdoptedSibling(operation)) return fromSubject ? L("입양된 형제자매", "Adopted sibling") : L("형제자매", "Sibling");
            if (IsStepSibling(operation)) return L("의붓형제자매", "Step-sibling");
            if (IsSibling(operation)) return L("형제자매", "Sibling");
            if (IsCousin(operation)) return L("사촌", "First cousin");
            if (IsParentSiblingSpouse(operation)) return fromSubject
                ? maternal ? L("외숙모", "Maternal aunt by marriage") : L("작은어머니", "Paternal aunt by marriage")
                : L("배우자의 조카", "Spouse’s niece or nephew");
            if (IsGrandparent(operation)) return fromSubject
                ? maternal ? L("외조부모", "Maternal grandparent") : L("친조부모", "Paternal grandparent")
                : L("손주", "Grandchild");
            return fromSubject ? maternal ? L("이모·외삼촌", "Maternal aunt or uncle")
                : L("고모·삼촌", "Paternal aunt or uncle") : L("조카", "Niece or nephew");
        }

        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }
    }

    internal static partial class EditorSaveWriter
    {
        // Verified reciprocal bits and graph-only parent records in a game-authored 1.129 save.
        private const ulong GrandparentBit = 8808, GrandchildBit = 8807, ParentSiblingBit = 8829, NiblingBit = 9989;

        private static ulong NodeId(EditorSaveMessage node) { return node.Number(1, 0); }
        private static ulong NativeSimId(EditorSaveMessage sim) { return sim.Number(1, 1); }
        private static bool AnonymousParent(EditorSaveMessage node, IDictionary<ulong, EditorSaveMessage> sims)
        {
            return node != null && node.Number(9, 0) == 1 && !sims.ContainsKey(NodeId(node)) &&
                String.IsNullOrEmpty(node.Text(2)) && String.IsNullOrEmpty(node.Text(3)) &&
                node.Message(5) == null && node.Message(6) == null && node.Number(7, 0) == 0 && node.Message(10) == null;
        }

        private static bool ReciprocalParent(EditorSaveMessage child, EditorSaveMessage parent)
        {
            if (child == null || parent == null) return false;
            var upward = TreeEdge(child, NodeId(parent));
            var downward = TreeEdge(parent, NodeId(child));
            if (upward == null || downward == null || upward.Number(1, 0) != NodeId(child) || downward.Number(1, 0) != NodeId(parent))
                return false;
            ulong childFlags = upward.Number(3, 0), parentFlags = downward.Number(3, 0);
            return (childFlags == TreeParent && parentFlags == TreeChild) ||
                (childFlags == (TreeParent | TreeAdopted) && parentFlags == (TreeChild | TreeAdopted));
        }

        private static ulong? KnownParentSlot(EditorSaveMessage sim, ulong parentId)
        {
            var row = ParentRow(OptionalChild(sim.Message(30), 14), parentId);
            if (row == null) return null;
            ulong code = row.Number(1, 0);
            return code < 2 ? (ulong?)code : null;
        }

        private static Dictionary<ulong, EditorSaveMessage> IndexTree(EditorSaveMessage tree)
        {
            return tree.Messages(1).Where(node => NodeId(node) != 0).GroupBy(NodeId)
                .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single());
        }

        private static IEnumerable<EditorSaveMessage> GraphParents(EditorSaveMessage child, IDictionary<ulong, EditorSaveMessage> nodes)
        {
            foreach (ulong id in TreeRelatives(child, TreeParent).Distinct())
            {
                EditorSaveMessage parent;
                if (nodes.TryGetValue(id, out parent) && ReciprocalParent(child, parent)) yield return parent;
            }
        }

        private static bool CanReadRelative(IDictionary<ulong, EditorSaveMessage> sims, EditorSaveMessage node)
        {
            return node.Number(9, 0) == 0 && sims.ContainsKey(NodeId(node));
        }

        private static IEnumerable<FamilyRelationshipSnapshot> ReadSpecialFamilyRelationships(EditorSaveMessage tree,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            var nodes = IndexTree(tree);
            foreach (var child in nodes.Values.Where(node => CanReadRelative(sims, node)))
            {
                ulong childId = NodeId(child);
                var living = sims[childId];
                var parents = GraphParents(child, nodes).ToArray();
                var occupiedSlots = new HashSet<ulong>(parents.Select(node => KnownParentSlot(living, NodeId(node)))
                    .Where(slot => slot.HasValue).Select(slot => slot.Value));
                foreach (var bridge in parents.Where(node => AnonymousParent(node, sims)).OrderBy(NodeId))
                {
                    ulong? recorded = KnownParentSlot(living, NodeId(bridge));
                    bool maternal = recorded.HasValue ? recorded.Value == 0 : !occupiedSlots.Contains(0);
                    occupiedSlots.Add(maternal ? 0UL : 1UL);
                    var relatives = new HashSet<ulong>();
                    foreach (var lineage in GraphParents(bridge, nodes))
                    {
                        ulong elderId = NodeId(lineage);
                        if (CanReadRelative(sims, lineage) && elderId != childId)
                            yield return new FamilyRelationshipSnapshot { FirstId = childId, SecondId = elderId,
                                Operation = SimRelationEdit.AddGrandparent, Maternal = maternal };
                        foreach (ulong siblingId in TreeRelatives(lineage, TreeChild).Distinct())
                        {
                            EditorSaveMessage sibling;
                            if (siblingId != childId && nodes.TryGetValue(siblingId, out sibling) &&
                                CanReadRelative(sims, sibling) && ReciprocalParent(sibling, lineage) && relatives.Add(siblingId))
                                yield return new FamilyRelationshipSnapshot { FirstId = childId, SecondId = siblingId,
                                    Operation = SimRelationEdit.AddParentSibling, Maternal = maternal };
                        }
                    }
                }
                foreach (var entry in ReadAffinalBranches(child, living, nodes, sims)) yield return entry;
                foreach (var entry in ReadCousinBranches(child, living, nodes, sims)) yield return entry;
            }
        }

        private static ulong ApplySpecialFamilyRelationship(SaveRecords records, EditorSaveMessage subject, EditorSaveMessage relative,
            FamilyRelationshipChange change, byte[] originalSave, HashSet<ulong> reserved)
        {
            var tree = FamilyTree(records);
            ulong subjectId = NativeSimId(subject), relativeId = NativeSimId(relative);
            bool initializeEndpoints = (SpecialFamilyLinks.IsSibling(change.Operation) || SpecialFamilyLinks.IsStepSibling(change.Operation) ||
                SpecialFamilyLinks.IsAdoption(change.Operation)) &&
                SpecialFamilyLinks.IsAdding(change.Operation);
            if (tree == null && initializeEndpoints)
                tree = EnsureChild(EnsureChild(EnsureChild(records.Root.Message(2, true), 8), 62), 1);
            var subjectNode = initializeEndpoints ? EnsureSiblingEndpoint(records, tree, subject) : FindTreeNode(tree, subjectId);
            var relativeNode = initializeEndpoints ? EnsureSiblingEndpoint(records, tree, relative) : FindTreeNode(tree, relativeId);
            if (subjectNode == null || relativeNode == null || subjectNode.Number(9, 0) != 0 || relativeNode.Number(9, 0) != 0)
                throw KinshipProblem("두 심의 활성 족보를 확인할 수 없습니다.", "Both Sims need an active family tree.");
            if (SpecialFamilyLinks.IsSibling(change.Operation))
            {
                ApplySiblingBranch(records, tree, subjectNode, relativeNode, subject, relative, change, originalSave, reserved);
                return 0;
            }
            if (SpecialFamilyLinks.IsStepSibling(change.Operation))
            {
                ApplyStepSiblings(records, tree, subjectNode, relativeNode, subject, relative, change, originalSave, reserved);
                return 0;
            }
            if (SpecialFamilyLinks.IsAdoption(change.Operation))
            {
                ApplyAdoption(records, tree, subjectNode, relativeNode, subject, relative, change, originalSave, reserved);
                return 0;
            }
            if (SpecialFamilyLinks.IsParentSiblingSpouse(change.Operation))
                return ApplyAffinalBranch(records, tree, subjectNode, relativeNode, subject, relative, change, originalSave, reserved);
            if (SpecialFamilyLinks.IsCousin(change.Operation))
            {
                ApplyCousinBranch(records, tree, subjectNode, relativeNode, subject, relative, change, originalSave, reserved);
                return 0;
            }

            bool grandparent = SpecialFamilyLinks.IsGrandparent(change.Operation);
            bool add = SpecialFamilyLinks.IsAdding(change.Operation);
            ulong side = change.Maternal ? 0UL : 1UL;
            var nodes = IndexTree(tree);
            var pair = FindServicePair(records, subjectId, relativeId);
            var bridges = GraphParents(subjectNode, nodes).Where(node => AnonymousParent(node, records.Sims)).ToArray();
            var bridge = bridges.SingleOrDefault(node => KnownParentSlot(subject, NodeId(node)) == side);
            if (!add && bridge == null && bridges.Length == 1 && !KnownParentSlot(subject, NodeId(bridges[0])).HasValue) {
                var recorded = GraphParents(subjectNode, nodes).Select(node => KnownParentSlot(subject, NodeId(node))).ToArray();
                if ((recorded.Contains(0UL) ? 1UL : 0UL) == side) bridge = bridges[0];
            }
            if (bridge != null && TreeRelatives(bridge, TreeChild).Count() != 1)
                throw KinshipProblem("다른 심도 이 부모 가지를 공유합니다. 함께 바뀌는 족보 가지를 먼저 확인하세요.",
                    "Other Sims share this parent branch. Review the family links that would change together.");

            if (add)
            {
                if (HasLegacyRelationship(subject, relativeId) || HasLegacyRelationship(relative, subjectId) ||
                    AreRelatedByBlood(tree, subjectId, relativeId) || HasRomanticKinshipConflict(pair, subject, relative))
                    throw KinshipProblem("두 심의 기존 혈연 또는 연애 관계와 충돌합니다.", "This would conflict with an existing family or romantic relationship.");
                if (grandparent && (!IsAdult(relative) || !IsOlderGeneration(relative, subject)))
                    throw KinshipProblem("조부모로 연결할 심은 중심 심보다 위 연령 단계의 성인이어야 합니다.",
                        "The grandparent must be an adult in an older age group than the center Sim.");
                if (bridge == null)
                {
                    CheckParentSlot(subject, subjectNode, side);
                    bridge = AppendAnonymousParent(tree, originalSave, reserved, subjectId);
                    LinkParentNodes(subjectNode, bridge);
                    WriteKinshipTracker(subject, side, NodeId(bridge));
                }
                if (grandparent) {
                    CheckGraphParentCapacity(bridge);
                    ulong type = (change.Maternal ? 2UL : 4UL) + (relative.Number(7, 0) == 8192 ? 0UL : 1UL);
                    WriteKinshipTracker(subject, type, relativeId);
                    LinkParentNodes(bridge, relativeNode);
                }
                else {
                    var relativeSlot = AvailableParentSlot(relative, relativeNode);
                    var common = GraphParents(bridge, nodes).FirstOrDefault(node => AnonymousParent(node, records.Sims));
                    if (common == null) {
                        CheckGraphParentCapacity(bridge);
                        common = AppendAnonymousParent(tree, originalSave, reserved, subjectId);
                        LinkParentNodes(bridge, common);
                    }
                    LinkParentNodes(relativeNode, common);
                    WriteKinshipTracker(relative, relativeSlot, NodeId(common));
                }
                pair = pair ?? EnsureServicePair(records, subjectId, relativeId);
                ChangeRelationBit(pair, 3, HasMetBit, true);
            }
            else {
                if (bridge == null)
                    throw KinshipProblem("해제할 미확인 부모 가지를 찾지 못했습니다.", "The unknown-parent branch to disconnect could not be matched.");
                if (grandparent) {
                    if (!ReciprocalParent(bridge, relativeNode))
                        throw KinshipProblem("해제할 조부모 연결을 찾지 못했습니다.", "The grandparent link to disconnect could not be matched.");
                    UnlinkParentNodes(bridge, relativeNode);
                    RemoveKinshipTracker(subject, relativeId, false);
                }
                else {
                    var common = GraphParents(bridge, nodes).Where(node => ReciprocalParent(relativeNode, node)).ToArray();
                    if (common.Length == 0 || common.Any(node => !AnonymousParent(node, records.Sims)))
                        throw KinshipProblem("확인된 다른 조상과 연결된 가지입니다. 원래 부모 연결을 먼저 확인하세요.",
                            "This branch shares a known ancestor. Review the original parent links first.");
                    foreach (var ancestor in common)
                    {
                        UnlinkParentNodes(relativeNode, ancestor);
                        RemoveKinshipTracker(relative, NodeId(ancestor), true);
                        RemoveUnusedBridge(tree, bridge, ancestor, null);
                    }
                }
                RemoveUnusedBridge(tree, subjectNode, bridge, subject);
            }
            if (pair != null) {
                ChangeRelationBit(pair, DirectionTo(pair, subjectId), grandparent ? GrandparentBit : ParentSiblingBit, add);
                ChangeRelationBit(pair, DirectionTo(pair, relativeId), grandparent ? GrandchildBit : NiblingBit, add);
            }
            return 0;
        }

        private static bool HasRomanticKinshipConflict(EditorSaveMessage pair, EditorSaveMessage a, EditorSaveMessage b)
        {
            return HasSavedPartner(a, NativeSimId(b)) || HasSavedPartner(b, NativeSimId(a)) ||
                HasRelationBit(pair, 3, MarriedBit) || HasRelationBit(pair, 3, EngagedBit) ||
                HasRelationBit(pair, 3, SteadyBit) || ReadSocialTrack(OptionalChild(pair, 3), RomanceTrack) > 0;
        }

        private static bool HasSavedPartner(EditorSaveMessage sim, ulong partner)
        {
            return sim.Number(15, 1) == partner || sim.Number(68, 1) == partner || HasSteadyPartner(sim, partner);
        }

        private static void CheckGraphParentCapacity(EditorSaveMessage child)
        {
            if (TreeRelatives(child, TreeParent).Count() >= 2)
                throw KinshipProblem("이 족보 가지에 부모가 이미 두 명 연결되어 있습니다.", "This family branch already has two parents.");
        }

        private static void CheckParentSlot(EditorSaveMessage sim, EditorSaveMessage child, ulong side)
        {
            CheckGraphParentCapacity(child);
            var tracker = OptionalChild(sim.Message(30), 14);
            if (tracker != null && tracker.Messages(1).Any(row => row.Number(1, 0) == side))
                throw KinshipProblem("이쪽 부모가 이미 등록되어 있습니다. 기존 부모의 족보 가지에서 연결하세요.",
                    "This parent slot is already filled. Use that parent's branch in the family tree.");
        }

        private static ulong AvailableParentSlot(EditorSaveMessage sim, EditorSaveMessage child)
        {
            var tracker = OptionalChild(sim.Message(30), 14);
            ulong type = tracker != null && tracker.Messages(1).Any(row => row.Number(1, 0) == 0) ? 1UL : 0UL;
            CheckParentSlot(sim, child, type);
            return type;
        }

        private static EditorSaveMessage AppendAnonymousParent(EditorSaveMessage tree, byte[] save, HashSet<ulong> reserved, ulong reference,
            ulong gender = 4096)
        {
            byte[] noTray = new byte[0];
            ulong id;
            using (var random = RandomNumberGenerator.Create())
                id = TrayImport.ReserveId(random, reference & 0xffff000000000000UL, save, noTray, reserved);
            var payload = EditorSaveMessage.Parse(new byte[0]);
            payload.SetNumber(1, 0, id);
            payload.SetNumber(8, 0, gender);
            payload.SetNumber(9, 0, 1);
            tree.AppendMessage(1, payload);
            return tree.Messages(1).Last();
        }

        private static void LinkParentNodes(EditorSaveMessage child, EditorSaveMessage parent)
        {
            AddTreeEdge(child, NodeId(child), NodeId(parent), TreeParent);
            AddTreeEdge(parent, NodeId(parent), NodeId(child), TreeChild);
        }

        private static void UnlinkParentNodes(EditorSaveMessage child, EditorSaveMessage parent)
        {
            child.RemoveMessage(4, TreeEdge(child, NodeId(parent)));
            parent.RemoveMessage(4, TreeEdge(parent, NodeId(child)));
        }

        private static void WriteKinshipTracker(EditorSaveMessage sim, ulong type, ulong id)
        {
            var tracker = EnsureChild(EnsureChild(sim, 30), 14);
            if (tracker.Messages(1).Any(row => row.Number(1, 0) == type))
                throw KinshipProblem("이쪽 족보에 같은 자리가 이미 사용 중입니다.", "This place in the family tree is already taken.");
            var entry = EditorSaveMessage.Parse(new byte[0]);
            entry.SetNumber(1, 0, type);
            entry.SetNumber(2, 0, id);
            tracker.AppendMessage(1, entry);
        }

        private static void RemoveKinshipTracker(EditorSaveMessage sim, ulong id, bool parent)
        {
            var tracker = OptionalChild(sim.Message(30), 14);
            if (tracker == null) return;
            foreach (var row in tracker.Messages(1).Where(row => row.Number(2, 0) == id &&
                (parent ? IsParentRow(row) : row.Number(1, 0) >= 2 && row.Number(1, 0) <= 5)).ToArray())
                tracker.RemoveMessage(1, row);
        }

        private static void RemoveUnusedBridge(EditorSaveMessage tree, EditorSaveMessage child, EditorSaveMessage bridge,
            EditorSaveMessage childSim)
        {
            if (bridge.Messages(4).Count() != 1 || !ReciprocalParent(child, bridge)) return;
            UnlinkParentNodes(child, bridge);
            if (childSim != null) RemoveKinshipTracker(childSim, NodeId(bridge), true);
            tree.RemoveMessage(1, bridge);
        }

        private static void VerifySpecialFamilyRelationship(SaveRecords records, FamilyRelationshipSnapshot expected)
        {
            if (SpecialFamilyLinks.IsAdoption(expected.Operation))
            {
                VerifyAdoption(records, FamilyTree(records), expected);
                return;
            }
            if (SpecialFamilyLinks.IsSibling(expected.Operation))
            {
                VerifySiblingBranch(records, expected);
                return;
            }
            if (SpecialFamilyLinks.IsStepSibling(expected.Operation))
            {
                VerifyStepSiblings(records, FamilyTree(records), expected);
                return;
            }
            if (SpecialFamilyLinks.IsParentSiblingSpouse(expected.Operation))
            {
                VerifyAffinalBranch(records, expected);
                return;
            }
            if (SpecialFamilyLinks.IsCousin(expected.Operation))
            {
                VerifyCousinBranch(records, expected);
                return;
            }
            bool add = SpecialFamilyLinks.IsAdding(expected.Operation);
            bool grandparent = SpecialFamilyLinks.IsGrandparent(expected.Operation);
            var tree = FamilyTree(records);
            var pair = FindServicePair(records, expected.FirstId, expected.SecondId);
            var nodes = IndexTree(tree);
            var subject = nodes[expected.FirstId];
            var relative = nodes[expected.SecondId];
            var subjectSim = records.Sims[expected.FirstId];
            var knownParents = GraphParents(subject, nodes).ToArray();
            var lineage = knownParents.Where(node => AnonymousParent(node, records.Sims) &&
                (KnownParentSlot(subjectSim, NodeId(node)) == (expected.Maternal ? 0UL : 1UL) ||
                    !KnownParentSlot(subjectSim, NodeId(node)).HasValue))
                .SelectMany(node => GraphParents(node, nodes));
            bool linked = lineage.Any(node => grandparent ? NodeId(node) == expected.SecondId : ReciprocalParent(relative, node));
            if (linked != add || (pair != null && (HasRelationBit(pair, DirectionTo(pair, expected.FirstId),
                    grandparent ? GrandparentBit : ParentSiblingBit) != add || HasRelationBit(pair, DirectionTo(pair, expected.SecondId),
                    grandparent ? GrandchildBit : NiblingBit) != add)) || (add && pair == null))
                throw KinshipProblem("특수 혈연의 족보와 관계 표시를 새 슬롯에서 다시 확인할 수 없습니다.",
                    "The family tree and special relationship could not be verified in the new slot.");
        }

        private static InvalidDataException KinshipProblem(string ko, string en)
        {
            return new InvalidDataException(EditorLocale.Text(ko, en));
        }
    }
}
