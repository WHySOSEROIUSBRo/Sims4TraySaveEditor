using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class RelationshipTreePanel
    {
        private readonly Dictionary<string, int> siblingSides = new Dictionary<string, int>(Keys);

        private void AddSiblingPlus(Node node, int side)
        {
            AddPlus(node, Position.Sibling, CenterX(node) + side * P(66),
                node.Portrait.Top + node.Portrait.Height / 2, L("형제자매 연결", "Link a sibling"), side);
        }

        private int SiblingSide(string center, string other, int fallback)
        {
            int side;
            if (siblingSides.TryGetValue(center + "|" + other, out side)) return side;
            if (siblingSides.TryGetValue(other + "|" + center, out side)) return -side;
            return fallback;
        }

        private static bool ContainsSim(IEnumerable<SocialSimReference> references, SocialSimReference sim)
        {
            return references.Any(reference => SocialPairs.IsSameSim(reference, sim));
        }

        private string RelativeName(SocialSimReference reference)
        {
            SocialTarget sim;
            return directory.TryGetValue(SocialPairs.SimKey(reference), out sim) ? sim.Name : L("이름 미확인", "Name unknown");
        }

        private string ParentNames(IEnumerable<SocialSimReference> references)
        {
            string names = String.Join(" · ", references.Select(RelativeName));
            return names.Length == 0 ? L("미확인", "Unknown") : names;
        }

        private void ChooseSiblingLink(Slot slot, SocialTarget target)
        {
            var first = slot.Owner.Reference;
            var second = target.Reference;
            var firstParents = ParentReferences(first);
            var secondParents = ParentReferences(second);
            var common = firstParents.Where(parent => ContainsSim(secondParents, parent)).ToArray();
            var links = genealogy.Links.ToArray();
            var existing = links.FirstOrDefault(link => (RelationshipGenealogy.Sibling(link) || RelationshipGenealogy.StepSibling(link)) &&
                SocialPairs.IsSameSim(RelationshipGenealogy.Other(link, first), second));
            var stepPairs = MarriedParents(firstParents, secondParents, links).ToArray();

            CreateMenu();
            AddSiblingNote(slot.Owner.Name + "  ↔  " + target.Name);
            AddSiblingNote(slot.Owner.Name + " · " + L("부모", "Parents") + " · " + ParentNames(firstParents));
            AddSiblingNote(target.Name + " · " + L("부모", "Parents") + " · " + ParentNames(secondParents));
            menu.Items.Add(new ToolStripSeparator());
            if (common.Length > 0) {
                AddSiblingNote((common.Length == 2 ? L("같은 부모를 공유 중", "Already share both parents") :
                    L("한쪽 부모를 공유 중", "Already share one parent")) + " · " + ParentNames(common));
            }
            if (existing != null) AddSiblingNote(RelationshipGenealogy.StepSibling(existing) ?
                L("이미 의붓형제자매로 연결되어 있습니다.", "Already linked as step-siblings.") :
                L("이미 형제자매로 연결되어 있습니다.", "Already linked as siblings."));
            foreach (var pair in stepPairs)
                AddSiblingNote(L("의붓형제자매 · 부모가 이미 배우자입니다", "Step-siblings · parents are already spouses") +
                    " · " + RelativeName(pair.First) + " ↔ " + RelativeName(pair.Second));

            bool hasSharedAncestry = genealogy.HasFamilyConnection(first, second);
            bool unknownParentAvailable = existing == null && stepPairs.Length == 0 && !hasSharedAncestry &&
                firstParents.Length < 2 && secondParents.Length < 2;
            if (unknownParentAvailable && !slot.AdoptionOnly)
                AddSiblingChoice(slot, target, L("공통 부모 미확인 · 형제자매", "Shared parent unknown · siblings"),
                    new[] { RelativeLink(first, second, SimRelationEdit.AddSibling) });
            if (existing == null) {
                if (!slot.AdoptionOnly) {
                    AddKnownParentOptions(slot, target, firstParents, secondParents);
                    if (stepPairs.Length == 0 && !hasSharedAncestry) AddStepSiblingOptions(slot, target, firstParents, secondParents, links);
                }
                AddAdoptionOptions(slot, target, firstParents, secondParents, unknownParentAvailable);
            }
            ShowKinshipChoices(slot);
        }

        private void ChooseChildLink(Slot slot, SocialTarget child)
        {
            CreateMenu();
            AddSiblingNote(slot.Owner.Name + "  →  " + child.Name);
            var currentParents = ParentReferences(child);
            AddSiblingNote(child.Name + " · " + L("부모", "Parents") + " · " + ParentNames(currentParents));
            menu.Items.Add(new ToolStripSeparator());
            if (ContainsSim(currentParents, slot.Owner.Reference)) {
                AddSiblingNote(L("이미 이 심의 자녀입니다.", "Already a child of this Sim."));
            } else if (currentParents.Length >= 2) {
                AddSiblingNote(L("부모 두 명이 지정되어 있습니다.", "Two parents are already linked."));
            } else if (CanNameParent(child, slot.Owner.Reference)) {
                if (!slot.AdoptionOnly)
                    AddSiblingChoice(slot, child, L("자녀로 연결", "Link as a child"),
                        new[] { ParentLink(child.Reference, slot.Owner.Reference) });
                if (CanNameParent(child, slot.Owner.Reference, adoptive: true))
                    AddSiblingChoice(slot, child, L("입양 자녀로 연결", "Link as an adopted child"),
                        new[] { RelativeLink(child.Reference, slot.Owner.Reference, SimRelationEdit.AddAdoptedChild) });
                else if (slot.AdoptionOnly) AddSiblingNote(L("양부모로 선택할 심은 성인이어야 합니다.", "The adoptive parent must be an adult."));
            } else AddSiblingNote(L("두 심의 나이와 기존 혈연 관계를 확인해 주세요.", "Check their ages and existing family ties."));
            ShowKinshipChoices(slot);
        }

        private void ShowKinshipChoices(Slot slot)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L("취소", "Cancel"), null, (sender, args) => CancelSelection());
            menu.Closed += (sender, args) => {
                if (ReferenceEquals(armed, slot)) CancelSelection();
            };
            menu.Show(surface, new Point(slot.Bounds.Left, slot.Bounds.Bottom));
        }

        private void AddSiblingNote(string text) { menu.Items.Add(new ToolStripMenuItem(text) { Enabled = false }); }

        private static FamilyRelationshipChange RelativeLink(SocialSimReference first, SocialSimReference second, SimRelationEdit operation)
        {
            return new FamilyRelationshipChange { First = first, Second = second, Operation = operation };
        }

        private void AddSiblingChoice(Slot slot, SocialTarget target, string text, FamilyRelationshipChange[] changes, string confirmation = null,
            ToolStripItemCollection items = null)
        {
            (items ?? menu.Items).Add(text, null, (sender, args) => {
                if (confirmation != null && MessageBox.Show(this, confirmation, L("혈연 족보", "Family tree"),
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                string key = Key(slot.Owner) + "|" + Key(target);
                if (slot.SiblingSide != 0) siblingSides[key] = slot.SiblingSide;
                SocialSimReference dependency = null;
                if (slot.Kind == Position.Sibling && changes.All(RelationshipGenealogy.Parent)) {
                    if (changes.All(change => RelationshipGenealogy.Other(change, target.Reference) == null)) dependency = target.Reference;
                    else if (changes.All(change => RelationshipGenealogy.Other(change, slot.Owner.Reference) == null)) dependency = slot.Owner.Reference;
                }
                if (!ApplySlotLinks(changes, dependency) && slot.SiblingSide != 0) siblingSides.Remove(key);
            });
        }

        private bool CanNameParent(SocialTarget child, SocialSimReference reference, bool adoptive = false)
        {
            SocialTarget parent;
            if (!directory.TryGetValue(SocialPairs.SimKey(reference), out parent) || !parent.CanEditFamily || Same(child, parent)) return false;
            if (adoptive && parent.Age != 16 && parent.Age != 32 && parent.Age != 64) return false;
            if (parent.Age.HasValue && child.Age.HasValue &&
                (parent.Age < 8 || parent.Age == 128 || (child.Age != 128 && parent.Age <= child.Age))) return false;
            return !genealogy.HasFamilyConnection(child.Reference, reference);
        }

        private void AddKnownParentOptions(Slot slot, SocialTarget target, SocialSimReference[] firstParents, SocialSimReference[] secondParents)
        {
            AddIndividualParentOptions(slot, target, target, secondParents, firstParents);
            AddIndividualParentOptions(slot, target, slot.Owner, firstParents, secondParents);
            AddFullParentReplacement(slot, target, target, secondParents, firstParents);
            AddFullParentReplacement(slot, target, slot.Owner, firstParents, secondParents);
            var combined = firstParents.Concat(secondParents).GroupBy(SocialPairs.SimKey, Keys).Select(group => group.First()).ToArray();
            if (combined.Length != 2) return;
            var firstMissing = combined.Where(parent => !ContainsSim(firstParents, parent)).ToArray();
            var secondMissing = combined.Where(parent => !ContainsSim(secondParents, parent)).ToArray();
            var additions = firstMissing.Select(parent => ParentLink(slot.Owner.Reference, parent))
                .Concat(secondMissing.Select(parent => ParentLink(target.Reference, parent))).ToArray();
            if (additions.Length == 0 || !firstMissing.All(parent => CanNameParent(slot.Owner, parent)) ||
                !secondMissing.All(parent => CanNameParent(target, parent))) return;
            AddSiblingChoice(slot, target, L("같은 부모의 형제자매", "Siblings with the same parents") + " · " + ParentNames(combined), additions,
                L("두 심에게 다음 부모가 연결됩니다.", "Both Sims will be linked to these parents.") + Environment.NewLine + ParentNames(combined));
        }

        private void AddFullParentReplacement(Slot slot, SocialTarget target, SocialTarget child,
            SocialSimReference[] currentParents, SocialSimReference[] requiredParents)
        {
            if (requiredParents.Length != 2) return;
            var removed = currentParents.Where(parent => !ContainsSim(requiredParents, parent)).ToArray();
            var missing = requiredParents.Where(parent => !ContainsSim(currentParents, parent)).ToArray();
            if (removed.Length == 0 || !removed.All(CanUnlinkNamedParent) ||
                !missing.All(parent => CanNameParent(child, parent))) return;
            var changes = removed.Select(parent => UnlinkNamedParent(child.Reference, parent))
                .Concat(missing.Select(parent => ParentLink(child.Reference, parent))).ToArray();
            AddSiblingChoice(slot, target, L("두 부모를 같은 부모로 교체…", "Replace with the same two parents…") + " · " + child.Name, changes,
                child.Name + Environment.NewLine + L("해제할 부모", "Parents to remove") + " · " + ParentNames(removed) +
                Environment.NewLine + L("연결할 부모", "Parents to add") + " · " + ParentNames(missing) +
                Environment.NewLine + L("변경 후 부모", "Parents after the change") + " · " + ParentNames(requiredParents));
        }

        private bool CanUnlinkNamedParent(SocialSimReference reference)
        {
            SocialTarget parent;
            return directory.TryGetValue(SocialPairs.SimKey(reference), out parent) && parent.CanEditFamily;
        }

        private FamilyRelationshipChange UnlinkNamedParent(SocialSimReference child, SocialSimReference parent)
        {
            var current = parents[SocialPairs.SimKey(child)].First(link => SocialPairs.IsSameSim(link.Second, parent));
            return RelativeLink(child, parent, RelationshipGenealogy.AdoptedParent(current) ?
                SimRelationEdit.RemoveAdoptedChild : SimRelationEdit.RemoveParent);
        }

        private void AddIndividualParentOptions(Slot slot, SocialTarget target, SocialTarget child,
            SocialSimReference[] currentParents, SocialSimReference[] proposedParents)
        {
            bool hasShared = proposedParents.Any(parent => ContainsSim(currentParents, parent));
            foreach (var parent in proposedParents.Where(item => !ContainsSim(currentParents, item))) {
                string childAndParent = child.Name + " ← " + RelativeName(parent);
                if (!CanNameParent(child, parent)) {
                    AddSiblingNote(L("부모로 연결할 수 없음", "Parent unavailable") + " · " + childAndParent);
                    continue;
                }
                if (currentParents.Length < 2) {
                    AddSiblingChoice(slot, target, (hasShared ? L("공통 부모 한 명 추가", "Add a second shared parent") :
                        L("한쪽 부모만 공유", "Share one parent")) + " · " + childAndParent,
                        new[] { ParentLink(child.Reference, parent) });
                    continue;
                }
                var replaceable = currentParents.Where(current => !ContainsSim(proposedParents, current) && CanUnlinkNamedParent(current)).ToArray();
                if (replaceable.Length == 0) {
                    AddSiblingNote(L("부모 두 명이 지정되어 있음", "Two parents already linked") + " · " + childAndParent);
                    continue;
                }
                var replace = new ToolStripMenuItem(L("부모 교체…", "Replace a parent…") + " · " + childAndParent);
                menu.Items.Add(replace);
                foreach (var previous in replaceable) {
                    AddSiblingChoice(slot, target, RelativeName(previous) + " → " + RelativeName(parent), new[] {
                        UnlinkNamedParent(child.Reference, previous), ParentLink(child.Reference, parent)
                    }, child.Name + Environment.NewLine + L("해제할 부모", "Parent to remove") + " · " + RelativeName(previous) +
                        Environment.NewLine + L("연결할 부모", "Parent to add") + " · " + RelativeName(parent), replace.DropDownItems);
                }
            }
        }

        private IEnumerable<FamilyRelationshipChange> MarriedParents(SocialSimReference[] firstParents,
            SocialSimReference[] secondParents, IEnumerable<FamilyRelationshipChange> links)
        {
            return links.Where(link => RelationshipGenealogy.Spouse(link) &&
                ((ContainsSim(firstParents, link.First) && ContainsSim(secondParents, link.Second)) ||
                 (ContainsSim(firstParents, link.Second) && ContainsSim(secondParents, link.First))));
        }

        private void AddStepSiblingOptions(Slot slot, SocialTarget target, SocialSimReference[] firstParents,
            SocialSimReference[] secondParents, FamilyRelationshipChange[] links)
        {
            if (firstParents.Length < 2 && secondParents.Length < 2) {
                AddSiblingChoice(slot, target, L("의붓형제자매 · 부모 미확인", "Step-siblings · parents unknown"),
                    new[] { RelativeLink(slot.Owner.Reference, target.Reference, SimRelationEdit.AddStepSibling) });
            }
            foreach (var first in firstParents.Where(parent => CanMarryParent(parent, links)))
                foreach (var second in secondParents.Where(parent => CanMarryParent(parent, links))) {
                    if (genealogy.HasFamilyConnection(first, second)) continue;
                    string spouses = RelativeName(first) + " ↔ " + RelativeName(second);
                    AddSiblingChoice(slot, target, L("의붓형제자매 · 부모를 배우자로 연결…", "Step-siblings · link parents as spouses…") + " · " + spouses,
                        new[] { RelativeLink(first, second, SimRelationEdit.AddSpouse),
                            RelativeLink(slot.Owner.Reference, target.Reference, SimRelationEdit.AddStepSibling) },
                        L("다음 두 부모 심을 배우자로 연결할까요?", "Link these two parents as spouses?") + Environment.NewLine + spouses);
                }
        }

        private bool CanMarryParent(SocialSimReference reference, FamilyRelationshipChange[] links)
        {
            SocialTarget parent;
            return directory.TryGetValue(SocialPairs.SimKey(reference), out parent) && parent.CanEditFamily &&
                (parent.Age == 16 || parent.Age == 32 || parent.Age == 64) && parent.SpouseId == 0 && parent.FianceId == 0 &&
                !RelationshipGenealogy.HasSpouse(links, reference);
        }

        private void AddAdoptionOptions(Slot slot, SocialTarget target, SocialSimReference[] firstParents,
            SocialSimReference[] secondParents, bool unknownParentAvailable)
        {
            if (unknownParentAvailable)
                AddSiblingChoice(slot, target, L("입양 형제자매 · 부모 미확인", "Adoptive siblings · parents unknown"),
                    new[] { RelativeLink(slot.Owner.Reference, target.Reference, SimRelationEdit.AddAdoptedSibling) });
            if (secondParents.Length >= 2) return;
            foreach (var parent in firstParents.Where(item => !ContainsSim(secondParents, item) && CanNameParent(target, item, adoptive: true))) {
                AddSiblingChoice(slot, target, L("입양 형제자매 · 입양할 부모", "Adoptive siblings · adopting parent") + " · " + RelativeName(parent),
                    new[] { RelativeLink(target.Reference, parent, SimRelationEdit.AddAdoptedChild) },
                    L("다음 부모의 입양 자녀로 연결할까요?", "Link this Sim as an adoptive child of the following parent?") +
                    Environment.NewLine + target.Name + " ← " + RelativeName(parent));
            }
            if (secondParents.Length == 0 && firstParents.Length == 2 && firstParents.All(parent => CanNameParent(target, parent, adoptive: true))) {
                var adoptions = firstParents.Select(parent => RelativeLink(target.Reference, parent, SimRelationEdit.AddAdoptedChild)).ToArray();
                AddSiblingChoice(slot, target, L("두 부모의 입양 자녀로 연결…", "Link as an adopted child of both parents…"), adoptions,
                    L("다음 두 부모의 입양 자녀로 연결할까요?", "Link this Sim as an adopted child of both parents?") +
                    Environment.NewLine + target.Name + " ← " + ParentNames(firstParents));
            }
        }

        private void AddSiblingDisplay(string focusKey, string[] knownParents, FamilyRelationshipChange[] links,
            Dictionary<string, Point> cells, Dictionary<string, string> roles, HashSet<Point> used)
        {
            AddDirectSiblingBranches(focusKey, 1, links, cells, roles, used);
            for (int i = 0; i < knownParents.Length; i++) AddDirectSiblingBranches(knownParents[i], i == 0 ? -1 : 1, links, cells, roles, used);
            var centerParents = ParentReferences(focus);
            foreach (var first in centerParents)
                foreach (var marriage in links.Where(RelationshipGenealogy.Spouse)) {
                    var other = RelationshipGenealogy.Other(marriage, first);
                    if (other == null || ContainsSim(centerParents, other) || !directory.ContainsKey(SocialPairs.SimKey(other))) continue;
                    var descendants = links.Where(link => RelationshipGenealogy.Parent(link) && SocialPairs.IsSameSim(link.Second, other));
                    foreach (var child in descendants) {
                        string relative = SocialPairs.SimKey(child.First);
                        if (Keys.Equals(relative, focusKey) || !directory.ContainsKey(relative) ||
                            ParentReferences(child.First).Any(parent => ContainsSim(centerParents, parent))) continue;
                        int side = SiblingSide(focusKey, relative, 1);
                        AddCell(SocialPairs.SimKey(other), 2 * side, -1, L("의붓부모", "Step-parent"), cells, roles, used);
                        AddCell(relative, side, 0, L("의붓형제자매", "Step-sibling"), cells, roles, used);
                    }
                }
        }

        private void AddDirectSiblingBranches(string anchorKey, int fallback, FamilyRelationshipChange[] links,
            Dictionary<string, Point> cells, Dictionary<string, string> roles, HashSet<Point> used)
        {
            var anchor = directory[anchorKey].Reference;
            foreach (var link in links.Where(RelationshipGenealogy.Sibling)) {
                var relative = RelationshipGenealogy.Other(link, anchor);
                if (relative == null) continue;
                string relativeKey = SocialPairs.SimKey(relative);
                if (!directory.ContainsKey(relativeKey)) continue;
                bool step = RelationshipGenealogy.StepSibling(link);
                bool adoptive = RelationshipGenealogy.AdoptedSibling(link);
                var anchorParents = ParentReferences(anchor);
                var relativeParents = ParentReferences(relative);
                string role = step ? L("의붓형제자매", "Step-sibling") : adoptive ? L("입양 형제자매", "Adoptive sibling") :
                    anchorParents.Length + relativeParents.Length == 0 ? L("형제자매", "Sibling") : L("한쪽 부모만 공유", "Half-sibling");
                var branch = cells[anchorKey];
                int side = SiblingSide(anchorKey, relativeKey, fallback);
                AddCell(relativeKey, branch.X + side, branch.Y, role, cells, roles, used);
                if (link.IsDerived || (step && MarriedParents(anchorParents, relativeParents, links).Any()) ||
                    (!step && !adoptive && anchorParents.Count(parent => ContainsSim(relativeParents, parent)) >= 2)) continue;
                var relativeCell = cells[relativeKey];
                string unknown = "unknown-sibling-parent:" + anchorKey + "|" + relativeKey;
                if (step) {
                    string secondUnknown = "unknown-step-parent:" + anchorKey + "|" + relativeKey;
                    AddCell(unknown, branch.X, branch.Y - 1, L("부모 미확인", "Unknown parent"), cells, roles, used);
                    AddCell(secondUnknown, relativeCell.X, branch.Y - 1, L("부모 미확인", "Unknown parent"), cells, roles, used);
                    specialBranches.Add(new SpecialBranch { Link = link, Route = new[] { anchorKey, unknown, secondUnknown, relativeKey }, MarriageSegment = 2 });
                } else {
                    AddCell(unknown, (branch.X + relativeCell.X) / 2, branch.Y - 1, L("공통 부모 미확인", "Shared parent unknown"), cells, roles, used);
                    specialBranches.Add(new SpecialBranch { Link = link, Route = new[] { anchorKey, unknown, relativeKey } });
                }
            }
        }
    }
}
