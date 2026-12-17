using System;
using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class RelationshipGenealogy
    {
        private readonly Dictionary<string, FamilyRelationshipChange> baseline;
        private readonly Dictionary<string, EditorSaveChange> pending;
        private readonly Dictionary<string, EditorSaveChange> initial;
        internal bool Changed { get { return initial.Count != pending.Count ||
            pending.Any(pair => !initial.ContainsKey(pair.Key) || initial[pair.Key] != pair.Value); } }
        internal IEnumerable<EditorSaveChange> Pending { get { return pending.Values; } }

        internal RelationshipGenealogy(IEnumerable<FamilyRelationshipChange> saved, IEnumerable<EditorSaveChange> queued)
        {
            baseline = saved.GroupBy(Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            pending = queued.Where(edit => edit.FamilyRelation != null).GroupBy(edit => Key(edit.FamilyRelation), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
            initial = CopyPending();
        }

        internal IEnumerable<FamilyRelationshipChange> Links
        {
            get {
                return baseline.Where(pair => !pending.ContainsKey(pair.Key)).Select(pair => pair.Value)
                    .Concat(pending.Values.Select(edit => edit.FamilyRelation).Where(Adding));
            }
        }

        internal bool IsFamily(SocialTarget first, SocialTarget second)
        {
            return SameHousehold(first, second) || Links.Any(link => Other(link, first.Reference) != null &&
                SocialPairs.IsSameSim(Other(link, first.Reference), second.Reference));
        }

        internal bool HasFamilyConnection(SocialSimReference first, SocialSimReference second)
        {
            var links = Links.ToArray();
            if (links.Any(link => (SpecialFamilyLinks.IsSpecial(link.Operation) || Sibling(link)) &&
                SocialPairs.IsSameSim(Other(link, first), second))) return true;
            var parents = links.Where(Parent).ToArray();
            var firstFamily = Ancestors(first, parents);
            var secondFamily = Ancestors(second, parents);
            return firstFamily.Overlaps(secondFamily);
        }

        private static HashSet<string> Ancestors(SocialSimReference sim, FamilyRelationshipChange[] parents)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var next = new Queue<SocialSimReference>();
            next.Enqueue(sim);
            while (next.Count > 0) {
                var current = next.Dequeue();
                if (!keys.Add(SocialPairs.SimKey(current))) continue;
                foreach (var link in parents.Where(item => SocialPairs.IsSameSim(item.First, current))) next.Enqueue(link.Second);
            }
            return keys;
        }

        internal bool IsQueued(FamilyRelationshipChange link) { return pending.ContainsKey(Key(link)); }

        internal string UndoLink(FamilyRelationshipChange link)
        {
            EditorSaveChange current;
            if (!pending.TryGetValue(Key(link), out current)) return null;
            Guid group = current.FamilyRelation.GroupId;
            var affected = group == Guid.Empty ? new[] { current } :
                pending.Values.Where(edit => edit.FamilyRelation.GroupId == group).ToArray();
            var original = CopyPending();
            foreach (var edit in affected.Where(edit => Adding(edit.FamilyRelation)))
                pending.Remove(Key(edit.FamilyRelation));
            foreach (var edit in affected.Where(edit => !Adding(edit.FamilyRelation)))
            {
                string key = Key(edit.FamilyRelation);
                FamilyRelationshipChange saved;
                if (!baseline.TryGetValue(key, out saved)) { pending.Remove(key); continue; }
                string error = SetLink(saved);
                if (error == null) continue;
                RestorePending(original);
                return error;
            }
            return null;
        }

        internal string SetLinks(IEnumerable<FamilyRelationshipChange> requested, SocialSimReference center = null)
        {
            var changes = requested.ToArray();
            var original = CopyPending();
            Guid group = changes.Length > 1 || center != null ? Guid.NewGuid() : Guid.Empty;
            foreach (var change in changes)
            {
                var item = new FamilyRelationshipChange {
                    First = change.First, Second = change.Second, Operation = change.Operation, Maternal = change.Maternal,
                    GroupId = group, GroupCenter = center
                };
                var error = SetLink(item);
                if (error == null) continue;
                RestorePending(original);
                return error;
            }
            return null;
        }

        internal string SetLink(FamilyRelationshipChange change)
        {
            if (SocialPairs.IsSameSim(change.First, change.Second))
                return L("같은 심을 자기 자신에게 연결할 수 없습니다.", "A Sim cannot be linked to themself.");
            string key = Key(change);
            bool add = Adding(change);
            if (add) {
                var links = Links.ToArray();
                if (links.Any(link => Key(link).Equals(key, StringComparison.OrdinalIgnoreCase))) return null;
                if (Spouse(change)) {
                    if (HasSpouse(links, change.First) || HasSpouse(links, change.Second))
                        return L("두 심 중 한 명에게 이미 배우자가 있습니다.", "One of these Sims already has a spouse.");
                    if (HasFamilyConnection(change.First, change.Second))
                        return L("가족 관계로 연결된 두 심을 배우자로 연결할 수 없습니다.", "Related Sims cannot be linked as spouses.");
                }
                else if (Sibling(change)) {
                    if (HasFamilyConnection(change.First, change.Second) || links.Any(link =>
                        Spouse(link) && SocialPairs.IsSameSim(Other(link, change.First), change.Second)))
                        return L("두 심의 기존 가족 관계를 먼저 확인하세요.", "Check the Sims’ existing family relationship first.");
                }
                else if (SpecialFamilyLinks.IsParentSiblingSpouse(change.Operation)) {
                    if (links.Any(link => Spouse(link) && Other(link, change.Second) != null))
                        return L("선택한 심에게 이미 배우자가 있습니다. 배우자 연결을 먼저 확인하세요.",
                            "The selected Sim already has a spouse. Check that spouse link first.");
                    if (HasFamilyConnection(change.First, change.Second))
                        return L("두 심은 이미 가족 관계로 연결되어 있습니다.", "These Sims are already related.");
                }
                else if (SpecialFamilyLinks.IsCousin(change.Operation) && HasFamilyConnection(change.First, change.Second))
                    return L("두 심은 이미 가족 관계로 연결되어 있습니다.", "These Sims are already related.");
                else if (Parent(change)) {
                    var parents = links.Where(Parent).ToArray();
                    if (links.Any(link => Spouse(link) && SocialPairs.IsSameSim(Other(link, change.First), change.Second)))
                        return L("배우자는 부모나 자녀로 연결할 수 없습니다.", "A spouse cannot also be a parent or child.");
                    if (links.Any(link => Sibling(link) && SocialPairs.IsSameSim(Other(link, change.First), change.Second)))
                        return L("형제자매는 서로의 부모나 자녀로 연결할 수 없습니다.", "Siblings cannot also be parent and child.");
                    if (Ancestors(change.Second, parents).Contains(SocialPairs.SimKey(change.First)))
                        return L("이 연결은 족보에서 부모와 자녀를 순환시킵니다.", "This would create a parent–child loop.");
                    if (parents.Count(link => SocialPairs.IsSameSim(link.First, change.First)) >= 2)
                        return L("이 심에게 이미 부모가 두 명 연결되어 있습니다.", "This Sim already has two parents.");
                }
                else if (links.Any(link => Spouse(link) && SocialPairs.IsSameSim(Other(link, change.First), change.Second)))
                    return L("배우자는 이 혈연으로 연결할 수 없습니다.", "Spouses cannot share this family connection.");
            }
            if (baseline.ContainsKey(key) == add) pending.Remove(key);
            else pending[key] = new EditorSaveChange { FamilyRelation = change };
            return null;
        }

        private Dictionary<string, EditorSaveChange> CopyPending()
        {
            return new Dictionary<string, EditorSaveChange>(pending, StringComparer.OrdinalIgnoreCase);
        }

        private void RestorePending(Dictionary<string, EditorSaveChange> original)
        {
            pending.Clear();
            foreach (var edit in original) pending.Add(edit.Key, edit.Value);
        }

        private static bool SameHousehold(SocialTarget first, SocialTarget second)
        {
            if (first.HouseholdScope != null && second.HouseholdScope != null)
                return String.Equals(first.HouseholdScope, second.HouseholdScope, StringComparison.OrdinalIgnoreCase);
            return first.ZoneId == second.ZoneId && first.HouseholdId == second.HouseholdId &&
                String.Equals(first.Reference.TrayFile, second.Reference.TrayFile, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool HasSpouse(IEnumerable<FamilyRelationshipChange> links, SocialSimReference sim)
        {
            return links.Any(link => Spouse(link) ? Other(link, sim) != null :
                SpecialFamilyLinks.IsParentSiblingSpouse(link.Operation) && SocialPairs.IsSameSim(link.Second, sim));
        }

        internal static SocialSimReference Other(FamilyRelationshipChange link, SocialSimReference sim)
        {
            if (SocialPairs.IsSameSim(link.First, sim)) return link.Second;
            return SocialPairs.IsSameSim(link.Second, sim) ? link.First : null;
        }

        internal static bool Spouse(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddSpouse || link.Operation == SimRelationEdit.RemoveSpouse;
        }

        internal static bool Sibling(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddSibling || link.Operation == SimRelationEdit.RemoveSibling ||
                StepSibling(link) || AdoptedSibling(link);
        }

        internal static bool StepSibling(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddStepSibling || link.Operation == SimRelationEdit.RemoveStepSibling;
        }

        internal static bool AdoptedSibling(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddAdoptedSibling || link.Operation == SimRelationEdit.RemoveAdoptedSibling;
        }

        internal static bool AdoptedParent(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddAdoptedChild || link.Operation == SimRelationEdit.RemoveAdoptedChild;
        }

        internal static bool Parent(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddParent || link.Operation == SimRelationEdit.RemoveParent || AdoptedParent(link);
        }
        internal static bool Adding(FamilyRelationshipChange link)
        {
            return link.Operation == SimRelationEdit.AddSpouse || link.Operation == SimRelationEdit.AddParent ||
                link.Operation == SimRelationEdit.AddSibling || link.Operation == SimRelationEdit.AddStepSibling ||
                link.Operation == SimRelationEdit.AddAdoptedSibling || link.Operation == SimRelationEdit.AddAdoptedChild ||
                SpecialFamilyLinks.IsAdding(link.Operation);
        }
        private static string Key(FamilyRelationshipChange link)
        {
            string pair = SocialPairs.SimKey(link.First) + "|" + SocialPairs.SimKey(link.Second);
            if (Spouse(link)) return "S|" + SocialPairs.PairKey(link.First, link.Second);
            if (Sibling(link)) return (StepSibling(link) ? "YS|" : AdoptedSibling(link) ? "YA|" : "Y|") +
                SocialPairs.PairKey(link.First, link.Second);
            if (AdoptedParent(link)) return "PA|" + pair;
            if (SpecialFamilyLinks.IsCousin(link.Operation)) return "C|" + SocialPairs.PairKey(link.First, link.Second);
            if (!SpecialFamilyLinks.IsSpecial(link.Operation)) return "P|" + pair;
            string kind = SpecialFamilyLinks.IsGrandparent(link.Operation) ? "G|" :
                SpecialFamilyLinks.IsParentSiblingSpouse(link.Operation) ? "B|" : "A|";
            return kind + (link.Maternal ? "M|" : "P|") + pair;
        }
        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }
    }
}
