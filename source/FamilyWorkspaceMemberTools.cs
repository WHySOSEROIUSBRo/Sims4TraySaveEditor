using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed class FamilyWorkspaceTrayFamily
    {
        public string Key, Name, ThumbnailPath;
        public List<FamilyWorkspaceMember> Members = new List<FamilyWorkspaceMember>();
    }

    internal sealed partial class FamilyWorkspaceView
    {
        private TrayMemberPicker trayMemberPicker;
        private Panel addedMemberBar, donorPanel, inlineTreeHost, inlineCandidateHost;
        private DoorPanel inlineProfile, inlineTarget;
        private PhotoSurface addedPhoto, donorPhoto, inlinePhoto;
        private Label addedName, addedState, inlineTitle, inlineTargetTitle, inlineTargetName, inlineTargetInfo;
        private Label donorTitle, donorName, donorInfo;
        private Button addMember, openGenealogy, undoDraft, editFunds, inlineBack, inlineApply, inlineDiscard, inlineChoose;
        private Button donorApply, donorBack;
        private ComboBox donorChoices;
        private FamilyWorkspaceTrayFamily trayDonor;
        private Control inlineGenealogy, inlineCandidatePicker;
        private string lastOriginalMember, inlineMemberKey;
        private bool inlineVisible, inlineShowingCandidates;
        private readonly ToolTip memberTips = new ToolTip();

        public event Action AddMemberRequested;
        public event Action<string, string> TrayMemberAddRequested;
        public event Action<string> RemoveAddedMemberRequested;
        public event Action<string> RemoveOriginalMemberRequested;
        internal event Action UndoDraftRequested;
        internal event Action EditFundsRequested;
        public event Action<string, string> OpenInlineGenealogyRequested;
        public event Action ApplyInlineGenealogyRequested;
        public event Action InlineGenealogyBackRequested;
        public event Action InlineGenealogyDiscardRequested;
        public event Action AlternateGenealogyCandidateRequested;
        public event Action OriginalGenealogyCandidateRequested;

        internal bool InlineGenealogyVisible { get { return inlineVisible; } }
        internal PhotoCache SharedPhotos { get { return photos; } }

        private void BuildMemberTools()
        {
            trayMemberPicker = new TrayMemberPicker(this) { Dock = DockStyle.Fill, Visible = false };
            trayMemberPicker.BackRequested += HideTrayMemberPicker;
            trayMemberPicker.AddRequested += (key, sim) =>
            {
                if (TrayMemberAddRequested != null) TrayMemberAddRequested(key, sim);
            };
            library.Controls.Add(trayMemberPicker);

            addMember = ButtonOn(profile, String.Empty, true);
            addMember.Visible = false;
            RoundControl(addMember, 16f);
            addMember.Click += (sender, args) => { if (AddMemberRequested != null) AddMemberRequested(); };

            undoDraft = new MemberIconButton(MemberIcon.Undo) { Name = "undoDraft", Visible = false, Enabled = false };
            profile.Controls.Add(undoDraft);
            RoundControl(undoDraft, 18f);
            undoDraft.Click += (sender, args) => { if (UndoDraftRequested != null) UndoDraftRequested(); };

            editFunds = new MemberIconButton(MemberIcon.Funds) { Name = "editFunds", Visible = false };
            profile.Controls.Add(editFunds);
            RoundControl(editFunds, 16f);
            editFunds.Click += (sender, args) => { if (EditFundsRequested != null) EditFundsRequested(); };

            addedMemberBar = new Panel { BackColor = Pale, Visible = false };
            profile.Controls.Add(addedMemberBar);
            RoundControl(addedMemberBar, 14f);
            addedPhoto = new PhotoSurface(photos, small) { Individual = true };
            addedMemberBar.Controls.Add(addedPhoto);
            addedName = LabelOn(addedMemberBar, emphasis);
            addedState = LabelOn(addedMemberBar, small, true);
            openGenealogy = ButtonOn(addedMemberBar, String.Empty, true);
            RoundControl(openGenealogy, 17f);
            openGenealogy.Click += (sender, args) =>
            {
                if (member == null || !member.IsAdded || OpenInlineGenealogyRequested == null) return;
                FamilyWorkspaceMember center = FindGenealogyCenter();
                if (center != null) OpenInlineGenealogyRequested(center.Key, member.Key);
            };
            BuildTrayDonor();

            inlineTarget = new DoorPanel { Dock = DockStyle.Fill, Visible = false };
            inlineTargetTitle = LabelOn(inlineTarget, heading);
            inlinePhoto = new PhotoSurface(photos, small) { Individual = true };
            inlineTarget.Controls.Add(inlinePhoto);
            inlineTargetName = LabelOn(inlineTarget, heading, false, false);
            inlineTargetInfo = LabelOn(inlineTarget, small, true, false);
            inlineCandidateHost = new Panel { BackColor = White, Visible = false };
            inlineTarget.Controls.Add(inlineCandidateHost);
            inlineChoose = ButtonOn(inlineTarget, String.Empty, false);
            RoundControl(inlineChoose, 17f);
            inlineChoose.Click += (sender, args) => ToggleInlineCandidates();
            library.Controls.Add(inlineTarget);

            inlineProfile = new DoorPanel { Dock = DockStyle.Fill, Visible = false };
            inlineTitle = LabelOn(inlineProfile, heading);
            inlineBack = ButtonOn(inlineProfile, String.Empty, false);
            RoundControl(inlineBack, 17f);
            inlineBack.Click += (sender, args) => BackFromGenealogy();
            inlineTreeHost = new Panel { BackColor = White };
            inlineProfile.Controls.Add(inlineTreeHost);
            inlineApply = ButtonOn(inlineProfile, String.Empty, true);
            RoundControl(inlineApply, 17f);
            inlineApply.Click += (sender, args) =>
            {
                if (ApplyInlineGenealogyRequested != null) ApplyInlineGenealogyRequested();
            };
            inlineDiscard = ButtonOn(inlineProfile, String.Empty, false);
            RoundControl(inlineDiscard, 17f);
            inlineDiscard.Click += (sender, args) => { if (InlineGenealogyDiscardRequested != null) InlineGenealogyDiscardRequested(); };
            profile.Controls.Add(inlineProfile);
        }

        public void ShowTrayMemberPicker(IEnumerable<FamilyWorkspaceTrayFamily> families)
        {
            if (detail == null || !detail.CanAddMember) return;
            SetTrayDonor(null);
            trayMemberPicker.Present(families);
            trayMemberPicker.Visible = true;
            trayMemberPicker.BringToFront();
            trayMemberPicker.FocusSearch();
        }

        internal void FocusMemberAdd()
        {
            if (addMember.Visible) addMember.Focus();
        }

        internal void SetUndoDraftAvailable(bool available)
        {
            undoDraft.Enabled = available;
        }

        private bool CanRemoveMember(FamilyWorkspaceMember person)
        {
            return detail != null && detail.Members.Count > 1 && person.CanRemove;
        }

        private void ConfirmRemoveMember(FamilyWorkspaceMember person)
        {
            if (!CanRemoveMember(person) || !detail.Members.Contains(person)) return;
            Action<string> apply = person.IsAdded ? RemoveAddedMemberRequested : RemoveOriginalMemberRequested;
            if (apply == null) return;
            string prompt = String.Format(L("{0} 심을 {1} 가구에서 뺄까요?", "Remove {0} from the {1} household?"),
                person.Name, detail.Name);
            if (MessageBox.Show(this, prompt, L("가구원 빼기", "Remove household member"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes) apply(person.Key);
        }

        private MemberTab SelectedMemberTab()
        {
            return memberStrip.Controls.OfType<MemberTab>().FirstOrDefault(tab => ReferenceEquals(tab.Person, member));
        }

        private void HideTrayMemberPicker()
        {
            if (trayMemberPicker == null || !trayMemberPicker.Visible) return;
            trayMemberPicker.Visible = false;
            addMember.Focus();
        }

        public void CompleteTrayMemberAdd(string memberKey)
        {
            if (detail == null) return;
            FamilyWorkspaceMember added = detail.Members.FirstOrDefault(item => item.IsAdded && item.Key == memberKey);
            if (added == null) return;
            if (member != null && !member.IsAdded) lastOriginalMember = member.Key;
            HideTrayMemberPicker();
            member = added;
            section = 0;
            RefreshMember();
            MemberTab tab = SelectedMemberTab();
            if (tab != null) { memberStrip.ScrollControlIntoView(tab); tab.SelectButton.Focus(); }
            if (MemberSelected != null) MemberSelected(memberKey);
        }

        public void ShowInlineGenealogy(Control tree) { ShowInlineGenealogy(tree, null); }

        public void ShowInlineGenealogy(Control tree, Control candidatePicker)
        {
            if (tree == null) throw new ArgumentNullException("tree");
            if (Object.ReferenceEquals(tree, inlineGenealogy)) { ResumeInlineGenealogy(); return; }
            if (member == null || !member.IsAdded)
            {
                tree.Dispose();
                if (candidatePicker != null) candidatePicker.Dispose();
                return;
            }
            CloseInlineGenealogy();
            inlineGenealogy = tree;
            inlineCandidatePicker = candidatePicker;
            inlineMemberKey = member.Key;
            tree.Dock = DockStyle.Fill;
            inlineTreeHost.Controls.Add(tree);
            if (candidatePicker != null)
            {
                candidatePicker.Dock = DockStyle.Fill;
                inlineCandidateHost.Controls.Add(candidatePicker);
            }
            ResumeInlineGenealogy();
        }

        public bool ResumeInlineGenealogy()
        {
            if (inlineGenealogy == null || member == null || member.Key != inlineMemberKey) return false;
            HideTrayMemberPicker();
            inlinePhoto.Path = member.ThumbnailPath;
            inlinePhoto.AccessibleName = member.Name;
            inlinePhoto.Invalidate();
            inlineTargetName.Text = member.Name;
            inlineTargetInfo.Text = String.Join(Environment.NewLine, new[] { member.SourceName, DescribeSim(member) }
                .Where(value => !String.IsNullOrWhiteSpace(value)));
            inlineVisible = true;
            inlineTarget.Visible = inlineProfile.Visible = true;
            RefreshInlineTarget();
            inlineTarget.BringToFront();
            inlineProfile.BringToFront();
            LayoutDoors();
            inlineBack.Focus();
            return true;
        }

        public void CloseInlineGenealogy(bool preserve = false)
        {
            bool wasVisible = inlineVisible;
            inlineVisible = false;
            if (inlineProfile != null) inlineProfile.Visible = inlineTarget.Visible = false;
            if (!preserve && inlineGenealogy != null)
            {
                inlineTreeHost.Controls.Remove(inlineGenealogy);
                inlineGenealogy.Dispose();
                inlineGenealogy = null;
                inlineMemberKey = null;
                if (inlineCandidatePicker != null)
                {
                    inlineCandidateHost.Controls.Remove(inlineCandidatePicker);
                    inlineCandidatePicker.Dispose();
                    inlineCandidatePicker = null;
                }
                inlineShowingCandidates = false;
            }
            if (wasVisible && member != null && member.IsAdded) openGenealogy.Focus();
        }

        internal bool TryBackFromInline()
        {
            if (inlineVisible)
            {
                var tree = inlineGenealogy as RelationshipTreePanel;
                if (tree != null && tree.TryCancelSelection()) return true;
                if (inlineShowingCandidates) ToggleInlineCandidates();
                else BackFromGenealogy();
                return true;
            }
            if (trayMemberPicker != null && trayMemberPicker.Visible) { HideTrayMemberPicker(); return true; }
            if (trayDonor != null) { BackFromDonor(); return true; }
            return false;
        }

        private void BuildTrayDonor()
        {
            donorPanel = new Panel { BackColor = Pale, Visible = false };
            profile.Controls.Add(donorPanel);
            RoundControl(donorPanel, 14f);
            donorTitle = LabelOn(donorPanel, emphasis);
            donorName = LabelOn(donorPanel, emphasis);
            donorInfo = LabelOn(donorPanel, small, true);
            donorPhoto = new PhotoSurface(photos, small) { Individual = true };
            donorPanel.Controls.Add(donorPhoto);
            donorChoices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                IntegralHeight = false, MaxDropDownItems = 8, FormattingEnabled = true, Font = normal,
                BackColor = White, ForeColor = MapStyle.Ink };
            donorChoices.Format += (sender, args) =>
            {
                var person = args.ListItem as FamilyWorkspaceMember;
                if (person != null) args.Value = person.Name;
            };
            donorChoices.SelectedIndexChanged += (sender, args) => RefreshTrayDonor();
            donorPanel.Controls.Add(donorChoices);
            donorApply = ButtonOn(donorPanel, String.Empty, true);
            RoundControl(donorApply, 16f);
            donorApply.Click += (sender, args) =>
            {
                var person = donorChoices.SelectedItem as FamilyWorkspaceMember;
                if (trayDonor != null && person != null && detail != null && detail.CanAddMember && TrayMemberAddRequested != null)
                    TrayMemberAddRequested(trayDonor.Key, person.Key);
            };
            donorBack = ButtonOn(donorPanel, String.Empty, false);
            RoundControl(donorBack, 16f);
            donorBack.Click += (sender, args) => BackFromDonor();
        }

        public void SetTrayDonor(FamilyWorkspaceTrayFamily donor)
        {
            var current = donorChoices.SelectedItem as FamilyWorkspaceMember;
            string selected = current == null ? null : current.Key;
            if (trayDonor == null || donor == null || !String.Equals(trayDonor.Key, donor.Key, StringComparison.OrdinalIgnoreCase))
                selected = null;
            trayDonor = data.PinHousehold && detail != null && donor != null &&
                !String.Equals(detail.Key, donor.Key, StringComparison.OrdinalIgnoreCase) ? donor : null;
            if (trayDonor != null) CloseInlineGenealogy();
            donorChoices.BeginUpdate();
            donorChoices.Items.Clear();
            if (trayDonor != null)
            {
                donorChoices.Items.AddRange(trayDonor.Members.ToArray());
                int index = trayDonor.Members.FindIndex(person => person.Key == selected);
                if (donorChoices.Items.Count > 0) donorChoices.SelectedIndex = Math.Max(index, 0);
            }
            donorChoices.EndUpdate();
            RefreshTrayDonor();
            LayoutDoors();
        }

        private void BackFromDonor()
        {
            if (trayDonor != null) SetTrayDonor(null);
            if (detail != null) SelectFamily(detail.Key);
            MemberTab tab = SelectedMemberTab();
            if (tab != null) tab.SelectButton.Focus();
        }

        private void RefreshTrayDonor()
        {
            if (donorPanel == null || donorChoices == null) return;
            donorPanel.Visible = trayDonor != null;
            if (trayDonor == null) return;
            var person = donorChoices.SelectedItem as FamilyWorkspaceMember;
            donorTitle.Text = String.Format(L("{0}에서 심 선택", "Choose a Sim from {0}"), trayDonor.Name);
            donorTitle.AccessibleName = donorTitle.Text;
            donorChoices.Visible = trayDonor.Members.Count > 1;
            donorName.Text = person == null ? L("선택할 심이 없습니다", "No Sims available") : person.Name;
            donorInfo.Text = person == null ? String.Empty : DescribeSim(person);
            bool individual = person != null && !String.IsNullOrWhiteSpace(person.ThumbnailPath);
            donorPhoto.Individual = individual;
            donorPhoto.Path = individual ? person.ThumbnailPath : trayDonor.ThumbnailPath;
            donorPhoto.AccessibleName = individual ? donorName.Text : trayDonor.Name;
            donorPhoto.Invalidate();
            donorApply.Enabled = detail != null && detail.CanAddMember && person != null;
            donorApply.AccessibleDescription = person == null || detail == null ? String.Empty :
                String.Format(L("{0} 심을 {1} 가구에 추가", "Add {0} to the {1} household"), person.Name, detail.Name);
            donorPanel.BringToFront();
        }

        private void LayoutTrayDonor(int pad, int top, int width, int bottom, int lineHeight)
        {
            if (trayDonor == null) return;
            int height = Math.Max(1, bottom - top - 9);
            donorPanel.SetBounds(pad, top, width, height);
            int gap = 12, inner = width - gap * 2;
            int headerHeight = Math.Max(26, lineHeight + 5);
            donorTitle.SetBounds(gap, 3, inner, headerHeight);
            int actionHeight = Math.Max(35, lineHeight + 8);
            int actionY = Math.Max(donorTitle.Bottom + 4, height - actionHeight - 8);
            int backWidth = Math.Min(inner / 3, TextRenderer.MeasureText(donorBack.Text, emphasis).Width + 20);
            int addWidth = Math.Min(inner - backWidth - 6, TextRenderer.MeasureText(donorApply.Text, emphasis).Width + 35);
            donorBack.SetBounds(Math.Max(gap, width - gap - addWidth - 6 - backWidth), actionY, backWidth, actionHeight);
            donorApply.SetBounds(width - gap - addWidth, actionY, addWidth, actionHeight);
            int contentTop = donorTitle.Bottom + 4;
            int available = Math.Max(1, actionY - contentTop - 3);
            int photoWidth = Math.Min(inner / 3, available);
            donorPhoto.Visible = photoWidth >= 36;
            donorPhoto.SetBounds(gap, contentTop, photoWidth, available);
            int textLeft = donorPhoto.Visible ? donorPhoto.Right + 10 : gap;
            int textWidth = Math.Max(1, width - textLeft - gap);
            donorChoices.SetBounds(textLeft, contentTop, textWidth, donorChoices.PreferredHeight);
            int nameTop = trayDonor.Members.Count > 1 ? donorChoices.Bottom + 2 : contentTop;
            donorName.SetBounds(textLeft, nameTop, textWidth, headerHeight);
            donorInfo.SetBounds(textLeft, donorName.Bottom, textWidth, Math.Max(1, actionY - donorName.Bottom));
        }

        private void BackFromGenealogy()
        {
            if (InlineGenealogyBackRequested != null) InlineGenealogyBackRequested();
            else CloseInlineGenealogy(true);
        }

        private void ToggleInlineCandidates()
        {
            if (inlineCandidatePicker == null) return;
            inlineShowingCandidates = !inlineShowingCandidates;
            RefreshInlineTarget();
            if (inlineShowingCandidates)
            {
                if (AlternateGenealogyCandidateRequested != null) AlternateGenealogyCandidateRequested();
                inlineCandidatePicker.SelectNextControl(null, true, true, true, false);
            }
            else if (OriginalGenealogyCandidateRequested != null) OriginalGenealogyCandidateRequested();
        }

        private void RefreshInlineTarget()
        {
            inlinePhoto.Visible = inlineTargetName.Visible = inlineTargetInfo.Visible = !inlineShowingCandidates;
            inlineCandidateHost.Visible = inlineShowingCandidates;
            inlineChoose.Visible = inlineCandidatePicker != null;
            inlineTargetTitle.Text = inlineShowingCandidates ? L("연결할 심", "Sim to connect") : L("선택한 심", "Selected Sim");
            inlineChoose.Text = inlineShowingCandidates ? L("‹ 추가한 심으로", "‹ Back to added Sim") : L("다른 심 선택", "Choose another Sim");
        }

        private void ResetMemberTools()
        {
            lastOriginalMember = null;
            CloseInlineGenealogy();
            HideTrayMemberPicker();
            SetTrayDonor(null);
        }

        private FamilyWorkspaceMember FindGenealogyCenter()
        {
            if (detail == null) return null;
            return detail.Members.FirstOrDefault(item => !item.IsAdded && item.Key == lastOriginalMember) ??
                detail.Members.FirstOrDefault(item => !item.IsAdded);
        }

        private void RefreshMemberTools()
        {
            addMember.Visible = detail != null && (detail.CanAddMember || data.PinHousehold);
            addMember.Enabled = detail != null && detail.CanAddMember;
            bool added = member != null && member.IsAdded;
            undoDraft.Visible = detail != null;
            RefreshTrayDonor();
            addedMemberBar.Visible = added;
            if (!added) return;
            addedPhoto.Path = member.ThumbnailPath;
            addedPhoto.AccessibleName = member.Name;
            addedPhoto.Invalidate();
            addedName.Text = member.Name;
            addedState.Text = L("추가 예정", "Pending addition");
            openGenealogy.Enabled = FindGenealogyCenter() != null;
        }

        private void LocalizeMemberTools()
        {
            trayMemberPicker.Localize();
            addMember.Text = addMember.AccessibleName = L("＋ 구성원 추가", "＋ Add member");
            undoDraft.AccessibleName = L("최근 변경 되돌리기", "Undo the latest change");
            editFunds.AccessibleName = L("가구 자금 수정", "Edit household funds");
            memberTips.SetToolTip(undoDraft, undoDraft.AccessibleName);
            memberTips.SetToolTip(editFunds, editFunds.AccessibleName);
            foreach (MemberTab tab in memberStrip.Controls.OfType<MemberTab>()) tab.Localize();
            openGenealogy.Text = L("족보에서 연결", "Connect in family tree");
            donorApply.Text = L("선택한 심 추가", "Add selected Sim");
            donorBack.Text = L("취소", "Cancel");
            donorChoices.AccessibleName = L("추가할 심 선택", "Choose a Sim to add");
            RefreshTrayDonor();
            inlineTitle.Text = L("혈연", "Family tree");
            inlineBack.Text = L("‹ 가구 상세로", "‹ Household details");
            inlineApply.Text = L("혈연 적용", "Apply family ties");
            inlineDiscard.Text = L("변경 취소", "Discard changes");
            RefreshInlineTarget();
        }

        private void UpdateMemberToolFonts()
        {
            trayMemberPicker.UpdateFonts();
            addedPhoto.SetFont(small);
            donorPhoto.SetFont(small);
            inlinePhoto.SetFont(small);
            addedName.Font = addMember.Font = openGenealogy.Font = inlineBack.Font = inlineApply.Font =
                inlineDiscard.Font = inlineChoose.Font = emphasis;
            foreach (MemberTab tab in memberStrip.Controls.OfType<MemberTab>()) tab.SelectButton.Font = emphasis;
            donorTitle.Font = donorName.Font = donorApply.Font = donorBack.Font = emphasis;
            donorInfo.Font = small;
            donorChoices.Font = normal;
            addedState.Font = inlineTargetInfo.Font = small;
            inlineTitle.Font = inlineTargetTitle.Font = inlineTargetName.Font = heading;
        }

        private int LayoutRosterActions(int pad, int top, int width, int height)
        {
            if (detail == null || !(detail.CanAddMember || data.PinHousehold)) return top;
            int addWidth = Math.Min(width, TextRenderer.MeasureText(addMember.Text, addMember.Font).Width + 25);
            addMember.SetBounds(pad, top, addWidth, height);
            return top + height + 4;
        }

        private int LayoutMemberTools(int pad, int bodyWidth, int textTop, int lineHeight)
        {
            if (inlineVisible) LayoutInlineGenealogy(pad, bodyWidth, lineHeight);
            if (member == null || !member.IsAdded) return use.Top;

            int bottom = use.Visible ? use.Top - 6 : issues.Top - 10;
            int height = Math.Max(lineHeight * 2 + 10, 59);
            int top = Math.Max(textTop + lineHeight + 4, bottom - height);
            addedMemberBar.SetBounds(pad, top, bodyWidth, Math.Max(1, bottom - top));
            int buttonHeight = Math.Min(height - 6, Math.Max(34, lineHeight + 9));
            int buttonY = (height - buttonHeight) / 2;
            int photoSize = Math.Max(1, Math.Min(height - 8, 68));
            int linkWidth = Math.Min(bodyWidth * 2 / 5, TextRenderer.MeasureText(openGenealogy.Text, emphasis).Width + 20);
            int linkX = bodyWidth - linkWidth - 7;
            int textX = photoSize + 13;
            int textWidth = Math.Max(1, linkX - textX - 5);
            addedPhoto.SetBounds(4, 4, photoSize, photoSize);
            addedName.SetBounds(textX, 2, textWidth, (height - 4) / 2);
            addedState.SetBounds(textX, addedName.Bottom, textWidth, (height - 4) / 2);
            openGenealogy.SetBounds(linkX, buttonY, linkWidth, buttonHeight);
            return top;
        }

        private void LayoutInlineGenealogy(int pad, int bodyWidth, int lineHeight)
        {
            int actionHeight = Math.Max(42, lineHeight + 12);
            int actionTop = profile.Height - actionHeight - 14;
            int headerTop = 15;
            int backWidth = Math.Min(bodyWidth / 2, TextRenderer.MeasureText(inlineBack.Text, emphasis).Width + 26);
            int applyWidth = Math.Min(bodyWidth / 2, TextRenderer.MeasureText(inlineApply.Text, emphasis).Width + 32);
            inlineBack.SetBounds(pad, headerTop, backWidth, actionHeight);
            inlineTitle.SetBounds(inlineBack.Right + 11, headerTop, Math.Max(1, bodyWidth - backWidth - 11), actionHeight);
            inlineTreeHost.SetBounds(pad, inlineBack.Bottom + 8, bodyWidth, Math.Max(1, actionTop - inlineBack.Bottom - 17));
            inlineApply.SetBounds(profile.Width - pad - applyWidth, actionTop, applyWidth, actionHeight);
            int discardWidth = Math.Min(inlineApply.Left - pad - 8, TextRenderer.MeasureText(inlineDiscard.Text, emphasis).Width + 28);
            inlineDiscard.SetBounds(Math.Max(pad, inlineApply.Left - discardWidth - 8), actionTop, Math.Max(1, discardWidth), actionHeight);

            int leftPad = Math.Min(23, Math.Max(12, library.Width / 18));
            int leftWidth = Math.Max(1, library.Width - leftPad * 2);
            inlineTargetTitle.SetBounds(leftPad, headerTop, leftWidth, actionHeight);
            int targetBottom = library.Height - 14;
            if (inlineCandidatePicker != null)
            {
                inlineChoose.SetBounds(leftPad, targetBottom - actionHeight, leftWidth, actionHeight);
                targetBottom = inlineChoose.Top - 8;
            }
            int photoHeight = Math.Max(55, Math.Min(leftWidth, targetBottom - inlineTargetTitle.Bottom - actionHeight * 3 - 12));
            inlinePhoto.SetBounds(leftPad, inlineTargetTitle.Bottom + 12, leftWidth, photoHeight);
            inlineTargetName.SetBounds(leftPad, inlinePhoto.Bottom + 9, leftWidth, actionHeight);
            inlineTargetInfo.SetBounds(leftPad, inlineTargetName.Bottom + 7, leftWidth, Math.Max(1, targetBottom - inlineTargetName.Bottom - 7));
            inlineCandidateHost.SetBounds(leftPad, inlineTargetTitle.Bottom + 5, leftWidth, Math.Max(1, targetBottom - inlineTargetTitle.Bottom - 5));
        }

        private void InvalidateMemberPhotos()
        {
            if (trayMemberPicker != null && trayMemberPicker.Visible) trayMemberPicker.InvalidatePhotos();
            if (addedMemberBar != null && addedMemberBar.Visible) addedPhoto.Invalidate();
            if (donorPanel != null && donorPanel.Visible) donorPhoto.Invalidate();
            if (inlineVisible)
            {
                inlinePhoto.Invalidate();
                if (inlineGenealogy != null) inlineGenealogy.Invalidate(true);
                if (inlineShowingCandidates && inlineCandidatePicker != null) inlineCandidatePicker.Invalidate(true);
            }
        }

        private static string DescribeSim(FamilyWorkspaceMember person)
        {
            return String.Join(" · ", new[] { person.Age, person.Species }.Where(value => !String.IsNullOrWhiteSpace(value)));
        }

        private enum MemberIcon { Undo, Funds, Remove }

        private sealed class MemberIconButton : FamilyActionButton
        {
            private readonly MemberIcon icon;

            internal MemberIconButton(MemberIcon icon)
            {
                this.icon = icon;
                Name = icon == MemberIcon.Remove ? "memberRemove" : String.Empty;
                FlatStyle = FlatStyle.Flat;
                FlatAppearance.BorderSize = 0;
                UseVisualStyleBackColor = false;
                Cursor = Cursors.Hand;
                FaceColor = icon == MemberIcon.Funds ? Color.FromArgb(224, 240, 227) : White;
                FlatAppearance.MouseOverBackColor = icon == MemberIcon.Funds ? Color.FromArgb(202, 230, 209) : Pale;
                FlatAppearance.MouseDownBackColor = icon == MemberIcon.Funds ? Color.FromArgb(179, 216, 191) : Line;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                var graphics = e.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color ink = !Enabled ? Color.FromArgb(153, 157, 159) : icon == MemberIcon.Funds ?
                    Color.FromArgb(34, 97, 59) : MapStyle.Ink;
                if (icon != MemberIcon.Undo) {
                    MapStyle.Icon(graphics, icon == MemberIcon.Funds ? MapIcon.Pencil : MapIcon.Close, ClientRectangle, ink,
                        MapStyle.DpiScale(this));
                    return;
                }
                float x = ClientRectangle.Width / 2f, y = ClientRectangle.Height / 2f;
                float radius = MapStyle.DevicePixels(this, 6f);
                using (var pen = new Pen(ink, MapStyle.DevicePixels(this, 1.65f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    graphics.DrawArc(pen, x - radius, y - radius, 2 * radius, 2 * radius, -140, 270);
                    graphics.DrawLines(pen, new[] { new PointF(x - radius, y - radius - 1),
                        new PointF(x - radius, y - radius / 2), new PointF(x - radius / 5, y - radius / 2) });
                }
            }
        }

        private sealed class MemberTab : Panel
        {
            private readonly FamilyWorkspaceView owner;
            private readonly Button remove;
            internal readonly Button SelectButton;
            internal readonly FamilyWorkspaceMember Person;

            internal MemberTab(FamilyWorkspaceView owner, FamilyWorkspaceMember person, bool canRemove)
            {
                this.owner = owner;
                Person = person;
                Margin = new Padding(0, 0, 4, 0);
                SelectButton = owner.ButtonOn(this, person.Name ?? String.Empty, false, true);
                SelectButton.Tag = person;
                SelectButton.TabIndex = 0;
                if (canRemove) {
                    remove = new MemberIconButton(MemberIcon.Remove) { TabIndex = 1 };
                    Controls.Add(remove);
                    RoundControl(remove, 11f);
                    remove.Click += (sender, args) => owner.ConfirmRemoveMember(person);
                }
                Localize();
            }

            internal int RemoveWidth(int height) { return remove == null ? 0 : Math.Min(height, MapStyle.Pixels(this, 24)) + 3; }

            internal void SetSize(int width, int height)
            {
                Size = new Size(width, height);
                int actionWidth = RemoveWidth(height);
                SelectButton.SetBounds(0, 0, width - actionWidth, height);
                if (remove != null) remove.SetBounds(width - actionWidth, (height - actionWidth + 3) / 2, actionWidth - 3, actionWidth - 3);
            }

            internal void Localize()
            {
                if (remove == null) return;
                remove.AccessibleName = String.Format(L("{0} 심을 가구에서 빼기", "Remove {0} from household"), Person.Name);
                owner.memberTips.SetToolTip(remove, remove.AccessibleName);
            }

            internal void ReleaseTip()
            {
                if (remove != null) owner.memberTips.SetToolTip(remove, null);
            }
        }

        private sealed class TrayMemberPicker : UserControl
        {
            private readonly FamilyWorkspaceView owner;
            private readonly Label title, hint, group;
            private readonly Button back;
            private readonly TextBox finder;
            private readonly Panel field;
            private readonly FamilyGrid households;
            private readonly FlowLayoutPanel simCards;
            private List<FamilyWorkspaceTrayFamily> all = new List<FamilyWorkspaceTrayFamily>();
            private FamilyWorkspaceTrayFamily selected;

            public event Action BackRequested;
            public event Action<string, string> AddRequested;

            public TrayMemberPicker(FamilyWorkspaceView owner)
            {
                this.owner = owner;
                BackColor = White;
                title = owner.LabelOn(this, owner.heading);
                back = owner.ButtonOn(this, "‹", false);
                RoundControl(back, 17f);
                back.Click += (sender, args) => { if (BackRequested != null) BackRequested(); };
                field = new Panel { BackColor = Pale };
                Controls.Add(field);
                RoundControl(field, 17f);
                finder = new TextBox { BackColor = Pale, BorderStyle = BorderStyle.None, Font = owner.normal, ForeColor = MapStyle.Ink };
                field.Controls.Add(finder);
                hint = owner.LabelOn(field, owner.small, true);
                hint.BackColor = Pale;
                hint.Cursor = Cursors.IBeam;
                hint.Click += (sender, args) => finder.Focus();
                finder.GotFocus += (sender, args) => ShowHint();
                finder.LostFocus += (sender, args) => ShowHint();
                finder.TextChanged += (sender, args) => { ShowHint(); FilterFamilies(true); };
                finder.KeyDown += (sender, args) =>
                {
                    if (args.KeyCode == Keys.Down) { households.Focus(); args.SuppressKeyPress = true; }
                    if (args.KeyCode == Keys.Enter && selected == null) { households.ActivateFirst(); args.SuppressKeyPress = true; }
                };
                households = new FamilyGrid(owner.photos, owner.small, owner.emphasis);
                households.Activated += ChooseHousehold;
                Controls.Add(households);
                group = owner.LabelOn(this, owner.emphasis);
                simCards = new FlowLayoutPanel { BackColor = White, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
                    WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty, TabStop = false };
                Controls.Add(simCards);
            }

            public void Present(IEnumerable<FamilyWorkspaceTrayFamily> value)
            {
                all = (value ?? Enumerable.Empty<FamilyWorkspaceTrayFamily>()).OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                selected = null;
                finder.Clear();
                FilterFamilies(true);
                FillSimCards();
            }

            public void Localize()
            {
                title.Text = L("Tray에서 심 추가", "Add a Sim from Tray");
                back.AccessibleName = L("가족 선택으로", "Back to households");
                hint.Text = finder.AccessibleName = L("Tray 가족 또는 심 검색", "Search Tray households or Sims");
                households.AccessibleName = L("Tray 가족 미리보기", "Tray household previews");
                FillSimCards();
                ShowHint();
            }

            public void UpdateFonts()
            {
                title.Font = owner.heading;
                back.Font = group.Font = owner.emphasis;
                finder.Font = owner.normal;
                hint.Font = owner.small;
                households.SetFonts(owner.small, owner.emphasis);
                FillSimCards();
            }

            public void FocusSearch() { finder.Focus(); finder.SelectAll(); }

            public void InvalidatePhotos()
            {
                households.Invalidate();
                foreach (Panel card in simCards.Controls.OfType<Panel>())
                    foreach (PhotoSurface photo in card.Controls.OfType<PhotoSurface>()) photo.Invalidate();
            }

            private void ShowHint() { hint.Visible = finder.TextLength == 0 && !finder.Focused; }

            private void FilterFamilies(bool reset)
            {
                string needle = finder.Text.Trim();
                var families = all.Where(row => needle.Length == 0 || Matches(row.Name, needle) ||
                    row.Members.Any(person => Matches(person.Name, needle))).ToArray();
                if (selected != null && !families.Contains(selected)) { selected = null; FillSimCards(); }
                households.LoadRows(families.Select(row => new FamilyWorkspaceTile { Key = row.Key, Name = row.Name,
                    ThumbnailPath = row.ThumbnailPath, MemberCount = row.Members.Count }).ToList(), selected == null ? null : selected.Key, reset);
                if (selected == null) UpdateSimHeading(families.Length);
            }

            private void ChooseHousehold(string key)
            {
                selected = all.FirstOrDefault(row => row.Key == key);
                households.Select(key, false);
                FillSimCards();
            }

            private void UpdateSimHeading(int visibleHouseholds)
            {
                group.Text = selected != null ? selected.Name : visibleHouseholds > 0 ?
                    L("가족을 고른 뒤 추가할 심을 선택하세요", "Choose a household, then a Sim") : L("Tray 가족 없음", "No Tray households found");
            }

            private void FillSimCards()
            {
                if (simCards == null) return;
                simCards.SuspendLayout();
                foreach (Control card in simCards.Controls.Cast<Control>().ToArray()) card.Dispose();
                UpdateSimHeading(all.Count);
                if (selected != null)
                {
                    foreach (FamilyWorkspaceMember person in selected.Members)
                    {
                        FamilyWorkspaceMember captured = person;
                        string householdKey = selected.Key;
                        var card = new Panel { Margin = new Padding(0, 0, 0, 5), BackColor = Pale };
                        RoundControl(card, 14f);
                        simCards.Controls.Add(card);
                        var photo = new PhotoSurface(owner.photos, owner.small) { Path = person.ThumbnailPath, Individual = true, AccessibleName = person.Name };
                        card.Controls.Add(photo);
                        var name = owner.LabelOn(card, owner.emphasis);
                        name.Text = person.Name;
                        var info = owner.LabelOn(card, owner.small, true);
                        info.Text = DescribeSim(person);
                        var add = owner.ButtonOn(card, "＋", false);
                        add.AccessibleName = String.Format(L("{0} 추가", "Add {0}"), person.Name);
                        RoundControl(add, 18f);
                        add.Click += (sender, args) => { if (AddRequested != null) AddRequested(householdKey, captured.Key); };
                        card.SizeChanged += (sender, args) =>
                        {
                            int size = Math.Max(1, card.Height - 12);
                            photo.SetBounds(6, 6, size, size);
                            int actionSize = Math.Max(32, Math.Min(44, size));
                            add.SetBounds(card.Width - actionSize - 9, (card.Height - actionSize) / 2, actionSize, actionSize);
                            int space = Math.Max(1, add.Left - photo.Right - 12);
                            name.SetBounds(photo.Right + 8, 4, space, (card.Height - 8) / 2);
                            info.SetBounds(name.Left, name.Bottom, space, name.Height);
                        };
                    }
                }
                LayoutPicker();
                simCards.AutoScrollPosition = Point.Empty;
                simCards.ResumeLayout();
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                LayoutPicker();
            }

            private void LayoutPicker()
            {
                if (simCards == null || Width < 85) return;
                int pad = Math.Min(23, Math.Max(12, Width / 18));
                int width = Width - pad * 2;
                int titleHeight = Math.Max(43, title.Font.Height + 12);
                back.SetBounds(pad, 13, 37, titleHeight);
                title.SetBounds(back.Right + 6, back.Top, Math.Max(1, width - back.Width - 6), titleHeight);
                field.SetBounds(pad, title.Bottom + 7, width, Math.Max(38, finder.PreferredHeight + 12));
                finder.SetBounds(13, Math.Max(4, (field.Height - finder.PreferredHeight) / 2), Math.Max(1, width - 26), finder.PreferredHeight);
                hint.SetBounds(13, 0, finder.Width, field.Height);
                int gridY = field.Bottom + 9;
                int available = Math.Max(1, Height - gridY - 52);
                int householdHeight = selected == null ? available : Math.Max(90, (int)(available * 0.51));
                households.SetBounds(pad, gridY, width, householdHeight);
                group.SetBounds(pad, households.Bottom + 4, width, Math.Max(28, group.Font.Height + 5));
                simCards.SetBounds(pad, group.Bottom + 4, width, Math.Max(1, Height - group.Bottom - 18));
                LayoutSimCards();
            }

            private void LayoutSimCards()
            {
                int width = Math.Max(1, simCards.Width - MapStyle.VerticalScrollWidth(simCards) - 2);
                int height = Math.Max(68, owner.emphasis.Height + owner.small.Height + 18);
                foreach (Control card in simCards.Controls) card.Size = new Size(width, height);
            }
        }
    }
}
