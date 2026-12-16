using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class RelationshipWorkspace : UserControl
    {
        private readonly FamilyWorkspaceView.DoorPanel top = new FamilyWorkspaceView.DoorPanel();
        private readonly FamilyWorkspaceView.DoorPanel left = new FamilyWorkspaceView.DoorPanel();
        private readonly FamilyWorkspaceView.DoorPanel right = new FamilyWorkspaceView.DoorPanel();
        private readonly RelationshipMemberTabs memberTabs, targetTabs;
        private readonly RelationshipFamilyPanel picker;
        private readonly RelationshipGraph graph;
        private readonly RelationshipTreePanel tree;
        private readonly RelationshipMemoryPanel memory;
        private readonly RelationshipDraft social;
        private readonly RelationshipGenealogy genealogy;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly List<SocialTarget> members;
        private readonly RelationshipHousehold ownHousehold;
        private readonly Func<Bitmap> captureMap;
        private readonly Timer transition = new Timer { Interval = 15 };
        private readonly Timer refreshMap = new Timer { Interval = 100 };
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly UiSlideLayer slide = new UiSlideLayer();
        private readonly Label topTitle, topHome, targetTitle, targetHome, relationshipTitle, treeTitle;
        private readonly RelationshipChip close, dna, apply, cancel, clearHousehold;
        private readonly Panel viewport, content, footerRule;
        private readonly bool canWriteFamily;
        private Bitmap mapFrame;
        private double openness;
        private bool inTree;
        private int memoryHeight = -1;
        private SocialTarget subject, target;
        private SocialTarget previousSubject, previousTarget;
        private Action<SocialTarget> restorePicker;

        internal event Action Applied;
        internal event Action Cancelled;

        internal RelationshipWorkspace(string heading, List<SocialTarget> actors, IEnumerable<SocialTarget> candidates,
            RelationshipDraft social, RelationshipGenealogy genealogy, bool canWriteFamily, Func<Bitmap> captureMap)
        {
            Dock = DockStyle.Fill;
            Font = MapStyle.Body;
            ForeColor = RelationshipChip.Ink;
            AccessibleName = L("관계 편집", "Relationship editor");
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            this.social = social;
            this.genealogy = genealogy;
            this.canWriteFamily = canWriteFamily;
            this.captureMap = captureMap;
            members = actors;
            ownHousehold = actors.Count == 0 ? null : new RelationshipHousehold(actors);
            var directory = candidates.ToArray();
            photos = new FamilyWorkspaceView.PhotoCache(this, ignored => { left.Invalidate(true); right.Invalidate(true); top.Invalidate(true); });

            topTitle = Caption(L("내 가구원", "My household"), true);
            topHome = Caption(heading.Replace(" · ", Environment.NewLine), false);
            close = new RelationshipChip("×") { AccessibleName = L("관계 패널 닫기", "Close relationship panels") };
            close.Click += (sender, args) => RequestCancel();
            memberTabs = new RelationshipMemberTabs(photos) { AccessibleName = L("관계를 편집할 내 심", "My Sim to edit") };
            memberTabs.MemberSelected += SelectSubject;
            top.Controls.AddRange(new Control[] { topTitle, topHome, memberTabs, close });

            picker = new RelationshipFamilyPanel(directory, photos) { Dock = DockStyle.Fill };
            left.Controls.Add(picker);
            picker.HouseholdSelected += family => { if (!inTree) ShowHousehold(family); };
            picker.DnaMemberSelected += sim => { if (inTree) tree.ChooseRelative(sim, picker); };

            viewport = new Panel { AutoScroll = true, BackColor = Color.FromArgb(249, 252, 252), TabStop = false };
            content = new Panel { BackColor = viewport.BackColor };
            viewport.Controls.Add(content);
            footerRule = new Panel { BackColor = Color.FromArgb(221, 232, 233), TabStop = false };
            apply = new RelationshipChip(L("✓  관계 적용", "✓  Apply relationships")) {
                Face = Color.FromArgb(45, 103, 112), Border = Color.FromArgb(33, 79, 87), ForeColor = Color.White,
                AccessibleName = L("관계 적용", "Apply relationships") };
            apply.Click += (sender, args) => { if (Applied != null) Applied(); };
            cancel = new RelationshipChip(L("취소", "Cancel")) {
                AccessibleName = L("관계 편집 취소하고 지도로", "Cancel relationship editing and return to the map")
            };
            cancel.Click += (sender, args) => RequestCancel();
            right.Controls.AddRange(new Control[] { viewport, footerRule, apply, cancel });

            targetTitle = Caption(L("상대 심", "Other Sim"), true);
            targetHome = Caption("", false);
            clearHousehold = new RelationshipChip(L("‹ 내 가구로", "‹ My household")) {
                Visible = false, AccessibleName = L("상대 가구 선택을 지우고 내 가구원 보기", "Clear the other household and show my household")
            };
            clearHousehold.Click += (sender, args) => {
                picker.ClearHouseholdSelection();
                var first = targetTabs.Controls.OfType<Button>().FirstOrDefault() ?? memberTabs.Controls.OfType<Button>().FirstOrDefault();
                if (first != null) first.Focus();
            };
            targetTabs = new RelationshipMemberTabs(photos) { AccessibleName = L("상대 가구원 선택", "Choose a member of the other household") };
            targetTabs.MemberSelected += sim => { target = sim; RefreshPair(); };
            relationshipTitle = Caption(L("관계", "Relationship"), true);
            dna = new RelationshipChip(L("혈연", "Family tree")) { Mark = RelationshipMark.Dna, AccessibleName = L("혈연 족보 열기", "Open family tree") };
            dna.Click += (sender, args) => SetTreeMode(!inTree);
            graph = new RelationshipGraph(photos);
            graph.ScoresChanged += (friendship, romance, dating) => { social.SetScores(subject, target, friendship, romance, dating); RefreshPair(); };
            graph.CrushChanged += (forward, add) => ChangeMemory(RelationshipDraft.Crush, forward, add);
            graph.UndoRequested += () => { social.Undo(subject, target); RefreshPair(); };
            memory = new RelationshipMemoryPanel(SocialSentimentCatalog.Options) { Dock = DockStyle.None };
            memory.ChangeRequested += ChangeMemory;
            memory.SizeChanged += (sender, args) => { if (memory.Height != memoryHeight) { memoryHeight = memory.Height; LayoutRight(); } };
            content.Controls.AddRange(new Control[] { targetTitle, targetHome, clearHousehold, targetTabs, relationshipTitle, dna, graph, memory });

            treeTitle = Caption(L("혈연 족보", "Family tree"), true);
            treeTitle.Visible = false;
            tree = new RelationshipTreePanel(directory.Concat(actors), photos, genealogy, canWriteFamily) { Visible = false,
                AllowCenterNavigation = false };
            tree.AddRequested += ShowDnaTargets;
            tree.FamilyChanged += UpdateApply;
            right.Controls.AddRange(new Control[] { tree, treeTitle });

            Controls.AddRange(new Control[] { left, right, top, slide });
            transition.Tick += (sender, args) => {
                double progress = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / 480);
                openness = progress * progress * (3 - 2 * progress);
                if (progress >= 1) FinishSlides();
                else slide.PaintFrame(openness);
            };
            refreshMap.Tick += (sender, args) => { refreshMap.Stop(); CaptureMap(); };
            SelectSubject(members.FirstOrDefault());
        }

        internal void AnimateOpen()
        {
            CaptureMap();
            PositionPanels();
            if (!SystemInformation.IsMenuAnimationEnabled || Width < P(80) || Height < P(120)) {
                FinishSlides();
                return;
            }
            openness = 0;
            slide.BeginFrame(openness, PaintBackdrop);
            slide.CapturePart(left, new Point(-left.Right, 0), P(24), true);
            slide.CapturePart(right, new Point(Width - right.Left, 0), P(24), true);
            slide.CapturePart(top, new Point(0, -top.Bottom), P(24), true);
            slide.ShowFrames();
            elapsed.Restart();
            transition.Start();
        }

        private void FinishSlides()
        {
            transition.Stop();
            openness = 1;
            slide.EndFrames();
            Invalidate(true);
        }

        private void SelectSubject(SocialTarget member)
        {
            subject = member;
            memberTabs.SetMembers(members, subject);
            if (inTree) {
                tree.SetCandidate(null);
                tree.ShowRoot(subject);
                ShowDnaTargets(null);
            }
            else {
                picker.SetRelationshipMode(subject);
                ShowHousehold(picker.SelectedHousehold);
            }
        }

        private void ShowHousehold(RelationshipHousehold family)
        {
            var displayedHousehold = family ?? ownHousehold;
            var candidates = displayedHousehold == null ? new SocialTarget[0] : displayedHousehold.Members.Where(sim => subject == null ||
                !SocialPairs.IsSameSim(sim.Reference, subject.Reference)).ToArray();
            target = candidates.FirstOrDefault(sim => target != null && SocialPairs.IsSameSim(sim.Reference, target.Reference));
            clearHousehold.Visible = family != null;
            targetHome.Text = displayedHousehold == null ? "" :
                displayedHousehold.Name + " · " + displayedHousehold.Lot + " · " + displayedHousehold.World;
            targetTabs.SetMembers(candidates, target);
            RefreshPair();
        }

        private void RefreshPair()
        {
            var state = social.Read(subject, target);
            if (state.CanRomance && genealogy.HasFamilyConnection(subject.Reference, target.Reference)) {
                state.CanRomance = false;
                state.CanDate = state.CanDate && state.Dating;
            }
            graph.ShowPair(subject, target, state);
            memory.SetPair(subject, target, state.Memories, state.CanEdit);
            UpdateApply();
            LayoutRight();
        }

        private void ChangeMemory(ulong id, bool forward, bool add)
        {
            if (!social.SetMemory(subject, target, id, forward, add)) {
                MessageBox.Show(this, L("이 방향에는 기억을 더 추가할 수 없습니다. 같은 방향의 기존 기억을 확인해 주세요.",
                    "This direction cannot accept another memory. Check the memories already assigned in this direction."), L("기억", "Memories"));
                return;
            }
            RefreshPair();
        }

        private void SetTreeMode(bool enabled)
        {
            if (enabled == inTree) return;
            if (enabled) {
                previousSubject = subject;
                previousTarget = target;
                restorePicker = picker.CaptureRelationshipSelection();
            }
            inTree = enabled;
            tree.Visible = treeTitle.Visible = enabled;
            viewport.Visible = cancel.Visible = !enabled;
            dna.Text = enabled ? L("관계로", "Relationships") : L("혈연", "Family tree");
            dna.AccessibleName = enabled ? L("관계로 돌아가기", "Return to relationships") : L("혈연 족보 열기", "Open family tree");
            dna.Parent.Controls.Remove(dna);
            if (enabled) {
                right.Controls.Add(dna);
                dna.BringToFront();
                LayoutRight();
                tree.CancelSelection();
                tree.SetCandidate(null);
                tree.ShowRoot(subject);
                ShowDnaTargets(null);
            }
            else {
                content.Controls.Add(dna);
                subject = previousSubject;
                memberTabs.SetMembers(members, subject);
                if (restorePicker != null) restorePicker(subject);
                restorePicker = null;
                target = previousTarget;
                ShowHousehold(picker.SelectedHousehold);
            }
            LayoutRight();
        }

        internal bool TryBackFromTree()
        {
            if (!inTree) return false;
            if (!tree.TryCancelSelection()) SetTreeMode(false);
            return true;
        }

        internal void RequestCancel()
        {
            if (TryBackFromTree()) return;
            if ((social.Changed || genealogy.Changed) && MessageBox.Show(this,
                L("이번에 적용하지 않은 관계 편집을 취소하고 지도로 돌아갈까요?",
                    "Discard the unapplied relationship edits and return to the map?"),
                L("관계 편집 취소", "Cancel relationship editing"), MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (Cancelled != null) Cancelled();
        }

        private void ShowDnaTargets(SocialTarget anchor)
        {
            if (anchor == null) { picker.SetRelationshipMode(subject); return; }
            picker.SetDnaMode(anchor, sim => genealogy.IsFamily(anchor, sim),
                sim => social.Read(anchor, sim).Friendship, sim => social.Read(anchor, sim).Romance);
        }

        private void UpdateApply() { apply.Enabled = social.Changed || (canWriteFamily && genealogy.Changed); }

        internal void CaptureMap()
        {
            if (IsDisposed || Width < 2 || Height < 2) return;
            Bitmap next = captureMap();
            if (next == null) return;
            var previous = mapFrame;
            mapFrame = next;
            if (previous != null) previous.Dispose();
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            PaintBackdrop(e.Graphics, e.ClipRectangle, 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var panel in new Control[] { left, right, top }) {
                if (panel.Width < 4 || panel.Height < 4) continue;
                UiSlideLayer.PaintPanelShadow(e.Graphics, panel.Bounds, P(24), this);
            }
        }

        private void PaintBackdrop(Graphics graphics, Rectangle clip, double progress)
        {
            using (var solid = new SolidBrush(Color.FromArgb(88, 107, 103))) graphics.FillRectangle(solid, clip);
            UiSlideLayer.PaintMap(graphics, mapFrame, ClientSize);
            using (var curtain = new SolidBrush(Color.FromArgb(30 + (int)(112 * progress), 19, 29, 38)))
                graphics.FillRectangle(curtain, clip);
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (memberTabs == null) return;
            RelayoutForDpi();
        }

        internal void RelayoutForDpi()
        {
            if (slide.Visible) FinishSlides();
            PositionPanels();
            if (mapFrame != null) { refreshMap.Stop(); refreshMap.Start(); }
        }

        private void PositionPanels()
        {
            if (memberTabs == null || Width < P(80) || Height < P(120)) return;
            int margin = P(19), gap = P(19), topHeight = P(78);
            int contentWidth = Width - 2 * margin;
            int topWidth = Math.Min(contentWidth, Math.Max(P(640), (int)(Width * .70)));
            int leftWidth = Math.Min(P(395), Math.Max(P(244), (int)(contentWidth * .272)));
            int rightWidth = Math.Max(1, contentWidth - leftWidth - gap);
            int contentTop = topHeight + margin + gap;
            int contentHeight = Math.Max(1, Height - contentTop - margin);
            SetDoor(top, (Width - topWidth) / 2, margin, topWidth, topHeight);
            SetDoor(left, margin, contentTop, leftWidth, contentHeight);
            SetDoor(right, margin + leftWidth + gap, contentTop, rightWidth, contentHeight);
            left.Padding = new Padding(P(14), P(12), P(12), P(10));
            LayoutTop();
            LayoutRight();
        }

        private void SetDoor(Control panel, int x, int y, int width, int height)
        {
            bool sizeChanged = panel.Width != width || panel.Height != height || panel.Region == null;
            panel.SetBounds(x, y, width, height);
            if (!sizeChanged || width < 3 || height < 3) return;
            using (var path = MapStyle.Round(panel.ClientRectangle, P(24))) {
                var old = panel.Region;
                panel.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        private void LayoutTop()
        {
            int pad = P(18), titleWidth = Math.Min(P(187), Math.Max(P(115), top.Width / 4));
            topTitle.SetBounds(pad, P(9), titleWidth, P(30));
            topHome.SetBounds(pad, P(37), titleWidth, P(33));
            close.SetBounds(top.Width - P(39), P(8), P(28), P(28));
            memberTabs.SetBounds(pad + titleWidth + P(7), P(14), Math.Max(1, close.Left - pad - titleWidth - P(15)), P(50));
        }

        private void LayoutRight()
        {
            if (right.Width < 4 || dna == null || tree == null) return;
            int pad = P(17), footer = P(53), titleHeight = P(39);
            int available = Math.Max(1, right.Width - pad * 2);
            int bodyHeight = Math.Max(1, right.Height - footer - P(8));
            viewport.SetBounds(pad, P(8), available, bodyHeight);
            footerRule.SetBounds(pad, Math.Max(0, right.Height - footer), available, 1);
            apply.SetBounds(Math.Max(pad, right.Width - pad - P(169)), Math.Max(0, right.Height - P(44)), P(169), P(34));
            cancel.SetBounds(Math.Max(pad, apply.Left - P(108)), apply.Top, P(100), apply.Height);
            if (inTree) {
                treeTitle.SetBounds(pad, P(6), P(170), P(37));
                tree.SetBounds(pad, P(48), available, Math.Max(1, bodyHeight - P(45)));
                dna.SetBounds(right.Width - pad - P(133), P(9), P(133), P(33));
                return;
            }
            int visibleMemory = Math.Max(P(80), Math.Min(P(131), memory.Height));
            int graphHeight = Math.Max(P(145), Math.Min(P(213), bodyHeight - P(164) - visibleMemory));
            int memoryTop = P(143) + graphHeight + P(11);
            int height = memoryTop + Math.Max(P(28), memory.Height) + P(10);
            int width = Math.Max(1, available - (height > bodyHeight ? MapStyle.VerticalScrollWidth(viewport) : 0));
            content.Size = new Size(width, height);
            targetTitle.SetBounds(0, P(5), P(104), titleHeight);
            clearHousehold.SetBounds(Math.Max(0, width - P(130)), P(8), P(128), P(32));
            targetHome.SetBounds(P(113), P(5), Math.Max(1, width - P(clearHousehold.Visible ? 252 : 115)), titleHeight);
            targetTabs.SetBounds(0, P(48), width, P(51));
            relationshipTitle.SetBounds(0, P(107), P(130), P(32));
            dna.SetBounds(Math.Max(0, width - P(113)), P(106), P(110), P(31));
            graph.SetBounds(0, P(143), width, graphHeight);
            memory.SetBounds(0, memoryTop, width, memory.Height);
            viewport.AutoScrollMinSize = new Size(0, height);
        }

        private static Label Caption(string text, bool heading)
        {
            return new Label { Text = text, AutoEllipsis = true, UseMnemonic = false, Font = heading ? MapStyle.Heading : MapStyle.Body,
                ForeColor = heading ? RelationshipChip.Ink : MapStyle.SoftInk, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }

        private int P(float value) { return MapStyle.Pixels(this, value); }
        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                transition.Dispose();
                refreshMap.Dispose();
                if (mapFrame != null) { mapFrame.Dispose(); mapFrame = null; }
                if (photos != null) photos.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
