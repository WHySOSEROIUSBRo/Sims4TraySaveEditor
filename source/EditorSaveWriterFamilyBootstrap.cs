using System;
using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static bool IsPreliveFamilySource(EditorSaveMessage root)
        {
            var slot = root.Message(2, true);
            var gameplay = slot.Message(8);
            return slot.Number(11, 0) == 0 && slot.Number(5, 1) == 0 &&
                (gameplay == null || gameplay.Number(1, 0) == 0) && root.Message(3, true).Text(10) == SupportedBuild;
        }

        private static EditorSaveMessage ReadPreliveFamilyTree(EditorSaveMessage root, EditorSaveMessage current,
            IDictionary<ulong, EditorSaveMessage> sims)
        {
            if ((current != null && !current.IsEmpty) || !IsPreliveFamilySource(root)) return current;

            // The game's pre-live template has real Sim IDs, legacy mother/father and spouse
            // fields, but no family service graph until play starts. Copy only confirmed links.
            var tree = EditorSaveMessage.Parse(new byte[0]);
            foreach (var pair in sims.OrderBy(pair => pair.Key))
            {
                var sim = pair.Value;
                ulong gender = sim.Number(7, 0);
                if ((gender != 4096 && gender != 8192) || String.IsNullOrWhiteSpace(sim.Text(5))) continue;
                tree.AppendMessage(1, NewFamilyNode(sim));
            }
            var nodes = IndexTree(tree);
            var legacyParents = new Dictionary<ulong, EditorSaveMessage[]>();
            foreach (var child in nodes.Values)
            {
                ulong childId = NodeId(child);
                var genealogy = OptionalChild(sims[childId].Message(30), 14);
                if (genealogy == null) continue;
                var parents = genealogy.Messages(1).Where(row => row.Number(1, 0) < 2).ToArray();
                if (parents.Length > 2 || parents.GroupBy(row => row.Number(1, 0)).Any(group => group.Count() != 1) ||
                    parents.GroupBy(row => row.Number(2, 0)).Any(group => group.Count() != 1)) continue;
                legacyParents.Add(childId, parents);
            }

            // Stock examples such as the Behrs retain one shared deceased parent ID in the
            // legacy tracker while the real Sim record is absent. The live graph uses a blank
            // culled node. Keep that identity only for nonconflicting shared parent records.
            var otherIds = new HashSet<ulong>(root.Messages(5).Select(row => row.Number(2, 1))
                .Concat(root.Messages(7).Select(row => row.Number(1, 1))));
            var sharedUnknownParents = legacyParents.SelectMany(pair => pair.Value.Select(row => new {
                Child = pair.Key, Parent = row.Number(2, 0), Side = row.Number(1, 0)
            })).Where(link => link.Parent != 0 && !sims.ContainsKey(link.Parent) && !otherIds.Contains(link.Parent))
                .GroupBy(link => link.Parent);
            foreach (var shared in sharedUnknownParents)
            {
                if (shared.Count() < 2 || shared.Select(link => link.Side).Distinct().Count() != 1 ||
                    shared.Any(link => !CanEditRelationshipOf(sims[link.Child]))) continue;
                var parent = EditorSaveMessage.Parse(new byte[0]);
                parent.SetNumber(1, 0, shared.Key);
                parent.SetNumber(8, 0, 4096);
                parent.SetNumber(9, 0, 1);
                tree.AppendMessage(1, parent);
                nodes.Add(shared.Key, tree.Messages(1).Last());
            }

            foreach (var pair in legacyParents)
            {
                ulong childId = pair.Key;
                var child = nodes[childId];
                foreach (var link in pair.Value)
                {
                    ulong parentId = link.Number(2, 0);
                    EditorSaveMessage parent;
                    if (parentId != childId && nodes.TryGetValue(parentId, out parent) &&
                        TreeEdge(child, parentId) == null && TreeEdge(parent, childId) == null &&
                        !HasAncestor(parent, childId, nodes))
                        LinkParentNodes(child, parent);
                }
            }

            foreach (var node in nodes.Values)
            {
                ulong id = NodeId(node);
                if (!sims.ContainsKey(id)) continue;
                ulong spouseId = sims[id].Number(15, 1);
                EditorSaveMessage spouse;
                if (spouseId <= id || !sims.ContainsKey(spouseId) || !nodes.TryGetValue(spouseId, out spouse) || sims[spouseId].Number(15, 1) != id ||
                    TreeEdge(node, spouseId) != null || TreeEdge(spouse, id) != null) continue;
                AddTreeEdge(node, id, spouseId, TreeSpouse);
                AddTreeEdge(spouse, spouseId, id, TreeSpouse);
            }
            return nodes.Count == 0 ? current : tree;
        }

        private static bool HasAncestor(EditorSaveMessage node, ulong target, IDictionary<ulong, EditorSaveMessage> nodes)
        {
            var visited = new HashSet<ulong>();
            var pending = new Stack<EditorSaveMessage>();
            pending.Push(node);
            while (pending.Count != 0)
            {
                var current = pending.Pop();
                ulong id = NodeId(current);
                if (id == target) return true;
                if (!visited.Add(id)) continue;
                foreach (var parent in GraphParents(current, nodes)) pending.Push(parent);
            }
            return false;
        }

        private static EditorSaveMessage NewFamilyNode(EditorSaveMessage sim)
        {
            var node = EditorSaveMessage.Parse(new byte[0]);
            node.SetNumber(1, 0, NativeSimId(sim));
            node.SetText(2, sim.Text(5));
            node.SetText(3, sim.Text(6) ?? String.Empty);
            node.SetNumber(8, 0, sim.Number(7, 0));
            node.SetNumber(9, 0, 0);
            return node;
        }

        private static void BootstrapPreliveFamilyTree(SaveRecords records)
        {
            var existing = FamilyTree(records);
            var known = ReadPreliveFamilyTree(records.Root, existing, records.Sims);
            if (known == null || Object.ReferenceEquals(known, existing)) return;
            var gameplay = EnsureChild(records.Root.Message(2, true), 8);
            EnsureChild(gameplay, 62).SetMessage(1, known);
        }
    }
}
