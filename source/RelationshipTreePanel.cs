using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class RelationshipTreePanel : UserControl
    {
        private enum Position { Parent, Child, Sibling, Spouse, Special }

        private sealed class Slot
        {
            internal Position Kind;
            internal SocialTarget Owner;
            internal string Caption, Key;
            internal Rectangle Bounds;
            internal SimRelationEdit SpecialOperation;
            internal bool Maternal, ViaSpouse, Reverse, AdoptionOnly;
            internal int SiblingSide;
        }

        private sealed class Node
        {
            internal SocialTarget Sim;
            internal string Role;
            internal Rectangle Portrait;
        }

        private sealed class Branch
        {
            internal Point Start, End;
            internal FamilyRelationshipChange[] Links;
        }

        private sealed class SpecialBranch
        {
            internal FamilyRelationshipChange Link;
            internal string[] Route;
            internal int MarriageSegment;
        }

        private static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
        private readonly Dictionary<string, SocialTarget> directory;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly RelationshipGenealogy genealogy;
        private readonly Panel viewport;
        private readonly TreeSurface surface;
        private readonly RelationshipMemberTabs compactTabs;
        private readonly Label help;
        private readonly RelationshipChip spouse, special, reset, undo;
        private readonly ToolTip tips = new ToolTip();
        private readonly bool canWrite;
        private readonly Dictionary<string, Node> nodes = new Dictionary<string, Node>(Keys);
        private readonly List<Branch> branches = new List<Branch>();
        private readonly List<SpecialBranch> specialBranches = new List<SpecialBranch>();
        private FamilyRelationshipChange[] visibleLinks = new FamilyRelationshipChange[0];
        private SocialTarget[] compactRoots = new SocialTarget[0];
        private ILookup<string, FamilyRelationshipChange> parents;
        private SocialTarget firstCenter, focus, candidate;
        private Slot armed;
        private ContextMenuStrip menu;

        internal event Action<SocialTarget> AddRequested;
        internal event Action<SocialTarget> CenterChanged;
        internal event Action FamilyChanged;
        internal SocialTarget Center { get { return focus; } }
        internal bool AllowCenterNavigation { get; set; }
        internal bool KeepCandidateAfterLink { get; set; }

        internal RelationshipTreePanel(IEnumerable<SocialTarget> candidates, FamilyWorkspaceView.PhotoCache photos,
            RelationshipGenealogy genealogy, bool canWrite)
        {
            directory = candidates.GroupBy(sim => Key(sim), Keys).ToDictionary(group => group.Key, group => group.First(), Keys);
            this.photos = photos;
            this.genealogy = genealogy;
            this.canWrite = canWrite;
            AllowCenterNavigation = true;
            BackColor = Color.FromArgb(249, 252, 252);
            AccessibleName = L("혈연 족보", "Family tree");
            help = new Label { Font = MapStyle.Body, ForeColor = MapStyle.SoftInk, AutoEllipsis = true,
                UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
            spouse = new RelationshipChip(L("배우자 +", "Spouse +"));
            spouse.Click += (sender, args) => Arm(new Slot {
                Kind = Position.Spouse, Owner = focus, Caption = L("배우자", "Spouse"), Key = "spouse" });
            spouse.MouseUp += CancelSlotOnRightClick;
            special = new RelationshipChip(L("특수 관계", "Special kin"));
            special.Click += (sender, args) => OpenSpecialMenu();
            special.MouseUp += CancelSlotOnRightClick;
            reset = new RelationshipChip(L("처음 심", "First Sim"));
            reset.Click += (sender, args) => FocusNode(firstCenter);
            undo = new RelationshipChip(L("변경 취소", "Undo changes"));
            undo.Click += (sender, args) => OpenUndoMenu();
            tips.SetToolTip(spouse, L("중심 심의 배우자 연결", "Link a spouse to the center Sim"));
            viewport = new Panel { AutoScroll = true, TabStop = false };
            surface = new TreeSurface(this) { Location = Point.Empty, BackColor = BackColor };
            viewport.Controls.Add(surface);
            compactTabs = new RelationshipMemberTabs(photos) { Visible = false, AccessibleName = L("중심 심 선택", "Choose the center Sim") };
            compactTabs.MemberSelected += sim => {
                if (Same(focus, sim)) return;
                ShowRoot(sim);
                if (CenterChanged != null) CenterChanged(sim);
            };
            Controls.AddRange(new Control[] { viewport, help, spouse, special, reset, undo, compactTabs });
        }

        internal void ShowRoot(SocialTarget sim)
        {
            firstCenter = sim;
            if (sim != null) directory[Key(sim)] = sim;
            if (compactRoots.Length > 0) compactTabs.SetMembers(compactRoots, sim);
            if (Same(focus, sim) && nodes.Count > 0) { UpdateHint(); return; }
            SetCenter(sim, false);
        }

        internal void SetCompactRoots(IEnumerable<SocialTarget> roots, SocialTarget center)
        {
            compactRoots = roots.ToArray();
            compactTabs.Visible = compactRoots.Length > 0;
            KeepCandidateAfterLink = true;
            LayoutTree();
            ShowRoot(center);
        }

        internal void SetCandidate(SocialTarget sim)
        {
            candidate = sim == null || Same(focus, sim) ? null : sim;
            if (candidate != null) directory[Key(candidate)] = candidate;
            UpdateHint();
        }

        internal void CenterOn(SocialTarget sim) { FocusNode(sim); }

        internal void SelectCandidate(SocialTarget sim)
        {
            SetCandidate(sim);
            if (armed != null && candidate != null) LinkCandidate();
        }

        internal void CancelSelection()
        {
            armed = null;
            RaiseAdd(null);
            UpdateHint();
        }

        internal bool TryCancelSelection()
        {
            if (armed == null) return false;
            CancelSelection();
            return true;
        }

        private void CancelSlotOnRightClick(object sender, MouseEventArgs args)
        {
            if (args.Button == MouseButtons.Right) TryCancelSelection();
        }

        internal void ChooseRelative(SocialTarget sim, Control source)
        {
            if (armed != null) SelectCandidate(sim);
        }

        private void FocusNode(SocialTarget sim)
        {
            if (AllowCenterNavigation && !Same(focus, sim)) SetCenter(sim, true);
        }

        private void SetCenter(SocialTarget sim, bool notify)
        {
            focus = sim;
            if (Same(focus, candidate)) candidate = null;
            CancelSelection();
            BuildTree(true);
            if (notify && CenterChanged != null) CenterChanged(sim);
        }

        private void Arm(Slot slot)
        {
            if (!canWrite || slot.Owner == null || !slot.Owner.CanEditFamily) return;
            armed = slot;
            UpdateHint();
            if (candidate != null) LinkCandidate();
            if (armed != null && (candidate == null || menu == null || !menu.Visible)) RaiseAdd(focus);
        }

        private void LinkCandidate()
        {
            var slot = armed;
            if (slot == null || candidate == null) return;
            if (!candidate.CanEditFamily || Same(candidate, slot.Owner)) {
                ShowProblem(L("이 자리에 연결할 수 있는 다른 심을 골라 주세요.", "Choose another Sim who can take this place."));
                return;
            }
            if (slot.Kind == Position.Sibling) { ChooseSiblingLink(slot, candidate); return; }
            if (slot.Kind == Position.Child) { ChooseChildLink(slot, candidate); return; }

            var links = new List<FamilyRelationshipChange>();
            if (slot.Kind == Position.Parent) links.Add(ParentLink(slot.Owner.Reference, candidate.Reference));
            else if (slot.Kind == Position.Special) {
                var relative = slot.ViaSpouse ? VerifiedSpouse(candidate.Reference) : candidate;
                if (relative == null || !relative.CanEditFamily || Same(relative, slot.Owner)) {
                    ShowProblem(L("배우자를 삼촌 가지에 연결하려면 족보에 배우자가 표시되는 심을 골라 주세요.",
                        "Choose a Sim with a verified spouse in the family tree."));
                    return;
                }
                links.Add(new FamilyRelationshipChange { First = slot.Reverse ? relative.Reference : slot.Owner.Reference,
                    Second = slot.Reverse ? slot.Owner.Reference : relative.Reference,
                    Operation = slot.SpecialOperation, Maternal = slot.Maternal });
            }
            else links.Add(new FamilyRelationshipChange { First = slot.Owner.Reference,
                Second = candidate.Reference, Operation = SimRelationEdit.AddSpouse });

            ApplySlotLinks(links, slot.ViaSpouse ? candidate.Reference : null);
        }

        private bool ApplySlotLinks(IEnumerable<FamilyRelationshipChange> changes, SocialSimReference dependency = null)
        {
            var links = changes.ToArray();
            foreach (var link in links.Where(item => RelationshipGenealogy.Parent(item) && RelationshipGenealogy.Adding(item))) {
                if (ParentReferences(link.First).Any(parent => SocialPairs.IsSameSim(parent, link.Second))) continue;
                SocialTarget child, linkedParent;
                if (directory.TryGetValue(SocialPairs.SimKey(link.First), out child) &&
                    directory.TryGetValue(SocialPairs.SimKey(link.Second), out linkedParent) &&
                    child.Age.HasValue && linkedParent.Age.HasValue &&
                    (linkedParent.Age < 8 || linkedParent.Age == 128 || (child.Age != 128 && linkedParent.Age <= child.Age))) {
                    ShowProblem(L("부모로 연결할 심은 청소년 이상이고 자녀보다 나이 단계가 높아야 합니다.",
                        "A parent must be a teen or older and above the child’s age group."));
                    return false;
                }
            }
            string problem = genealogy.SetLinks(links, dependency);
            if (problem != null) { ShowProblem(problem); return false; }
            if (!KeepCandidateAfterLink) candidate = null;
            CancelSelection();
            if (FamilyChanged != null) FamilyChanged();
            BuildTree(false);
            return true;
        }

        private static FamilyRelationshipChange ParentLink(SocialSimReference child, SocialSimReference parent)
        {
            return new FamilyRelationshipChange { First = child, Second = parent, Operation = SimRelationEdit.AddParent };
        }

        private SocialTarget VerifiedSpouse(SocialSimReference sim)
        {
            var matches = genealogy.Links.Where(link => RelationshipGenealogy.Spouse(link) && !genealogy.IsQueued(link))
                .Select(link => RelationshipGenealogy.Other(link, sim)).Where(reference => reference != null).Take(2).ToArray();
            SocialTarget result;
            return matches.Length == 1 && directory.TryGetValue(SocialPairs.SimKey(matches[0]), out result) ? result : null;
        }

        private SocialSimReference[] ParentReferences(SocialTarget sim) { return ParentReferences(sim.Reference); }
        private SocialSimReference[] ParentReferences(SocialSimReference sim)
        {
            return parents[SocialPairs.SimKey(sim)].Select(link => link.Second).ToArray();
        }

        private void OpenNodeMenu(SocialTarget sim, Control owner)
        {
            if (TryCancelSelection()) return;
            CreateMenu();
            if (AllowCenterNavigation && !Same(focus, sim))
                menu.Items.Add(L("이 심을 중심에 놓기", "Center on this Sim"), null, (sender, args) => FocusNode(sim));
            var links = genealogy.Links.Concat(genealogy.Pending.Select(edit => edit.FamilyRelation)
                .Where(link => !RelationshipGenealogy.Adding(link)));
            foreach (var link in links) {
                var reference = RelationshipGenealogy.Other(link, sim.Reference);
                SocialTarget other;
                if (reference != null && directory.TryGetValue(SocialPairs.SimKey(reference), out other))
                    AddLinkMenuItem(link, other.Name + " · " + RoleOfRelative(link, sim.Reference));
            }
            if (menu.Items.Count > 0) menu.Show(owner, new Point(owner.Width / 2, owner.Height / 2));
        }

        private static string RoleOfRelative(FamilyRelationshipChange link, SocialSimReference viewer)
        {
            if (RelationshipGenealogy.Spouse(link)) return L("배우자", "Spouse");
            if (RelationshipGenealogy.StepSibling(link)) return L("의붓형제자매", "Step-sibling");
            if (RelationshipGenealogy.AdoptedSibling(link)) return L("입양 형제자매", "Adoptive sibling");
            if (RelationshipGenealogy.Sibling(link)) return L("형제자매", "Sibling");
            if (SpecialFamilyLinks.IsSpecial(link.Operation)) return SpecialFamilyLinks.Role(link.Operation, link.Maternal,
                SocialPairs.IsSameSim(link.First, viewer));
            return SocialPairs.IsSameSim(link.First, viewer) ? L("부모", "Parent") : L("자녀", "Child");
        }

        private void CreateMenu()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip { Font = MapStyle.Body };
        }

        private void OpenSpecialMenu()
        {
            if (!canWrite || focus == null || !focus.CanEditFamily) return;
            CreateMenu();
            AddSpecialMenuItem(SimRelationEdit.AddGrandparent, false, L("친가 조부모", "Paternal grandparent"));
            AddSpecialMenuItem(SimRelationEdit.AddGrandparent, true, L("외가 조부모", "Maternal grandparent"));
            AddSpecialMenuItem(SimRelationEdit.AddParentSibling, false, L("고모 · 삼촌", "Paternal aunt or uncle"));
            AddSpecialMenuItem(SimRelationEdit.AddParentSibling, true, L("이모 · 외삼촌", "Maternal aunt or uncle"));
            var niblings = new ToolStripMenuItem(L("조카", "Niece or nephew"));
            menu.Items.Add(niblings);
            AddSpecialMenuItem(SimRelationEdit.AddParentSibling, false, L("조카의 친가 쪽", "Through the niece or nephew’s father"),
                reverse: true, items: niblings.DropDownItems);
            AddSpecialMenuItem(SimRelationEdit.AddParentSibling, true, L("조카의 외가 쪽", "Through the niece or nephew’s mother"),
                reverse: true, items: niblings.DropDownItems);
            var cousins = new ToolStripMenuItem(L("사촌", "First cousin"));
            menu.Items.Add(cousins);
            AddSpecialMenuItem(SimRelationEdit.AddCousin, false, L("내 친가 쪽", "Through my father"), items: cousins.DropDownItems);
            AddSpecialMenuItem(SimRelationEdit.AddCousin, true, L("내 외가 쪽", "Through my mother"), items: cousins.DropDownItems);
            AddSpecialMenuItem(SimRelationEdit.AddParentSiblingSpouse, false,
                L("작은어머니 직접 연결", "Link a paternal aunt by marriage"));
            AddSpecialMenuItem(SimRelationEdit.AddParentSibling, false,
                L("기존 배우자를 삼촌 가지에 연결", "Link an existing spouse as a paternal uncle"), true);
            var adoption = new ToolStripMenuItem(L("입양 · 양자", "Adoption"));
            menu.Items.Add(adoption);
            AddAdoptionMenuItem(adoption, Position.Child, L("입양 자녀", "Adopted child"));
            AddAdoptionMenuItem(adoption, Position.Sibling, L("입양 형제자매", "Adoptive sibling"));
            menu.Show(special, new Point(0, special.Height));
        }

        private void AddAdoptionMenuItem(ToolStripMenuItem menuItem, Position position, string caption)
        {
            menuItem.DropDownItems.Add(caption, null, (sender, args) => Arm(new Slot {
                Kind = position, Owner = focus, Caption = caption, Key = "adoption", AdoptionOnly = true,
                Bounds = new Rectangle(surface.PointToClient(special.PointToScreen(Point.Empty)), special.Size)
            }));
        }

        private void AddSpecialMenuItem(SimRelationEdit operation, bool maternal, string caption, bool viaSpouse = false,
            bool reverse = false, ToolStripItemCollection items = null)
        {
            var option = (items ?? menu.Items).Add(caption, null, (sender, args) => Arm(new Slot {
                Kind = Position.Special, Owner = focus, Caption = caption, Key = "special",
                SpecialOperation = operation, Maternal = maternal, ViaSpouse = viaSpouse, Reverse = reverse
            }));
            if (viaSpouse) option.ToolTipText = L("족보에서 배우자가 확인되는 심을 고르세요.",
                "Choose a Sim whose spouse already appears in the tree.");
            else if (SpecialFamilyLinks.IsParentSiblingSpouse(operation)) option.ToolTipText = L("작은어머니가 될 심을 고르세요. 작은아버지 자리는 ?로 표시됩니다.",
                "Choose the aunt. The uncle appears as a ? in the tree.");
        }

        private IEnumerable<FamilyRelationshipChange> LocalPending()
        {
            return genealogy.Pending.Select(edit => edit.FamilyRelation).Where(link =>
                nodes.ContainsKey(SocialPairs.SimKey(link.First)) || nodes.ContainsKey(SocialPairs.SimKey(link.Second)));
        }

        private void OpenUndoMenu()
        {
            if (TryCancelSelection()) return;
            CreateMenu();
            var groups = new HashSet<Guid>();
            foreach (var link in LocalPending())
            {
                if (link.GroupId != Guid.Empty && !groups.Add(link.GroupId)) continue;
                AddLinkMenuItem(link, DescribeLink(link));
            }
            if (menu.Items.Count > 0) menu.Show(undo, new Point(0, undo.Height));
        }

        private void OpenBranchMenu(Point location)
        {
            if (TryCancelSelection()) return;
            int tolerance = P(8);
            var placeholders = nodes.Where(entry => entry.Value.Sim == null && entry.Value.Portrait.Contains(location))
                .Select(entry => entry.Key).ToArray();
            var links = branches.Where(branch => DistanceToBranch(location, branch) <= tolerance * tolerance)
                .SelectMany(branch => branch.Links)
                .Concat(specialBranches.Where(branch => branch.Route.Any(placeholders.Contains)).Select(branch => branch.Link))
                .Distinct().ToArray();
            if (links.Length == 0) return;
            CreateMenu();
            foreach (var link in links) AddLinkMenuItem(link, DescribeLink(link));
            if (menu.Items.Count > 0) menu.Show(surface, location);
        }

        private static double DistanceToBranch(Point query, Branch branch)
        {
            int width = branch.End.X - branch.Start.X, height = branch.End.Y - branch.Start.Y;
            int length = width * width + height * height;
            double deltaX = query.X - branch.Start.X, deltaY = query.Y - branch.Start.Y;
            double position = length == 0 ? 0 : Math.Max(0, Math.Min(1, (deltaX * width + deltaY * height) / length));
            double x = deltaX - position * width, y = deltaY - position * height;
            return x * x + y * y;
        }

        private string DescribeLink(FamilyRelationshipChange link)
        {
            SocialTarget first, second;
            return (directory.TryGetValue(SocialPairs.SimKey(link.First), out first) ? first.Name : L("미확인 심", "Unknown Sim")) +
                " · " + RoleOfRelative(link, link.First) + " · " +
                (directory.TryGetValue(SocialPairs.SimKey(link.Second), out second) ? second.Name : L("미확인 심", "Unknown Sim"));
        }

        private void AddLinkMenuItem(FamilyRelationshipChange link, string description)
        {
            if (!canWrite) return;
            if (link.IsDerived) {
                menu.Items.Add(new ToolStripMenuItem(L("부모의 배우자 연결에서 이어진 관계", "Relationship through the parents’ marriage") +
                    " · " + description) { Enabled = false });
                return;
            }
            bool pending = genealogy.IsQueued(link);
            SocialTarget first, second;
            if (!pending && (!directory.TryGetValue(SocialPairs.SimKey(link.First), out first) || !first.CanEditFamily ||
                !directory.TryGetValue(SocialPairs.SimKey(link.Second), out second) || !second.CanEditFamily)) return;
            bool grouped = link.GroupId != Guid.Empty &&
                genealogy.Pending.Count(edit => edit.FamilyRelation.GroupId == link.GroupId) > 1;
            string action = !pending ? L("연결 해제", "Remove link") : !RelationshipGenealogy.Adding(link) ?
                L("해제 취소", "Undo removal") : grouped ?
                L("공동 연결 취소", "Undo linked changes") : L("연결 취소", "Undo link");
            menu.Items.Add(action + " · " + description, null, (sender, args) => ChangeLink(link, pending));
        }

        private void ChangeLink(FamilyRelationshipChange link, bool pending)
        {
            string problem = pending ? genealogy.UndoLink(link) : genealogy.SetLink(new FamilyRelationshipChange {
                First = link.First, Second = link.Second, Maternal = link.Maternal,
                Operation = SpecialFamilyLinks.IsSpecial(link.Operation) ? SpecialFamilyLinks.Opposite(link.Operation) :
                    RelationshipGenealogy.Spouse(link) ? SimRelationEdit.RemoveSpouse : SimRelationEdit.RemoveParent });
            if (problem != null) { ShowProblem(problem); return; }
            CancelSelection();
            if (FamilyChanged != null) FamilyChanged();
            BuildTree(false);
        }

        private void ShowProblem(string problem)
        {
            MessageBox.Show(this, problem, L("혈연 족보", "Family tree"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RaiseAdd(SocialTarget sim) { if (AddRequested != null) AddRequested(sim); }

        protected override void OnSizeChanged(EventArgs args)
        {
            base.OnSizeChanged(args);
            if (compactTabs == null) return;
            LayoutTree();
            BuildTree(false);
        }

        private void LayoutTree()
        {
            int bar = P(38);
            int header = compactRoots.Length > 0 ? P(55) : 0;
            compactTabs.SetBounds(P(6), 0, Math.Max(1, Width - P(12)), Math.Max(1, header));
            viewport.SetBounds(0, header + bar, Width, Math.Max(1, Height - header - bar));
            PositionActions(header, bar);
        }

        private void PositionActions(int top, int height)
        {
            int right = Width - P(5);
            bool editable = canWrite && focus != null && focus.CanEditFamily;
            var actions = new[] {
                new { Button = reset, Show = AllowCenterNavigation && focus != null && !Same(firstCenter, focus) },
                new { Button = undo, Show = canWrite && LocalPending().Any() },
                new { Button = special, Show = editable },
                new { Button = spouse, Show = editable }
            };
            foreach (var action in actions)
            {
                action.Button.Visible = action.Show;
                if (!action.Show) continue;
                int width = TextRenderer.MeasureText(action.Button.Text, action.Button.Font).Width + P(12);
                action.Button.SetBounds(Math.Max(P(5), right - width), top + P(2), width, height - P(6));
                right = action.Button.Left - P(5);
            }
            help.SetBounds(P(8), top, Math.Max(1, right - P(10)), height);
        }

        private void BuildTree(bool center)
        {
            if (viewport.Width < 10 || viewport.Height < 10) return;
            Point oldScroll = new Point(-viewport.AutoScrollPosition.X, -viewport.AutoScrollPosition.Y);
            Node previousCenter;
            Rectangle lastCenter = focus != null && nodes.TryGetValue(Key(focus), out previousCenter) ? previousCenter.Portrait : Rectangle.Empty;
            surface.SuspendLayout();
            try {
                tips.RemoveAll();
                tips.SetToolTip(spouse, L("중심 심의 배우자 연결", "Link a spouse to the center Sim"));
                foreach (Control control in surface.Controls.Cast<Control>().ToArray()) control.Dispose();
                nodes.Clear();
                branches.Clear();
                specialBranches.Clear();
                visibleLinks = new FamilyRelationshipChange[0];
                if (focus == null) return;
                var links = genealogy.Links.ToArray();
                parents = links.Where(RelationshipGenealogy.Parent)
                    .ToLookup(link => SocialPairs.SimKey(link.First), Keys);
                var children = links.Where(RelationshipGenealogy.Parent)
                    .ToLookup(link => SocialPairs.SimKey(link.Second), Keys);
                var cells = new Dictionary<string, Point>(Keys);
                var roles = new Dictionary<string, string>(Keys);
                var used = new HashSet<Point>();
                string focusKey = Key(focus);
                AddCell(focusKey, 0, 0, L("중심 심", "Center Sim"), cells, roles, used);
                var directParents = ParentReferences(focus);
                string[] knownParents = directParents.Select(SocialPairs.SimKey).Where(directory.ContainsKey).ToArray();
                for (int i = 0; i < knownParents.Length; i++) {
                    string parent = knownParents[i];
                    int side = i == 0 ? -1 : 1;
                    bool adopted = parents[focusKey].Any(link => RelationshipGenealogy.AdoptedParent(link) && Keys.Equals(SocialPairs.SimKey(link.Second), parent));
                    AddCell(parent, side, -1, adopted ? L("양부모", "Adoptive parent") : L("부모", "Parent"), cells, roles, used);
                    var grandparents = parents[parent].Select(link => SocialPairs.SimKey(link.Second)).Where(directory.ContainsKey).ToArray();
                    for (int j = 0; j < grandparents.Length; j++)
                        AddCell(grandparents[j], side * (j + 1), -2, L("조부모", "Grandparent"), cells, roles, used);
                }
                foreach (var link in links.Where(RelationshipGenealogy.Spouse)) {
                    var reference = RelationshipGenealogy.Other(link, focus.Reference);
                    if (reference != null && directory.ContainsKey(SocialPairs.SimKey(reference)))
                        AddCell(SocialPairs.SimKey(reference), -1, 0, L("배우자", "Spouse"), cells, roles, used);
                }
                var siblings = directParents.SelectMany(parent => children[SocialPairs.SimKey(parent)]).Select(link => SocialPairs.SimKey(link.First))
                    .Where(key => !Keys.Equals(key, focusKey) && directory.ContainsKey(key)).Distinct(Keys).ToArray();
                foreach (string sibling in siblings) {
                    string[] matches = parents[sibling].Select(link => SocialPairs.SimKey(link.Second)).ToArray();
                    var sharedParents = new HashSet<string>(directParents.Select(SocialPairs.SimKey).Intersect(matches, Keys), Keys);
                    bool adopted = parents[focusKey].Concat(parents[sibling]).Any(link => RelationshipGenealogy.AdoptedParent(link) &&
                        sharedParents.Contains(SocialPairs.SimKey(link.Second)));
                    string role = adopted ? L("입양 형제자매", "Adoptive sibling") : sharedParents.Count == 2 ? L("형제자매", "Sibling") : matches.Length == 2 && directParents.Length == 2
                        ? L("한쪽 부모 공유", "Half-sibling") : L("부모 1명 연결", "One shared parent");
                    int side = SiblingSide(focusKey, sibling, 1);
                    AddCell(sibling, side, 0, role, cells, roles, used);
                }
                int childColumn = 0;
                foreach (var link in children[focusKey]) {
                    string key = SocialPairs.SimKey(link.First);
                    if (directory.ContainsKey(key)) AddCell(key, childColumn++, 1,
                        RelationshipGenealogy.AdoptedParent(link) ? L("입양 자녀", "Adopted child") : L("자녀", "Child"), cells, roles, used);
                }
                for (int i = 0; i < knownParents.Length; i++) {
                    string parent = knownParents[i];
                    foreach (string relative in parents[parent].SelectMany(link => children[SocialPairs.SimKey(link.Second)])
                        .Select(link => SocialPairs.SimKey(link.First)).Distinct(Keys).Where(directory.ContainsKey))
                        if (!Keys.Equals(relative, parent))
                            AddCell(relative, i == 0 ? -2 : 2, -1, L("부모의 형제자매", "Parent’s sibling"), cells, roles, used);
                }
                AddSiblingDisplay(focusKey, knownParents, links, cells, roles, used);
                AddSpecialBranches(focusKey, links, cells, roles, used);

                int minX = cells.Values.Min(point => point.X), maxX = cells.Values.Max(point => point.X);
                int minY = cells.Values.Min(point => point.Y), maxY = cells.Values.Max(point => point.Y);
                int cellWidth = P(142), cellHeight = P(151), diameter = P(63);
                int width = Math.Max(viewport.ClientSize.Width - MapStyle.VerticalScrollWidth(viewport),
                    (maxX - minX) * cellWidth + P(190));
                int height = Math.Max(viewport.ClientSize.Height - MapStyle.HorizontalScrollHeight(viewport),
                    (maxY - minY) * cellHeight + P(173));
                surface.Size = new Size(width, height);
                foreach (var cell in cells) {
                    SocialTarget sim;
                    directory.TryGetValue(cell.Key, out sim);
                    int cx = (width - (maxX - minX) * cellWidth) / 2 + (cell.Value.X - minX) * cellWidth;
                    int cy = (height - (maxY - minY) * cellHeight) / 2 + (cell.Value.Y - minY) * cellHeight;
                    var bounds = new Rectangle(cx - diameter / 2, cy - diameter / 2, diameter, diameter);
                    nodes[cell.Key] = new Node { Sim = sim, Role = roles[cell.Key], Portrait = bounds };
                    if (sim == null) continue;
                    var portrait = new PortraitButton(this, sim) { Bounds = bounds, AccessibleName = sim.Name + " · " + roles[cell.Key] };
                    portrait.Click += (sender, args) => FocusNode(sim);
                    tips.SetToolTip(portrait, portrait.AccessibleName);
                    surface.Controls.Add(portrait);
                }
                visibleLinks = links.Where(link => (!SpecialFamilyLinks.IsSpecial(link.Operation) || RelationshipGenealogy.AdoptedParent(link)) &&
                    nodes.ContainsKey(SocialPairs.SimKey(link.First)) &&
                    nodes.ContainsKey(SocialPairs.SimKey(link.Second))).ToArray();
                AddSlots(directParents.Length, knownParents);
            }
            finally { surface.ResumeLayout(); }
            var focalPortrait = nodes[Key(focus)].Portrait;
            var nextScroll = center || lastCenter.IsEmpty ? new Point(
                focalPortrait.X + focalPortrait.Width / 2 - viewport.ClientSize.Width / 2,
                focalPortrait.Y + focalPortrait.Height / 2 - viewport.ClientSize.Height * 3 / 5) : new Point(
                    oldScroll.X + focalPortrait.X - lastCenter.X, oldScroll.Y + focalPortrait.Y - lastCenter.Y);
            viewport.AutoScrollPosition = new Point(Math.Max(0, nextScroll.X), Math.Max(0, nextScroll.Y));
            UpdateHint();
            surface.Invalidate();
        }

        private void AddSpecialBranches(string focusKey, IEnumerable<FamilyRelationshipChange> links,
            Dictionary<string, Point> cells, Dictionary<string, string> roles, HashSet<Point> used)
        {
            foreach (var link in links.Where(link => SpecialFamilyLinks.IsSpecial(link.Operation) &&
                !RelationshipGenealogy.Sibling(link) && !RelationshipGenealogy.AdoptedParent(link)))
            {
                var relative = RelationshipGenealogy.Other(link, focus.Reference);
                if (relative == null) continue;
                string relativeKey = SocialPairs.SimKey(relative);
                if (!directory.ContainsKey(relativeKey)) continue;
                bool fromSubject = SocialPairs.IsSameSim(focus.Reference, link.First);
                bool grandparent = SpecialFamilyLinks.IsGrandparent(link.Operation);
                bool byMarriage = SpecialFamilyLinks.IsParentSiblingSpouse(link.Operation);
                bool cousin = SpecialFamilyLinks.IsCousin(link.Operation);
                int side = link.Maternal ? -1 : 1;
                string suffix = (link.Maternal ? "m" : "p") + (grandparent ? "g" : byMarriage ? "s" : cousin ? "c" : "a") + relativeKey;
                string parent = "unknown-parent:" + suffix;
                string ancestor = "unknown-ancestor:" + suffix;
                string role = SpecialFamilyLinks.Role(link.Operation, link.Maternal, fromSubject);
                string[] route;
                if (cousin) {
                    string cousinParent = "unknown-cousin-parent:" + suffix;
                    AddCell(parent, side, -1, L("내 부모 가지", "My parent branch"), cells, roles, used);
                    AddCell(ancestor, 2 * side, -2, L("공통 조부모", "Shared grandparent"), cells, roles, used);
                    AddCell(cousinParent, 2 * side, -1, L("사촌의 부모 가지", "Cousin’s parent branch"), cells, roles, used);
                    AddCell(relativeKey, 3 * side, 0, role, cells, roles, used);
                    route = new[] { focusKey, parent, ancestor, cousinParent, relativeKey };
                }
                else if (byMarriage) {
                    route = AddMarriageBranch(focusKey, relativeKey, fromSubject, side, parent, ancestor, role, cells, roles, used);
                }
                else if (grandparent) {
                    int generation = fromSubject ? -1 : 1;
                    AddCell(relativeKey, side, 2 * generation, role, cells, roles, used);
                    AddCell(parent, side, generation, L("부모 미지정", "Unknown parent"), cells, roles, used);
                    route = new[] { focusKey, parent, relativeKey };
                }
                else if (fromSubject) {
                    AddCell(relativeKey, 2 * side, -1, role, cells, roles, used);
                    AddCell(parent, side, -1, L("부모 미지정", "Unknown parent"), cells, roles, used);
                    AddCell(ancestor, side, -2, L("조부모 미지정", "Unknown grandparent"), cells, roles, used);
                    var mate = VerifiedSpouse(relative);
                    if (mate != null)
                        AddCell(Key(mate), 3 * side, -1, link.Maternal ? L("이모·외삼촌의 배우자", "Maternal relative’s spouse") :
                            L("고모·삼촌의 배우자", "Paternal relative’s spouse"), cells, roles, used);
                    route = new[] { focusKey, parent, ancestor, relativeKey };
                }
                else {
                    AddCell(relativeKey, 2 * side, 1, role, cells, roles, used);
                    AddCell(parent, 2 * side, 0, L("부모 미지정", "Unknown parent"), cells, roles, used);
                    AddCell(ancestor, side, -1, L("공통 부모 미지정", "Unknown shared parent"), cells, roles, used);
                    route = new[] { focusKey, ancestor, parent, relativeKey };
                }
                specialBranches.Add(new SpecialBranch { Link = link, Route = route });
            }
        }

        private static string[] AddMarriageBranch(string focus, string relative, bool fromSubject, int side, string parent,
            string ancestor, string role, Dictionary<string, Point> cells, Dictionary<string, string> roles, HashSet<Point> used)
        {
            string uncle = "unknown-uncle:" + ancestor;
            string uncleRole = side < 0 ? L("외삼촌 미지정", "Unknown maternal uncle") : L("작은아버지 미지정", "Unknown paternal uncle");
            string parentRole = side < 0 ? L("외가 부모 가지", "Maternal parent branch") : L("친가 부모 가지", "Paternal parent branch");
            AddCell(ancestor, side, fromSubject ? -2 : -1, L("조부모 미지정", "Unknown grandparent"), cells, roles, used);
            AddCell(parent, side, fromSubject ? -1 : 0, parentRole, cells, roles, used);
            if (fromSubject) {
                AddCell(uncle, 2 * side, -1, uncleRole, cells, roles, used);
                Point uncleCell = cells[uncle];
                AddCell(relative, uncleCell.X + side, uncleCell.Y, role, cells, roles, used);
                return new[] { focus, parent, ancestor, uncle, relative };
            }
            AddCell(uncle, 2 * side, 0, uncleRole, cells, roles, used);
            AddCell(relative, 2 * side, 1, role, cells, roles, used);
            return new[] { focus, uncle, ancestor, parent, relative };
        }

        private static void AddCell(string key, int x, int y, string role, Dictionary<string, Point> cells,
            Dictionary<string, string> roles, HashSet<Point> used)
        {
            if (cells.ContainsKey(key)) return;
            var spot = new Point(x, y);
            int direction = x < 0 ? -1 : 1;
            while (!used.Add(spot)) spot.X += direction;
            cells.Add(key, spot);
            roles.Add(key, role);
        }

        private void AddSlots(int parentsCount, string[] knownParents)
        {
            if (!canWrite || !focus.CanEditFamily) return;
            var middle = nodes[Key(focus)];
            if (parentsCount < 2)
                AddPlus(middle, Position.Parent, CenterX(middle), middle.Portrait.Top - P(24), L("부모", "Parent"));
            AddPlus(middle, Position.Child, CenterX(middle), middle.Portrait.Bottom + P(59), L("자녀", "Child"));
            AddSiblingPlus(middle, -1);
            AddSiblingPlus(middle, 1);
            for (int index = 0; index < knownParents.Length; index++) {
                var branch = nodes[knownParents[index]];
                if (!branch.Sim.CanEditFamily) continue;
                int outer = index == 0 ? -1 : 1;
                if (ParentReferences(branch.Sim).Length < 2)
                    AddPlus(branch, Position.Parent, CenterX(branch), branch.Portrait.Top - P(24), L("이 부모의 부모", "Parent of this parent"));
                AddSiblingPlus(branch, outer);
                AddPlus(branch, Position.Child, CenterX(branch) + outer * P(17), branch.Portrait.Bottom + P(55),
                    L("이 부모만 공유하는 자녀", "Child of this parent"));
            }
        }

        private void AddPlus(Node node, Position kind, int cx, int cy, string caption, int side = 0)
        {
            var slot = new Slot { Kind = kind, Owner = node.Sim, Caption = caption, SiblingSide = side,
                Key = Key(node.Sim) + "|" + kind + "|" + side };
            int size = P(32);
            slot.Bounds = new Rectangle(cx - size / 2, cy - size / 2, size, size);
            var button = new RelationshipChip("+") { Bounds = slot.Bounds, Tag = slot,
                Name = "slot-" + kind + (kind == Position.Sibling ? side < 0 ? "-left" : "-right" : ""),
                AccessibleName = node.Sim.Name + " · " + caption };
            button.Click += (sender, args) => Arm(slot);
            button.MouseUp += CancelSlotOnRightClick;
            string description = button.AccessibleName;
            tips.SetToolTip(button, description);
            button.Enter += (sender, args) => tips.Show(description, button, 0, -P(28), 3000);
            button.Leave += (sender, args) => tips.Hide(button);
            surface.Controls.Add(button);
        }

        private void UpdateHint()
        {
            if (focus == null) help.Text = L("중심 심을 골라 주세요.", "Choose a center Sim.");
            else if (armed != null) help.Text = armed.Owner.Name + " · " + armed.Caption + " · " + L("Esc로 선택 취소", "Esc to cancel selection");
            else if (candidate != null) help.Text = candidate.Name + " · " + L("연결할 ＋ 위치 선택", "Choose a + position");
            else help.Text = L("＋로 연결 · 초상이나 연결선 우클릭으로 편집", "+ to link · Right-click a portrait or line to edit");
            tips.SetToolTip(help, help.Text);
            tips.SetToolTip(undo, L("아직 저장하지 않은 혈연 변경을 취소합니다.", "Undo family changes that have not been saved."));
            tips.SetToolTip(special, L("조부모, 부모의 형제자매, 작은어머니를 바로 연결합니다.",
                "Link a grandparent, an aunt or uncle, or a paternal aunt by marriage directly."));
            special.Face = armed != null && armed.Kind == Position.Special ? Color.FromArgb(204, 231, 233) : RelationshipChip.Quiet;
            special.Invalidate();
            PositionActions(compactRoots.Length > 0 ? P(55) : 0, P(38));
            foreach (var button in surface.Controls.OfType<RelationshipChip>()) {
                var slot = (Slot)button.Tag;
                bool selected = armed != null && String.Equals(armed.Key, slot.Key, StringComparison.OrdinalIgnoreCase);
                button.Face = selected ? Color.FromArgb(204, 231, 233) : RelationshipChip.Quiet;
                button.Border = selected ? Color.FromArgb(82, 135, 141) : RelationshipChip.Edge;
                button.Invalidate();
            }
        }

        private void PaintTree(Graphics graphics)
        {
            branches.Clear();
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var parentGroups = visibleLinks.Where(RelationshipGenealogy.Parent)
                .GroupBy(link => SocialPairs.SimKey(link.First), Keys)
                .GroupBy(group => String.Join("|", group.Select(link => SocialPairs.SimKey(link.Second)).OrderBy(key => key, Keys)), Keys);
            foreach (var family in parentGroups) {
                var group = family.ToArray();
                var adults = group[0].Select(link => nodes[SocialPairs.SimKey(link.Second)]).OrderBy(CenterX).ToArray();
                var children = group.Select(child => nodes[child.Key]).ToArray();
                int parentY = adults.Max(parent => parent.Portrait.Bottom) + P(43);
                int childY = children.Min(child => child.Portrait.Top);
                if (childY <= parentY) continue;
                int joint = (parentY + childY) / 2;
                var coordinates = adults.Select(CenterX).Concat(children.Select(CenterX)).ToArray();
                var familyLinks = group.SelectMany(child => child).ToArray();
                using (var branch = LinePen(familyLinks.All(genealogy.IsQueued))) {
                    foreach (var parent in adults) {
                        var parentLinks = familyLinks.Where(link => SocialPairs.IsSameSim(link.Second, parent.Sim.Reference)).ToArray();
                        DrawBranch(graphics, branch, new Point(CenterX(parent), parentY), new Point(CenterX(parent), joint), parentLinks);
                    }
                    DrawBranch(graphics, branch, new Point(coordinates.Min(), joint), new Point(coordinates.Max(), joint), familyLinks);
                }
                foreach (var child in group) {
                    var node = nodes[child.Key];
                    using (var branch = LinePen(child.Any(genealogy.IsQueued)))
                        DrawBranch(graphics, branch, new Point(CenterX(node), joint), new Point(CenterX(node), node.Portrait.Top), child.ToArray());
                }
            }
            foreach (var link in visibleLinks.Where(RelationshipGenealogy.Spouse)) {
                var first = nodes[SocialPairs.SimKey(link.First)].Portrait;
                var second = nodes[SocialPairs.SimKey(link.Second)].Portrait;
                using (var branch = LinePen(genealogy.IsQueued(link)))
                    DrawBranch(graphics, branch, new Point(first.X + first.Width / 2, first.Y + first.Height / 2),
                        new Point(second.X + second.Width / 2, second.Y + second.Height / 2), new[] { link });
            }
            PaintSpecialBranches(graphics);
            foreach (var node in nodes.Values) {
                var area = new Rectangle(node.Portrait.X - P(38), node.Portrait.Bottom + P(1),
                    node.Portrait.Width + P(76), P(21));
                var format = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsClipping |
                    TextFormatFlags.PreserveGraphicsTranslateTransform;
                if (node.Sim != null)
                    TextRenderer.DrawText(graphics, node.Sim.Name, MapStyle.Button, area, RelationshipChip.Ink, format);
                area.Offset(0, P(20));
                TextRenderer.DrawText(graphics, node.Role, MapStyle.Body, area, MapStyle.SoftInk, format);
            }
        }

        private void PaintSpecialBranches(Graphics graphics)
        {
            foreach (var branch in specialBranches)
            {
                var links = new[] { branch.Link };
                int marriageSegment = branch.MarriageSegment;
                if (marriageSegment == 0 && SpecialFamilyLinks.IsParentSiblingSpouse(branch.Link.Operation))
                    marriageSegment = Keys.Equals(branch.Route[0], SocialPairs.SimKey(branch.Link.First)) ? branch.Route.Length - 1 : 1;
                using (var pen = LinePen(genealogy.IsQueued(branch.Link)))
                    for (int index = 1; index < branch.Route.Length; index++)
                    {
                        var first = nodes[branch.Route[index - 1]].Portrait;
                        var second = nodes[branch.Route[index]].Portrait;
                        PaintSpecialSegment(graphics, pen, first, second, links);
                        if (index == marriageSegment && first.Y == second.Y)
                            PaintMarriageMark(graphics, pen.Color, (first.X + first.Width / 2 + second.X + second.Width / 2) / 2,
                                first.Y + first.Height / 2);
                    }
            }
            foreach (var node in nodes.Values.Where(node => node.Sim == null))
            {
                using (var fill = new SolidBrush(Color.FromArgb(233, 236, 237)))
                using (var rim = new Pen(Color.FromArgb(149, 158, 162), Math.Max(1, P(2)))) {
                    graphics.FillEllipse(fill, node.Portrait);
                    graphics.DrawEllipse(rim, node.Portrait);
                }
                TextRenderer.DrawText(graphics, "?", MapStyle.Heading, node.Portrait, MapStyle.SoftInk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
            }
        }

        private void PaintMarriageMark(Graphics graphics, Color ink, int x, int y)
        {
            int radius = P(6), step = P(4);
            using (var fill = new SolidBrush(BackColor))
            using (var pen = new Pen(ink, Math.Max(1, P(2)))) {
                graphics.FillRectangle(fill, x - radius - step, y - radius - 1, (radius + step) * 2, radius * 2 + 2);
                graphics.DrawEllipse(pen, x - radius - step, y - radius, 2 * radius, 2 * radius);
                graphics.DrawEllipse(pen, x - radius + step, y - radius, 2 * radius, 2 * radius);
            }
        }

        private void PaintSpecialSegment(Graphics graphics, Pen pen, Rectangle first, Rectangle second, FamilyRelationshipChange[] links)
        {
            int firstX = first.Left + first.Width / 2, secondX = second.Left + second.Width / 2;
            if (first.Y == second.Y)
            {
                int y = first.Y + first.Height / 2;
                DrawBranch(graphics, pen, new Point(firstX < secondX ? first.Right : first.Left, y),
                    new Point(firstX < secondX ? second.Left : second.Right, y), links);
                return;
            }
            int firstY = first.Y < second.Y ? first.Bottom : first.Top;
            int secondY = first.Y < second.Y ? second.Top : second.Bottom;
            int joint = (firstY + secondY) / 2;
            DrawBranch(graphics, pen, new Point(firstX, firstY), new Point(firstX, joint), links);
            DrawBranch(graphics, pen, new Point(firstX, joint), new Point(secondX, joint), links);
            DrawBranch(graphics, pen, new Point(secondX, joint), new Point(secondX, secondY), links);
        }

        private void DrawBranch(Graphics graphics, Pen pen, Point start, Point end, FamilyRelationshipChange[] links)
        {
            graphics.DrawLine(pen, start, end);
            branches.Add(new Branch { Start = start, End = end, Links = links });
        }

        private Pen LinePen(bool queued)
        {
            return new Pen(queued ? Color.FromArgb(86, 136, 143) : Color.FromArgb(146, 175, 179), Math.Max(1, P(2))) {
                DashStyle = queued ? DashStyle.Dash : DashStyle.Solid };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (menu != null) menu.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }

        private static int CenterX(Node node) { return node.Portrait.X + node.Portrait.Width / 2; }
        private static string Key(SocialTarget sim) { return SocialPairs.SimKey(sim.Reference); }
        private static bool Same(SocialTarget a, SocialTarget b)
        {
            return a != null && b != null && SocialPairs.IsSameSim(a.Reference, b.Reference);
        }
        private int P(float value) { return MapStyle.Pixels(this, value); }
        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }

        private sealed class TreeSurface : Panel
        {
            private readonly RelationshipTreePanel owner;
            internal TreeSurface(RelationshipTreePanel owner) { this.owner = owner; DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); owner.PaintTree(e.Graphics); }
            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Right) owner.OpenBranchMenu(e.Location);
            }
        }

        private sealed class PortraitButton : UiShapeButton
        {
            private readonly RelationshipTreePanel owner;
            private readonly SocialTarget sim;
            internal PortraitButton(RelationshipTreePanel owner, SocialTarget sim)
            {
                this.owner = owner;
                this.sim = sim;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                Cursor = owner.AllowCenterNavigation ? Cursors.Hand : Cursors.Default;
                MouseUp += (sender, args) => {
                    if (args.Button == MouseButtons.Right) owner.OpenNodeMenu(sim, this);
                };
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                int inset = MapStyle.Pixels(this, 2);
                if (Width <= inset * 2 || Height <= inset * 2) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.Draw(e.Graphics, this, sim, Rectangle.Inflate(ClientRectangle, -inset, -inset),
                    owner.photos, Same(sim, owner.focus));
                PaintFocusRing(e.Graphics, Height / 2f, MapStyle.SoftInk);
            }
            protected override bool ProcessCmdKey(ref Message message, Keys keyData)
            {
                if (keyData == System.Windows.Forms.Keys.Apps ||
                    keyData == (System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.F10)) {
                    owner.OpenNodeMenu(sim, this);
                    return true;
                }
                return base.ProcessCmdKey(ref message, keyData);
            }
        }
    }
}
