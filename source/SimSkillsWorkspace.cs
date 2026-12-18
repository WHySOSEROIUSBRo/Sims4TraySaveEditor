using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace : UserControl
    {
        private static readonly Color PanelSurface = Color.FromArgb(251, 252, 252);
        private readonly FamilyWorkspaceView.DoorPanel top = new FamilyWorkspaceView.DoorPanel(PanelSurface);
        private readonly FamilyWorkspaceView.DoorPanel left = new FamilyWorkspaceView.DoorPanel(PanelSurface);
        private readonly FamilyWorkspaceView.DoorPanel center = new FamilyWorkspaceView.DoorPanel(PanelSurface);
        private readonly Timer transition = new Timer { Interval = 15 };
        private readonly Timer refreshMap = new Timer { Interval = 100 };
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly UiSlideLayer slide = new UiSlideLayer();
        private readonly ToolTip tips = new ToolTip();
        private readonly Func<Bitmap> captureMap;
        private SimSkillsMember[] members;
        private SocialTarget[] portraits;
        private Func<bool>[] dirty;
        private readonly bool careerOnly;
        private readonly string household;
        private readonly FamilyWorkspaceView.PhotoCache photos;
        private readonly RelationshipMemberTabs tabs;
        private readonly Label householdTitle, firstCaption, lastCaption, skillsTitle, skillEmpty, identity, speciesAge;
        private readonly TextBox firstName, lastName;
        private readonly Panel firstNameFrame, lastNameFrame;
        private readonly RelationshipChip close, sameSurname, cancel, apply;
        private readonly Panel skills, detailViewport, detailBody, footer;
        private readonly Control portrait;
        private Bitmap mapFrame;
        private SimSkillsMember selected;
        private double openness;
        private bool binding;

        internal event Action Applied;
        internal event Action Cancelled;
        internal IEnumerable<SimSkillsMember> Members { get { return members; } }
        internal bool CareerOnly { get { return careerOnly; } }
        internal string SelectedMemberKey { get { return selected == null ? null : selected.Key; } }

        internal SimSkillsWorkspace(string household, IEnumerable<SimSkillsMember> roster, Func<Bitmap> captureMap, bool careerOnly = false)
        {
            Dock = DockStyle.Fill;
            Font = MapStyle.Body;
            this.careerOnly = careerOnly;
            this.household = household;
            AccessibleName = careerOnly ? L("직업과 학교 편집", "Career and school editor") : L("심과 기술 편집", "Sim and skills editor");
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.captureMap = captureMap;
            members = roster.ToArray();
            dirty = members.SelectMany(member => WatchMember(member, careerOnly)).ToArray();
            portraits = BuildPortraits();
            photos = new FamilyWorkspaceView.PhotoCache(this, ignored => { tabs.Invalidate(true); portrait.Invalidate(); });

            householdTitle = Caption(household, true);
            tips.SetToolTip(householdTitle, household);
            firstCaption = Caption(L("이름", "First name"));
            lastCaption = Caption(L("성", "Last name"));
            firstName = NameBox(firstCaption.Text);
            lastName = NameBox(lastCaption.Text);
            firstNameFrame = NameFrame(firstName);
            lastNameFrame = NameFrame(lastName);
            firstName.TextChanged += (sender, args) => UpdateName();
            lastName.TextChanged += (sender, args) => UpdateName();
            close = new RelationshipChip("×") { AccessibleName = L("심 편집 닫기", "Close Sim editor") };
            close.Click += (sender, args) => RequestCancel();
            sameSurname = new RelationshipChip(L("모든 가족 구성원 같은 성으로", "Give everyone the same surname"));
            sameSurname.Click += (sender, args) => MatchSurnames();
            tabs = new RelationshipMemberTabs(photos, surface: PanelSurface) { AccessibleName = L("편집할 가구원 선택", "Choose a household member to edit") };
            tabs.MemberSelected += actor => SelectMember(members[Array.IndexOf(portraits, actor)]);
            top.Controls.AddRange(new Control[] { householdTitle, tabs, close, firstCaption, firstNameFrame, lastCaption, lastNameFrame, sameSurname });
            if (careerOnly) {
                firstCaption.Visible = firstNameFrame.Visible = lastCaption.Visible = lastNameFrame.Visible = sameSurname.Visible = false;
                close.AccessibleName = L("직업 편집 닫기", "Close career editor");
            }

            skillsTitle = Caption(L("기술", "Skills"), true);
            skillEmpty = Caption(L("기술 없음", "No skills"));
            skills = new Panel { AutoScroll = true, BackColor = Color.Transparent, AccessibleName = skillsTitle.Text };
            addSkill = new RelationshipChip(L("＋ 기술 추가", "＋ Add skill")) { Name = "AddSimSkill" };
            addSkill.Click += (sender, args) => OpenSkillPicker();
            left.Controls.AddRange(new Control[] { skillsTitle, skills, skillEmpty, addSkill });
            if (careerOnly) {
                skillsTitle.Visible = skills.Visible = skillEmpty.Visible = addSkill.Visible = false;
                BuildCareerCatalog();
            }

            portrait = new PortraitTile(PaintPortrait) { AccessibleName = L("선택한 심의 초상", "Selected Sim’s portrait") };
            identity = Caption(String.Empty, true);
            speciesAge = Caption(String.Empty);
            detailViewport = new Panel { AutoScroll = true, BackColor = PanelSurface };
            detailBody = new Panel { BackColor = PanelSurface };
            detailViewport.Controls.Add(detailBody);
            detailBody.Controls.AddRange(new[] { portrait, identity, speciesAge });
            footer = new Panel { BackColor = Color.FromArgb(219, 226, 230), TabStop = false };
            cancel = new RelationshipChip(L("취소", "Cancel"));
            cancel.Click += (sender, args) => RequestCancel();
            apply = new RelationshipChip(L("✓  편집 적용", "✓  Apply edits")) {
                Face = Color.FromArgb(47, 53, 59), Border = Color.FromArgb(42, 47, 52), ForeColor = Color.White, Enabled = false
            };
            apply.Click += (sender, args) => { if (Applied != null) Applied(); };
            center.Controls.AddRange(new Control[] { detailViewport, footer, cancel, apply });
            Controls.AddRange(new Control[] { left, center, top, slide });
            top.TabIndex = 0;
            left.TabIndex = 1;
            center.TabIndex = 2;

            transition.Tick += (sender, args) => {
                double progress = Math.Min(1, elapsed.Elapsed.TotalMilliseconds / 480);
                openness = progress * progress * (3 - 2 * progress);
                if (progress >= 1) FinishSlides();
                else slide.PaintFrame(openness);
            };
            refreshMap.Tick += (sender, args) => { refreshMap.Stop(); CaptureMap(); };
            SelectMember(members.FirstOrDefault());
        }

        internal void AnimateOpen()
        {
            CaptureMap();
            detailViewport.AutoScrollPosition = Point.Empty;
            openness = SystemInformation.IsMenuAnimationEnabled ? 0 : 1;
            PositionPanels();
            if (openness == 1 || Width < P(280) || Height < P(210)) { FinishSlides(); return; }
            slide.BeginFrame(openness, PaintBackdrop);
            slide.CapturePart(left, new Point(-left.Right, 0), P(24), true);
            slide.CapturePart(center, new Point(Width - center.Left, 0), P(24), true);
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
            var firstTab = tabs.Controls.OfType<Button>().FirstOrDefault();
            if (firstTab != null) firstTab.Focus();
            Invalidate(true);
        }

        internal void CaptureMap()
        {
            if (IsDisposed || captureMap == null || Width < 2 || Height < 2) return;
            var next = captureMap();
            if (next == null) return;
            if (mapFrame != null) mapFrame.Dispose();
            mapFrame = next;
            Invalidate();
        }

        internal void RequestCancel()
        {
            if (skillPicker != null && skillPicker.Visible) { CloseSkillPicker(); return; }
            if (traitPicker != null && traitPicker.Visible) { CloseTraitPicker(); return; }
            if (dirty.Any(changed => changed()) && MessageBox.Show(this,
                L("아직 적용하지 않은 편집을 취소하고 부지로 돌아갈까요?", "Discard unapplied edits and return to the lot?"),
                careerOnly ? L("직업 편집 취소", "Cancel career edits") : L("심 편집 취소", "Cancel Sim edits"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (Cancelled != null) Cancelled();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape) { RequestCancel(); return true; }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private void SelectMember(SimSkillsMember member)
        {
            CloseSkillPicker();
            CloseTraitPicker();
            selected = member;
            var actor = CurrentPortrait();
            tabs.SetMembers(portraits, actor);
            binding = true;
            firstName.Text = member == null ? String.Empty : member.FirstName ?? String.Empty;
            lastName.Text = member == null ? String.Empty : member.LastName ?? String.Empty;
            firstName.ReadOnly = lastName.ReadOnly = member == null || !member.CanRename;
            string renameHint = member != null && !member.CanRename ? L("이 심의 이름은 현재 수정할 수 없습니다.",
                "This Sim’s name cannot be edited here.") : null;
            tips.SetToolTip(firstName, renameHint);
            tips.SetToolTip(lastName, renameHint);
            firstName.AccessibleDescription = lastName.AccessibleDescription = renameHint;
            binding = false;
            sameSurname.Enabled = member != null && members.Length > 1;
            identity.Text = member == null ? String.Empty : member.DisplayName;
            speciesAge.Text = member == null ? String.Empty : String.Join("  ·  ", new[] { member.Species, member.Age }
                .Where(value => !String.IsNullOrWhiteSpace(value)));
            portrait.Invalidate();
            if (careerOnly) {
                FillCareerRows();
                FillCareerCatalog();
            } else {
                FillSkills();
                FillState();
            }
            LayoutPanels();
            RefreshApply();
        }

        private SocialTarget[] BuildPortraits()
        {
            return members.Select((member, index) => new SocialTarget {
                Reference = new SocialSimReference { SimId = (ulong)index + 1 },
                Name = member.DisplayName, Household = household, ThumbnailPath = member.ThumbnailPath,
                PortraitIsIndividual = !String.IsNullOrWhiteSpace(member.ThumbnailPath)
            }).ToArray();
        }

        internal void AcceptAppliedChanges(IEnumerable<SimSkillsMember> refreshedMembers)
        {
            string key = SelectedMemberKey;
            var skillsOffset = skills.AutoScrollPosition;
            var detailOffset = detailViewport.AutoScrollPosition;
            string query = careerOnly ? careerSearch.Text : null;
            members = refreshedMembers.ToArray();
            portraits = BuildPortraits();
            dirty = members.SelectMany(member => WatchMember(member, careerOnly)).ToArray();
            SelectMember(members.FirstOrDefault(member => member.Key == key) ?? members.FirstOrDefault());
            if (careerOnly) careerSearch.Text = query;
            else skills.AutoScrollPosition = new Point(-skillsOffset.X, -skillsOffset.Y);
            detailViewport.AutoScrollPosition = new Point(-detailOffset.X, -detailOffset.Y);
            RefreshApply();
        }

        private SocialTarget CurrentPortrait()
        {
            return selected == null ? null : portraits[Array.IndexOf(members, selected)];
        }

        private void UpdateName()
        {
            if (binding || selected == null || !selected.CanRename) return;
            selected.FirstName = firstName.Text;
            selected.LastName = lastName.Text;
            identity.Text = selected.DisplayName;
            UpdateTabName(Array.IndexOf(members, selected));
            RefreshApply();
        }

        private void MatchSurnames()
        {
            if (selected == null) return;
            if (members.Any(member => !member.CanRename)) {
                MessageBox.Show(this, L("이름을 수정할 수 없는 구성원이 있어 가구 전체의 성을 바꿀 수 없습니다.",
                    "The surname cannot be changed for everyone because some members’ names are read-only."),
                    sameSurname.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            for (int index = 0; index < members.Length; index++) {
                members[index].LastName = selected.LastName;
                UpdateTabName(index);
            }
            RefreshApply();
        }

        private void UpdateTabName(int index)
        {
            portraits[index].Name = members[index].DisplayName;
            var tab = tabs.Controls[index];
            tab.Text = tab.AccessibleName = portraits[index].Name;
            tab.Invalidate();
        }

        private static IEnumerable<Func<bool>> WatchMember(SimSkillsMember member, bool careerOnly)
        {
            if (careerOnly) {
                var startingCareers = CareerSignature(member);
                yield return () => !startingCareers.SequenceEqual(CareerSignature(member));
                bool? startingSchool = member.School == null ? null : member.School.Value;
                yield return () => member.School != null && member.School.Value != startingSchool;
                int? startingGrade = member.School == null ? null : member.School.GradeLevel;
                yield return () => member.School != null && member.School.GradeLevel != startingGrade;
                yield break;
            }
            string first = member.FirstName ?? String.Empty, last = member.LastName ?? String.Empty;
            yield return () => (member.FirstName ?? String.Empty) != first || (member.LastName ?? String.Empty) != last;
            foreach (var skill in member.Skills) {
                var start = skill.Level;
                bool removed = skill.Removed;
                yield return () => skill.Level != start || skill.Removed != removed;
            }
            var startingSkills = new HashSet<ulong>(member.Skills.Where(skill => skill.IsNew).Select(skill => skill.Id));
            yield return () => member.Skills.Any(skill => skill.IsNew && !skill.Removed && !startingSkills.Contains(skill.Id));
            foreach (var field in member.State) {
                decimal? start = field.Value;
                yield return () => field.Value != start;
            }
            var startingTraits = new HashSet<ulong>(member.TraitItems.Where(trait => trait.Present && !trait.ManagedBySchool).Select(trait => trait.Id));
            yield return () => !startingTraits.SetEquals(member.TraitItems.Where(trait => trait.Present && !trait.ManagedBySchool).Select(trait => trait.Id));
        }

        private void RefreshApply() { apply.Enabled = dirty.Any(changed => changed()); }

        private void PaintPortrait(Graphics graphics)
        {
            var area = Rectangle.Inflate(portrait.ClientRectangle, -1, -1);
            if (area.Width < 2 || area.Height < 2) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var actor = CurrentPortrait();
            Image image = actor == null ? null : photos.Get(actor.ThumbnailPath);
            using (var frame = MapStyle.Round(area, P(17)))
            using (var edge = new Pen(Color.FromArgb(214, 225, 228))) {
                RelationshipPortrait.DrawImage(graphics, area, frame, image, true, fit: true);
                graphics.DrawPath(edge, frame);
            }
            if (image == null) {
                var caption = new Rectangle(area.Left + P(6), area.Bottom - P(34),
                    Math.Max(1, area.Width - P(12)), P(26));
                string message = actor != null && photos.IsLoading(actor.ThumbnailPath) ?
                    L("사진 불러오는 중", "Loading photo") : L("확인된 사진 없음", "No verified photo");
                TextRenderer.DrawText(graphics, message, MapStyle.Body,
                    caption, MapStyle.SoftInk, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs args)
        {
            PaintBackdrop(args.Graphics, args.ClipRectangle, 1);
            args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var panel in new Control[] { top, left, center })
                if (panel.Width >= 4 && panel.Height >= 4) UiSlideLayer.PaintPanelShadow(args.Graphics, panel.Bounds, P(24), this);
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
            if (tabs == null) return;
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
            if (Width < P(280) || Height < P(210)) return;
            int margin = P(18), gap = P(17), headerHeight = P(careerOnly ? 78 : 126);
            int contentWidth = Width - margin * 2;
            int headerWidth = Math.Min(contentWidth, P(1180));
            int contentTop = margin + headerHeight + gap;
            int contentHeight = Math.Max(1, Height - contentTop - margin);
            int leftWidth = careerOnly ? Math.Min(P(520), Math.Max(P(268), contentWidth * 42 / 100)) :
                Math.Min(P(406), Math.Max(P(268), contentWidth * 31 / 100));
            int centerWidth = Math.Max(1, contentWidth - leftWidth - gap);
            PlaceDoor(top, (Width - headerWidth) / 2, margin, headerWidth, headerHeight);
            PlaceDoor(left, margin, contentTop, leftWidth, contentHeight);
            PlaceDoor(center, margin + leftWidth + gap, contentTop, centerWidth, contentHeight);
            LayoutPanels();
        }

        private bool PlaceDoor(Control panel, int x, int y, int width, int height)
        {
            bool resized = panel.Region == null || panel.Width != width || panel.Height != height;
            panel.SetBounds(x, y, width, height);
            if (!resized || width < 3 || height < 3) return resized;
            using (var outline = MapStyle.Round(panel.ClientRectangle, P(24))) {
                var previous = panel.Region;
                panel.Region = new Region(outline);
                if (previous != null) previous.Dispose();
            }
            return true;
        }

        private void LayoutPanels()
        {
            if (top.Width < P(260) || left.Width < P(120) || center.Width < P(170)) return;
            int pad = P(17), gap = P(10), closeSize = P(31);
            int householdWidth = Math.Min(top.Width / 3, Math.Max(P(94), TextRenderer.MeasureText(householdTitle.Text, householdTitle.Font).Width + P(7)));
            close.SetBounds(top.Width - pad - closeSize, pad - P(4), closeSize, closeSize);
            householdTitle.SetBounds(pad, P(12), householdWidth, P(42));
            int tabsLeft = householdTitle.Right + gap;
            tabs.SetBounds(tabsLeft, P(10), Math.Max(1, close.Left - tabsLeft - gap), P(60));
            if (careerOnly) {
                LayoutCareerCatalog();
            } else {
                int lineY = P(79), lineHeight = P(33);
                int batchWidth = Math.Min(top.Width / 2, TextRenderer.MeasureText(sameSurname.Text, sameSurname.Font).Width + P(26));
                sameSurname.SetBounds(top.Width - pad - batchWidth, lineY, batchWidth, lineHeight);
                int firstWidth = TextRenderer.MeasureText(firstCaption.Text, firstCaption.Font).Width + P(3);
                int lastWidth = TextRenderer.MeasureText(lastCaption.Text, lastCaption.Font).Width + P(3);
                int nameWidth = Math.Max(1, (sameSurname.Left - pad - firstWidth - lastWidth - gap * 5) / 2);
                firstCaption.SetBounds(pad, lineY, firstWidth, lineHeight);
                firstNameFrame.SetBounds(firstCaption.Right + gap / 2, lineY, nameWidth, lineHeight);
                lastCaption.SetBounds(firstNameFrame.Right + gap * 2, lineY, lastWidth, lineHeight);
                lastNameFrame.SetBounds(lastCaption.Right + gap / 2, lineY, nameWidth, lineHeight);

                int addSkillWidth = Math.Min(left.Width / 2 + P(15), TextRenderer.MeasureText(addSkill.Text, addSkill.Font).Width + P(27));
                addSkill.SetBounds(left.Width - pad - addSkillWidth, P(10), addSkillWidth, P(32));
                skillsTitle.SetBounds(pad, P(6), Math.Max(1, addSkill.Left - pad - gap), P(41));
                skills.SetBounds(pad, skillsTitle.Bottom + P(3), Math.Max(1, left.Width - 2 * pad), Math.Max(1, left.Height - skillsTitle.Bottom - pad - P(3)));
                skillEmpty.SetBounds(skills.Left, skills.Top + P(8), skills.Width, P(32));
                LayoutSkills();
            }

            int footerHeight = P(53);
            detailViewport.SetBounds(pad, P(11), Math.Max(1, center.Width - pad * 2), Math.Max(1, center.Height - footerHeight - P(15)));
            footer.SetBounds(pad, center.Height - footerHeight, detailViewport.Width, 1);
            int applyWidth = Math.Min(center.Width / 2, TextRenderer.MeasureText(apply.Text, apply.Font).Width + P(34));
            apply.SetBounds(center.Width - pad - applyWidth, footer.Top + P(9), applyWidth, P(34));
            int cancelWidth = TextRenderer.MeasureText(cancel.Text, cancel.Font).Width + P(30);
            cancel.SetBounds(apply.Left - cancelWidth - gap, apply.Top, cancelWidth, apply.Height);
            if (careerOnly) LayoutCareerDetails();
            else LayoutState();
        }

        private static Label Caption(string value, bool headline = false)
        {
            return new Label { Text = value, Font = headline ? MapStyle.Heading : MapStyle.Body, UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = headline ? MapStyle.Ink : MapStyle.SoftInk,
                BackColor = Color.Transparent, AutoEllipsis = true };
        }

        private static TextBox NameBox(string label)
        {
            return new TextBox { AccessibleName = label, Font = MapStyle.Body, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White, ForeColor = MapStyle.Ink, MaxLength = 64 };
        }

        private Panel NameFrame(TextBox box)
        {
            var frame = new Panel { BackColor = PanelSurface };
            box.BorderStyle = BorderStyle.None;
            box.BackColor = Color.White;
            frame.Controls.Add(box);
            frame.Paint += (sender, args) => {
                if (frame.Width < 4 || frame.Height < 4) return;
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                RelationshipPortrait.FillTile(args.Graphics, new Rectangle(1, 1, frame.Width - 3, frame.Height - 3), P(13), box.Focused);
            };
            frame.Resize += (sender, args) => box.SetBounds(P(11), (frame.Height - box.PreferredHeight) / 2,
                Math.Max(1, frame.Width - P(22)), box.PreferredHeight);
            box.Enter += (sender, args) => frame.Invalidate();
            box.Leave += (sender, args) => frame.Invalidate();
            frame.Click += (sender, args) => box.Focus();
            return frame;
        }

        private sealed class PortraitTile : Control
        {
            private readonly Action<Graphics> paint;

            internal PortraitTile(Action<Graphics> paint)
            {
                this.paint = paint;
                BackColor = PanelSurface;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs args) { paint(args.Graphics); }
        }

        private int P(float value) { return MapStyle.Pixels(this, value); }
        private static string L(string korean, string english) { return EditorLocale.Text(korean, english); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                CloseSkillPicker(false);
                CloseTraitPicker(false);
                transition.Dispose();
                refreshMap.Dispose();
                tips.Dispose();
                if (mapFrame != null) mapFrame.Dispose();
                if (photos != null) photos.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
