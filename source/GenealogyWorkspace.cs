using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class GenealogyWorkspace : UserControl
    {
        private readonly FamilyWorkspaceView.DoorPanel top = new FamilyWorkspaceView.DoorPanel();
        private readonly FamilyWorkspaceView.DoorPanel left = new FamilyWorkspaceView.DoorPanel();
        private readonly FamilyWorkspaceView.DoorPanel right = new FamilyWorkspaceView.DoorPanel();
        private readonly FamilyWorkspaceView.DoorPanel bottom = new FamilyWorkspaceView.DoorPanel();
        private readonly RelationshipMemberTabs centerTabs, candidateTabs;
        private readonly RelationshipFamilyPanel picker;
        private readonly RelationshipTreePanel tree;
        private readonly RelationshipDraft social;
        private readonly RelationshipGenealogy genealogy;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly SocialTarget[] directory;
        private readonly Func<Bitmap> captureMap;
        private readonly Timer transition = new Timer { Interval = 15 };
        private readonly Timer refreshMap = new Timer { Interval = 100 };
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly UiSlideLayer slide = new UiSlideLayer();
        private readonly Label centerTitle, centerHome, candidateTitle, candidateHome, treeTitle;
        private readonly RelationshipChip close, cancel, apply;
        private readonly bool canWrite;
        private Bitmap mapFrame;
        private double openness;
        private SocialTarget candidate;

        internal event Action Applied;
        internal event Action Cancelled;

        internal GenealogyWorkspace(string heading, IEnumerable<SocialTarget> actors, IEnumerable<SocialTarget> targets,
            RelationshipDraft social, RelationshipGenealogy genealogy, bool canWrite, Func<Bitmap> captureMap)
        {
            Dock = DockStyle.Fill;
            Font = MapStyle.Body;
            ForeColor = RelationshipChip.Ink;
            AccessibleName = L("혈연 편집", "Genealogy editor");
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            this.social = social;
            this.genealogy = genealogy;
            this.canWrite = canWrite;
            this.captureMap = captureMap;
            var home = actors.ToArray();
            directory = home.Concat(targets).GroupBy(sim => SocialPairs.SimKey(sim.Reference), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).ToArray();
            photos = new FamilyWorkspaceView.PhotoCache(this, ignored => {
                foreach (var panel in Doors()) panel.Invalidate(true);
            });

            centerTitle = Caption(L("중심 심", "Center Sim"), true);
            centerHome = Caption(heading, false);
            candidateTitle = Caption(L("연결할 심", "Sim to link"), true);
            candidateHome = Caption("", false);
            treeTitle = Caption(L("혈연 족보", "Family tree"), true);
            close = new RelationshipChip("×") { AccessibleName = L("혈연 패널 닫기", "Close genealogy panels") };
            close.Click += (sender, args) => RequestCancel();
            cancel = new RelationshipChip(L("취소", "Cancel")) {
                AccessibleDescription = L("지도에서 처음 선택한 부지로 돌아갑니다.", "Return to the original lot on the map.")
            };
            cancel.Click += (sender, args) => RequestCancel();
            apply = new RelationshipChip(L("✓  혈연 적용", "✓  Apply family links")) {
                Face = Color.FromArgb(45, 103, 112), Border = Color.FromArgb(33, 79, 87), ForeColor = Color.White,
                Enabled = false, AccessibleName = L("혈연 적용", "Apply family links") };
            apply.Click += (sender, args) => { if (Applied != null) Applied(); };

            tree = new RelationshipTreePanel(directory, photos, genealogy, canWrite) { KeepCandidateAfterLink = true };
            tree.CenterChanged += UpdateCenter;
            tree.FamilyChanged += UpdateApply;
            centerTabs = new RelationshipMemberTabs(photos) { AccessibleName = L("중심 심 선택", "Choose the center Sim") };
            centerTabs.MemberSelected += tree.CenterOn;
            candidateTabs = new RelationshipMemberTabs(photos) { AccessibleName = L("연결할 심 선택", "Choose the Sim to link") };
            candidateTabs.MemberSelected += member => {
                candidate = member;
                tree.SelectCandidate(member);
            };
            picker = new RelationshipFamilyPanel(directory, photos);
            picker.HouseholdSelected += UpdateCandidates;

            top.Controls.AddRange(new Control[] { centerTitle, centerHome, centerTabs, close });
            left.Controls.Add(picker);
            right.Controls.AddRange(new Control[] { treeTitle, tree, cancel, apply });
            bottom.Controls.AddRange(new Control[] { candidateTitle, candidateHome, candidateTabs });
            Controls.AddRange(Doors());
            Controls.Add(slide);

            transition.Tick += (sender, args) => {
                double progress = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / 480);
                openness = progress * progress * (3 - 2 * progress);
                if (progress >= 1) FinishSlides();
                else slide.PaintFrame(openness);
            };
            refreshMap.Tick += (sender, args) => { refreshMap.Stop(); CaptureMap(); };
            tree.ShowRoot(home.FirstOrDefault());
            UpdateCenter(tree.Center);
        }

        internal void AnimateOpen()
        {
            CaptureMap();
            PositionPanels();
            if (!SystemInformation.IsMenuAnimationEnabled || Width < P(80) || Height < P(140)) {
                FinishSlides();
                return;
            }
            openness = 0;
            slide.BeginFrame(openness, PaintBackdrop);
            slide.CapturePart(left, new Point(-left.Right, 0), P(24), true);
            slide.CapturePart(right, new Point(Width - right.Left, 0), P(24), true);
            slide.CapturePart(top, new Point(0, -top.Bottom), P(24), true);
            slide.CapturePart(bottom, new Point(0, Height - bottom.Top), P(24), true);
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

        private void UpdateCenter(SocialTarget center)
        {
            centerHome.Text = center == null ? "" : center.Household + " · " + center.Lot;
            centerTabs.SetMembers(directory.Where(sim => SameHousehold(center, sim)), center);
            picker.SetFamilySearchMode(center, sim => genealogy.IsFamily(center, sim),
                sim => social.Read(center, sim).Friendship, sim => social.Read(center, sim).Romance);
            UpdateCandidates(picker.SelectedHousehold);
        }

        private static bool SameHousehold(SocialTarget center, SocialTarget sim)
        {
            return center != null && String.Equals(RelationshipHousehold.Scope(center), RelationshipHousehold.Scope(sim),
                StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateCandidates(RelationshipHousehold household)
        {
            var center = tree.Center;
            var eligible = household == null ? new SocialTarget[0] :
                household.Members.Where(member => member.CanEditFamily &&
                    (center == null || !SocialPairs.IsSameSim(center.Reference, member.Reference))).ToArray();
            candidate = candidate == null ? null : eligible.FirstOrDefault(member => SocialPairs.IsSameSim(candidate.Reference, member.Reference));
            candidateHome.Text = household == null ? L("왼쪽에서 가구 선택", "Choose a household") : household.Name;
            candidateTabs.SetMembers(eligible, candidate);
            tree.SetCandidate(candidate);
        }

        private void UpdateApply() { apply.Enabled = canWrite && genealogy.Changed; }

        internal void HandleEscape()
        {
            if (!tree.TryCancelSelection()) RequestCancel();
        }

        private void RequestCancel()
        {
            if (genealogy.Changed && MessageBox.Show(this,
                L("아직 적용하지 않은 혈연 변경을 취소하고 부지로 돌아갈까요?",
                    "Discard unapplied family links and return to the lot?"),
                L("혈연 편집 취소", "Cancel family tree edits"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (Cancelled != null) Cancelled();
        }

        internal void CaptureMap()
        {
            if (IsDisposed || captureMap == null || Width < 2 || Height < 2) return;
            Bitmap next = captureMap();
            if (next == null) return;
            Bitmap previous = mapFrame;
            mapFrame = next;
            if (previous != null) previous.Dispose();
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            PaintBackdrop(e.Graphics, e.ClipRectangle, 1);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var panel in Doors())
                if (panel.Width >= 4 && panel.Height >= 4) UiSlideLayer.PaintPanelShadow(e.Graphics, panel.Bounds, P(24), this);
        }

        private void PaintBackdrop(Graphics graphics, Rectangle clip, double progress)
        {
            using (var solid = new SolidBrush(Color.FromArgb(88, 107, 103))) graphics.FillRectangle(solid, clip);
            UiSlideLayer.PaintMap(graphics, mapFrame, ClientSize);
            using (var curtain = new SolidBrush(Color.FromArgb(32 + (int)(115 * progress), 19, 29, 38)))
                graphics.FillRectangle(curtain, clip);
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (centerTabs == null) return;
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
            if (centerTabs == null || Width < P(80) || Height < P(140)) return;
            int margin = P(18), gap = P(17), topHeight = P(74), bottomHeight = P(78);
            int contentWidth = Width - 2 * margin;
            int topWidth = Math.Min(contentWidth, Math.Max(P(625), (int)(Width * .73)));
            int leftWidth = Math.Min(P(384), Math.Max(P(237), (int)(contentWidth * .285)));
            int rightWidth = Math.Max(1, contentWidth - leftWidth - gap);
            int contentTop = topHeight + margin + gap;
            int bottomTop = Height - margin - bottomHeight;
            int contentHeight = Math.Max(1, bottomTop - contentTop - gap);
            int bottomWidth = Math.Min(contentWidth, Math.Max(P(622), (int)(Width * .76)));
            SetDoor(top, (Width - topWidth) / 2, margin, topWidth, topHeight);
            SetDoor(left, margin, contentTop, leftWidth, contentHeight);
            SetDoor(right, margin + leftWidth + gap, contentTop, rightWidth, contentHeight);
            SetDoor(bottom, (Width - bottomWidth) / 2, bottomTop, bottomWidth, bottomHeight);
            LayoutDoors();
        }

        private bool SetDoor(Control panel, int x, int y, int width, int height)
        {
            bool changed = panel.Width != width || panel.Height != height || panel.Region == null;
            panel.SetBounds(x, y, width, height);
            if (!changed || width < 3 || height < 3) return changed;
            using (var path = MapStyle.Round(panel.ClientRectangle, P(24))) {
                var previous = panel.Region;
                panel.Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
            return changed;
        }

        private void LayoutDoors()
        {
            int pad = P(17), footer = P(47), titleWidth = P(161);
            left.Padding = new Padding(P(14), P(12), P(12), P(10));
            close.SetBounds(top.Width - P(39), P(9), P(28), P(28));
            LayoutTabs(top, centerTitle, centerHome, centerTabs, close.Left - P(5), titleWidth);
            LayoutTabs(bottom, candidateTitle, candidateHome, candidateTabs, bottom.Width - pad, titleWidth);

            treeTitle.SetBounds(pad, P(6), Math.Max(1, right.Width - pad * 2), P(39));
            tree.SetBounds(pad, P(45), Math.Max(1, right.Width - pad * 2), Math.Max(1, right.Height - footer - P(49)));
            apply.SetBounds(Math.Max(pad, right.Width - pad - P(172)), Math.Max(0, right.Height - P(42)), P(172), P(33));
            cancel.SetBounds(Math.Max(pad, apply.Left - P(92)), apply.Top, P(83), apply.Height);
        }

        private void LayoutTabs(Control door, Label title, Label subtitle, Control tabs, int rightEdge, int titleWidth)
        {
            int x = P(17);
            title.SetBounds(x, P(6), titleWidth, P(31));
            subtitle.SetBounds(x, P(36), titleWidth, P(27));
            int start = x + titleWidth + P(10);
            tabs.SetBounds(start, P(10), Math.Max(1, rightEdge - start), door.Height - P(18));
        }

        private static Label Caption(string text, bool heading)
        {
            return new Label { Text = text, AutoEllipsis = true, UseMnemonic = false, Font = heading ? MapStyle.Heading : MapStyle.Body,
                ForeColor = heading ? RelationshipChip.Ink : MapStyle.SoftInk, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }

        private Control[] Doors() { return new Control[] { left, right, top, bottom }; }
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
