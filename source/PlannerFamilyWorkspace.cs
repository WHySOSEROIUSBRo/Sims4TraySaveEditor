using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private FamilyWorkspaceView familyWorkspace;
        private string workspaceFamilyKey;
        private string retargetFamilyKey;
        private SaveSnapshot retargetSnapshot;
        private CancellationTokenSource familyAuditCancellation;
        private bool familyEditDetail;

        private void ConnectFamilyWorkspace()
        {
            familyWorkspace = new FamilyWorkspaceView { Dock = DockStyle.Fill, Visible = false,
                CaptureBackdrop = CaptureRelationshipMap };
            stage.Controls.Add(familyWorkspace);
            familyWorkspace.FamilySelected += ShowWorkspaceFamily;
            familyWorkspace.CurrentResidentRequested += () => {
                var resident = Resident();
                if (resident != null) ShowWorkspaceFamily(ResidentKey(resident));
            };
            familyWorkspace.UseRequested += async () => await UseWorkspaceFamily();
            familyWorkspace.AddMemberRequested += ShowTrayMemberSources;
            familyWorkspace.TrayMemberAddRequested += async (key, sim) => await AddWorkspaceMember(key, sim);
            familyWorkspace.RemoveAddedMemberRequested += async key => await RemoveWorkspaceMember(key);
            familyWorkspace.RemoveOriginalMemberRequested += async key => await RemoveOriginalWorkspaceMember(key);
            familyWorkspace.UndoDraftRequested += () => RestoreDraftEdit(false);
            familyWorkspace.EditFundsRequested += async () => await OpenWorkspaceFunds();
            familyWorkspace.OpenInlineGenealogyRequested += async (center, member) => await OpenWorkspaceGenealogy(center, member);
            familyWorkspace.ApplyInlineGenealogyRequested += async () => await ApplyWorkspaceGenealogy();
            familyWorkspace.InlineGenealogyBackRequested += () => familyWorkspace.CloseInlineGenealogy(true);
            familyWorkspace.InlineGenealogyDiscardRequested += DiscardWorkspaceGenealogy;
            familyWorkspace.AlternateGenealogyCandidateRequested += () => {
                if (workspaceTree != null) workspaceTree.SetCandidate(null);
            };
            familyWorkspace.OriginalGenealogyCandidateRequested += () => {
                if (workspaceTree != null) workspaceTree.SetCandidate(workspaceTreeOriginal);
            };
            familyWorkspace.IssuesRequested += async () => await OpenFamilyAudit();
            familyWorkspace.KickResident += async () => await ToggleResidentEviction();
            familyWorkspace.CloseRequested += () => { if (!busy) CloseFamilyWorkspace(true); };
            familyWorkspace.Closed += RestoreLotCard;
        }

        private void RestoreLotCard()
        {
            lotCard.Enabled = true;
            lotCard.Visible = !map.IsLoading && CanShowLotCard();
            PositionBubble();
        }

        private bool CanShowLotCard()
        {
            return selectedLot != null && activeLotTool == null && (familyWorkspace == null || !familyWorkspace.Visible);
        }

        private static string ResidentKey(ExistingFamily family) { return "save:" + family.Id.ToString("X16"); }
        private static string TrayKey(TrayFamily family) { return "tray:" + family.FileName; }

        private TrayFamily WorkspaceTray(string key)
        {
            if (String.IsNullOrEmpty(key) || !key.StartsWith("tray:", StringComparison.Ordinal)) return null;
            return tray.FirstOrDefault(item => String.Equals(key, TrayKey(item), StringComparison.OrdinalIgnoreCase));
        }

        private ExistingFamily WorkspaceResident(string key)
        {
            if (familyEditDetail) {
                var household = ProjectOccupancy(selectedLot).Household;
                return household != null && key == ResidentKey(household) ? household : null;
            }
            var current = Resident();
            if (current != null && String.Equals(key, ResidentKey(current), StringComparison.Ordinal)) return current;
            var incoming = IncomingSaveFamily(selectedLot);
            return incoming != null && String.Equals(key, ResidentKey(incoming), StringComparison.Ordinal) ? incoming : null;
        }

        private async Task OpenWorkspaceFromTray(int initialTab)
        {
            var lot = selectedLot;
            var source = snapshot;
            if (busy || source == null || lot == null) return;
            SetBusy(true, L("Tray 가족 목록을 읽는 중입니다.", "Reading Tray households."));
            try {
                string currentProfile = profile;
                var refreshed = await Task.Run(() => TrayLibrary.Load(currentProfile, false));
                if (IsDisposed || source != snapshot || lot != selectedLot) return;
                tray = refreshed;
            }
            catch (Exception error) { SetNotice(L("Tray를 읽지 못했습니다. ", "Could not read Tray. ") + error.Message); return; }
            finally { if (!IsDisposed) SetBusy(false, null); }
            OpenFamilyWorkspace(null, initialTab);
        }

        private void OpenFamilyWorkspace(string initialKey = null, int initialTab = 2)
        {
            PresentFamilyWorkspace(initialKey, initialTab, false);
        }

        private void OpenLotFamilyDetail()
        {
            string current = LotHouseholdKey();
            if (current != null) PresentFamilyWorkspace(current, 2, true);
        }

        private void OpenLotMemberPicker()
        {
            if (busy || activeLotTool != null) return;
            var occupant = ProjectOccupancy(selectedLot);
            if (!CanAddToHousehold(occupant.Household, occupant.Tray)) return;
            OpenLotFamilyDetail();
            ShowTrayMemberSources();
        }

        private bool CanAddToHousehold(ExistingFamily resident, TrayFamily candidate)
        {
            return CompatibleSave && (resident != null ? resident.RosterVerified && resident.Roster.Count != 0 :
                candidate != null && candidate.Sims.Count != 0 && QuickPlacement.CanSelectFamily(candidate));
        }

        private void PresentFamilyWorkspace(string initialKey, int initialTab, bool editDetail)
        {
            if (busy || activeLotTool != null || selectedLot == null || snapshot == null) return;
            StopFamilyAudit();
            ResetWorkspaceGenealogy();
            familyEditDetail = editDetail;
            var resident = editDetail ? ProjectOccupancy(selectedLot).Household : Resident();
            var familyTiles = tray.Where(item => item.Members.Count > 0)
                .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => new FamilyWorkspaceTile {
                    Key = TrayKey(item), Name = item.Name, ThumbnailPath = item.ThumbnailPath,
                    MemberCount = item.Members.Count, InMyLibrary = membership.Contains(item.FileName),
                    SearchText = String.Join(" ", item.Members), LastWriteTimeUtc = item.LastWriteTimeUtc
                }).ToList();
            string residentKey = resident == null ? null : ResidentKey(resident);
            string preferred = initialKey ?? LotHouseholdKey();
            if (WorkspaceResident(preferred) == null && WorkspaceTray(preferred) == null) preferred = null;
            workspaceFamilyKey = preferred;
            var lot = selectedLot;
            var lotInfo = new List<string> { EditorLocale.World(lot.WorldName), EditorLocale.Venue(lot.VenueLabel) };
            if (lot.Details != null) {
                lotInfo.Add(LF("{0} × {1}", "{0} × {1}", lot.Details.Width, lot.Details.Depth));
                lotInfo.Add(LF("토지값 §{0:N0}", "Land §{0:N0}", lot.Details.BasePrice));
            }
            if (!editDetail && resident == null) {
                if (Reserved(lot.ZoneId)) lotInfo.Add(L("입주 예약 있음", "Move-in queued"));
                else if (PlacementRules.CanAssign(lot)) lotInfo.Add(L("빈 주거 부지", "Vacant residential lot"));
                else lotInfo.Add(L("입주 대상 확인 필요", "Move-in eligibility unconfirmed"));
            }
            else if (!editDetail && QueuedEviction(lot.ZoneId) != null) lotInfo.Add(L("현재 가구 퇴거 예약", "Current household move-out queued"));
            familyWorkspace.BringToFront();
            lotCard.Enabled = false;
            lotCard.Hide();
            familyWorkspace.Present(new FamilyWorkspaceData {
                LotName = EditorLocale.Lot(lot), Context = String.Join(" · ", lotInfo),
                CurrentResidentName = editDetail || resident == null ? null : resident.Name, CurrentResidentKey = editDetail ? null : residentKey,
                Families = familyTiles, SelectedKey = preferred, Detail = BuildWorkspaceDetail(preferred), InitialTab = initialTab,
                PinHousehold = editDetail && preferred != null,
                CanKickResident = !editDetail && CanKickResident(lot, resident), EvictionQueued = !editDetail && QueuedEviction(lot.ZoneId) != null
            });
            HideChromeTooltips();
        }

        private void HideChromeTooltips()
        {
            foreach (Control control in stage.Controls) tooltips.Hide(control);
        }

        private void ShowWorkspaceFamily(string key)
        {
            if (busy || !familyWorkspace.Visible || selectedLot == null) return;
            if (familyEditDetail) {
                var source = WorkspaceTray(key);
                familyWorkspace.SetTrayDonor(source == null || SameFile(key, workspaceFamilyKey) ? null : DescribeTrayFamily(source));
                return;
            }
            if (!String.Equals(key, workspaceFamilyKey, StringComparison.OrdinalIgnoreCase)) ResetWorkspaceGenealogy();
            StopFamilyAudit();
            workspaceFamilyKey = key;
            familyWorkspace.SelectFamily(key);
            familyWorkspace.SetDetail(BuildWorkspaceDetail(key));
        }

        private FamilyWorkspaceDetail BuildWorkspaceDetail(string key)
        {
            var candidate = WorkspaceTray(key);
            var resident = WorkspaceResident(key);
            if (candidate == null && resident == null) return null;
            var lot = selectedLot;
            var plan = Queue();
            var existing = candidate == null ? null : plan.FirstOrDefault(item => String.Equals(item.TrayFile, candidate.FileName, StringComparison.OrdinalIgnoreCase));
            bool reservedHere = existing != null && lot != null && existing.ZoneId == lot.ZoneId;
            bool isIncomingSave = resident != null && resident == IncomingSaveFamily(lot);
            bool currentReservation = reservedHere && candidate == TraySource(existing);
            bool selectable = candidate != null && CompatibleSave && QuickPlacement.CanSelectFamily(candidate) && (existing == null || currentReservation);
            bool free = lot != null && !Reserved(lot.ZoneId) && CanReceiveFamily(lot);
            var memberEdits = resident != null ? HouseholdEdits(resident) :
                (reservedHere ? (existing.MemberEdits ?? new EditorSaveChange[0]).ToList() : new List<EditorSaveChange>());
            ulong? editedFunds = resident != null ? ScheduledFunds(resident) :
                existing != null ? existing.DesiredFunds : PendingTrayFunds(candidate);
            ulong? funds = editedFunds ?? (resident != null ? resident.Funds : candidate.Funds);
            var additions = MemberAdditions(resident, candidate).ToArray();
            var removedIds = RemovedWorkspaceMembers(resident, reservedHere ? existing : null);
            var detail = new FamilyWorkspaceDetail {
                Key = key, Name = resident == null ? (existing != null ? existing.DisplayName : candidate.Name) : ScheduledHouseholdName(resident),
                ThumbnailPath = resident == null ? candidate.ThumbnailPath : ResidentHouseholdPortrait(resident),
                Funds = funds.HasValue ? "§" + funds.Value.ToString("N0") + (editedFunds.HasValue ? L(" · 변경 예정", " · Queued") : "") :
                    L("확인되지 않음", "Unknown"),
                Summary = resident == null ? LF("Tray · {0}명{1}", "Tray · {0} Sims{1}", candidate.Members.Count,
                    existing == null ? "" : L(" · 입주 예약됨", " · Move-in queued")) :
                    isIncomingSave ? LF("입주 예약됨 · {0}명", "Move-in queued · {0} Sims", resident.Members) :
                    LF("현재 거주 · {0}명", "Current residents · {0} Sims", resident.Members),
                UseText = resident != null || currentReservation ? null :
                    existing != null ? L("입주 예약됨", "Move-in queued") : free ? L("입주 예약", "Queue move-in") : L("빈 부지 선택", "Select vacant lot"),
                CanUse = resident == null && !currentReservation && selectable,
                CanEditFunds = CanEditWorkspaceFunds(resident, candidate, existing),
                CanAddMember = CanAddToHousehold(resident, candidate) && (resident != null ? familyEditDetail :
                    existing == null || candidate == TraySource(existing)),
                Issues = L("선택한 가족의 CC · DLC 확인", "Check this household’s CC and DLC")
            };
            IList<SavedSim> roster = resident == null ? (IList<SavedSim>)candidate.Sims : resident.Roster;
            var portraits = resident == null ? candidate.SimThumbnailPaths : ResidentSimPortraits(resident);
            var relationRoster = resident == null && removedIds.Count != 0
                ? (IList<SavedSim>)roster.Where(sim => !removedIds.Contains(sim.Id)).ToList() : roster;
            int finalMemberCount = roster.Count - removedIds.Count + additions.Length;
            bool canRemove = CompatibleSave && (currentReservation || (familyEditDetail && resident != null && resident.RosterVerified));
            if (familyEditDetail || additions.Length != 0 || removedIds.Count != 0) {
                detail.Summary = LF("{0}명", "{0} Sims", finalMemberCount);
                if (candidate != null && existing == null && additions.Length != 0)
                    detail.Summary += L(" · 입주 예약 시 함께 반영", " · Included when placed");
            }
            var socialDirectory = resident != null || reservedHere ? PlacedSocialSims().ToList() : new List<SocialTarget>();
            var socialDraft = EditQueue();
            for (int index = 0; index < roster.Count; index++) {
                var sim = roster[index];
                if (removedIds.Contains(sim.Id)) continue;
                var relations = new List<string>();
                AddWorkspaceRelation(relations, relationRoster, resident != null, sim.SignificantOtherId, L("배우자 / 연인", "Spouse / partner"));
                AddWorkspaceRelation(relations, relationRoster, resident != null, sim.FianceId, L("약혼", "Engaged"));
                foreach (var relation in sim.FamilyRelations)
                    if (relation.TargetSimId != sim.SignificantOtherId && relation.TargetSimId != sim.FianceId)
                        AddWorkspaceRelation(relations, relationRoster, resident != null, relation.TargetSimId, EditorLabels.Relation(relation.TypeCode));
                foreach (var child in DirectHouseholdChildren(relationRoster, sim.Id))
                    AddWorkspaceRelation(relations, relationRoster, resident != null, child.Id, L("자녀", "Child"));
                if (resident != null || reservedHere) relations.AddRange(SocialOverview(new SocialSimReference {
                    SimId = sim.Id, TrayFile = candidate == null ? null : candidate.FileName }, socialDirectory, socialDraft));
                foreach (var edit in memberEdits.Where(item => item.RelationEdit != SimRelationEdit.None &&
                    (item.SimId == sim.Id || item.RelationTargetId == sim.Id))) {
                    bool spouse = edit.RelationEdit == SimRelationEdit.AddSpouse || edit.RelationEdit == SimRelationEdit.RemoveSpouse;
                    bool adding = edit.RelationEdit == SimRelationEdit.AddSpouse || edit.RelationEdit == SimRelationEdit.AddParent;
                    string relation = spouse ? L("배우자", "Spouse") : edit.SimId == sim.Id ? L("부모", "Parent") : L("자녀", "Child");
                    ulong? other = edit.SimId == sim.Id ? edit.RelationTargetId : edit.SimId;
                    if (other.HasValue) AddWorkspaceRelation(relations, relationRoster, resident != null, other.Value,
                        relation + (adding ? L(" 연결 예정", " link queued") : L(" 연결 해제 예정", " unlink queued")));
                }
                var edits = memberEdits.Where(item => item.SimId == sim.Id).ToList();
                var renamed = edits.LastOrDefault(item => item.FirstName != null || item.LastName != null);
                string thumbnail;
                portraits.TryGetValue(sim.Id, out thumbnail);
                detail.Members.Add(new FamilyWorkspaceMember {
                    Key = (sim.Id == 0 ? (ulong)index : sim.Id).ToString(CultureInfo.InvariantCulture),
                    ThumbnailPath = thumbnail,
                    CanRemove = canRemove && sim.Id != 0 &&
                        (resident != null ? roster.Count - removedIds.Count > 1 : finalMemberCount > 1),
                    Name = renamed == null ? sim.Name : ((renamed.FirstName ?? sim.FirstName) + " " + (renamed.LastName ?? sim.LastName)).Trim(),
                    Species = EditorLabels.OccultSpecies(sim.OccultTypes) ?? SpeciesName(sim.SpeciesCode), Age = AgeName(sim.AgeFlags),
                    Summary = resident == null ? L("출처 · Tray", "Source · Tray") : L("출처 · 기준 세이브", "Source · source save"),
                    Status = L("감정 · 미확인\r\n욕구 · 미확인", "Mood · Unverified\r\nNeeds · Unverified"),
                    Skills = String.Join(Environment.NewLine, sim.Skills.OrderBy(skill => EditorLabels.Skill(skill.TuningId), StringComparer.CurrentCultureIgnoreCase)
                        .Select(skill => {
                            var edit = edits.LastOrDefault(item => item.SkillId == skill.TuningId);
                            return edit == null ? EditorLabels.DescribeSkill(skill.TuningId, skill.RawValue) :
                                EditorLabels.DescribeSkillChange(skill.TuningId, skill.RawValue, edit.SkillXp, edit.RemoveSkill);
                        })),
                    Relations = String.Join(Environment.NewLine, relations.Distinct()),
                    Traits = String.Join(Environment.NewLine, sim.Traits.Select(EditorLabels.Trait))
                });
            }
            foreach (var addition in additions)
            {
                var donor = FindMemberDonor(addition, tray);
                var sim = donor == null ? null : donor.Sims.FirstOrDefault(item => item.Id == addition.DonorSimId);
                if (sim == null) {
                    detail.Members.Add(new FamilyWorkspaceMember { Key = WorkMemberKey(addition.WorkId), IsAdded = true, CanRemove = finalMemberCount > 1,
                        Name = L("추가한 심 · 원본 확인 필요", "Added Sim · Check source"),
                        SourceName = System.IO.Path.GetFileName(addition.DonorPath),
                        Status = L("Tray 파일이 없거나 내용이 변경되었습니다.", "The Tray file is missing or has changed.") });
                    continue;
                }
                var member = DescribeMember(donor, sim);
                member.Key = WorkMemberKey(addition.WorkId);
                member.IsAdded = true;
                member.CanRemove = finalMemberCount > 1;
                member.Name = AddedMemberDisplayName(addition, sim);
                var skills = addition.MemberEdits == null ? null : addition.MemberEdits.Where(item => item.SkillId.HasValue)
                    .GroupBy(item => item.SkillId.Value).ToDictionary(group => group.Key, group => group.Last());
                if (skills != null && skills.Count != 0)
                    member.Skills = String.Join(Environment.NewLine, sim.Skills.Select(skill => {
                        EditorSaveChange edit;
                        return skills.TryGetValue(skill.TuningId, out edit)
                            ? EditorLabels.DescribeSkillChange(skill.TuningId, skill.RawValue, edit.SkillXp, edit.RemoveSkill)
                            : EditorLabels.DescribeSkill(skill.TuningId, skill.RawValue);
                    }));
                member.Summary = L("출처 · Tray", "Source · Tray");
                var references = SocialOverview(new SocialSimReference { DraftMemberId = addition.WorkId }, socialDirectory, socialDraft);
                var pendingLinks = DescribeAddedFamilyLinks(addition, candidate, socialDirectory);
                member.Relations = String.Join(Environment.NewLine, pendingLinks.Concat(references).Concat(new[] {
                    L("출처 가구의 관계는 제외됩니다. 필요한 관계는 족보에서 연결할 수 있습니다.",
                        "Use the family tree to link any relationships needed in the new household.")
                }));
                detail.Members.Add(member);
            }
            if (resident == null && reservedHere && relationRoster.Count == 0)
                detail.ThumbnailPath = detail.Members.Select(member => member.ThumbnailPath)
                    .FirstOrDefault(path => !String.IsNullOrWhiteSpace(path));
            return detail;
        }

        private void AddWorkspaceRelation(List<string> lines, IList<SavedSim> roster, bool fromSave, ulong id, string label)
        {
            if (id == 0) return;
            var relative = fromSave ? snapshot.FindSim(id) : roster.FirstOrDefault(member => member.Id == id);
            if (relative != null) lines.Add(label + "  ·  " + relative.Name);
        }

        private static string SpeciesName(ulong? code)
        {
            switch (code) {
                case 1: return L("사람", "Human");
                case 2: return L("개", "Dog");
                case 3: return L("고양이", "Cat");
                case 4: return L("소형견", "Small dog");
                default: return code.HasValue ? LF("종족 코드 {0}", "Species code {0}", code.Value) : L("미확인", "Unverified");
            }
        }

        private static string AgeName(ulong? code)
        {
            switch (code) {
                case 1: return L("신생아", "Newborn");
                case 2: return L("유아", "Toddler");
                case 4: return L("어린이", "Child");
                case 8: return L("청소년", "Teen");
                case 16: return L("청년", "Young adult");
                case 32: return L("성인", "Adult");
                case 64: return L("노인", "Elder");
                case 128: return L("영아", "Infant");
                default: return L("미확인", "Unverified");
            }
        }

        private async Task UseWorkspaceFamily()
        {
            if (busy || selectedLot == null || !familyWorkspace.Visible) return;
            var lot = selectedLot;
            var candidate = WorkspaceTray(workspaceFamilyKey);
            if (!CompatibleSave || !QuickPlacement.CanSelectFamily(candidate) || Queue().Any(item =>
                String.Equals(item.TrayFile, candidate.FileName, StringComparison.OrdinalIgnoreCase))) return;
            if (!CanReceiveFamily(lot) || Reserved(lot.ZoneId)) {
                retargetFamilyKey = workspaceFamilyKey;
                retargetSnapshot = snapshot;
                CloseFamilyWorkspace(true);
                SetNotice(L("지도에서 비어 있는 주거 부지를 선택하세요.", "Select a vacant residential lot on the map."));
                return;
            }
            var captured = snapshot;
            bool reserved;
            familyWorkspace.Enabled = false;
            try { reserved = await QueueTrayPlacement(lot, candidate, String.Empty, null); }
            finally { if (!IsDisposed) familyWorkspace.Enabled = true; }
            if (!reserved || IsDisposed || captured != snapshot || lot != selectedLot || !familyWorkspace.Visible) return;
            PresentFamilyWorkspace(TrayKey(candidate), 2, true);
            familyWorkspace.FocusMemberAdd();
        }

        private void TryOpenRetargetedFamily(LotEntry lot)
        {
            if (!Object.ReferenceEquals(retargetSnapshot, snapshot)) { retargetFamilyKey = null; retargetSnapshot = null; return; }
            if (retargetFamilyKey == null || !CanReceiveFamily(lot) || Reserved(lot.ZoneId)) return;
            string key = retargetFamilyKey;
            retargetFamilyKey = null;
            retargetSnapshot = null;
            OpenFamilyWorkspace(key);
        }

        private void CloseFamilyWorkspace(bool animate)
        {
            StopFamilyAudit();
            ResetWorkspaceGenealogy();
            if (familyWorkspace != null && familyWorkspace.Visible) familyWorkspace.HideWorkspace(animate);
        }

        private async Task PrepareTraitLabels(string root)
        {
            try {
                Task allLabels = EditorLabels.PrepareTraits(root);
                await EditorLabels.PrepareInstalledTraits();
                RefreshTraitLabels(root);
                await allLabels;
                RefreshTraitLabels(root);
            }
            catch (Exception) { }
        }

        private void RefreshTraitLabels(string root)
        {
            if (!IsDisposed && profile == root && familyWorkspace.Visible && !familyWorkspace.InlineGenealogyVisible)
                familyWorkspace.SetDetail(BuildWorkspaceDetail(workspaceFamilyKey));
        }

        private void StopFamilyAudit()
        {
            if (familyAuditCancellation == null) return;
            familyAuditCancellation.Cancel();
            familyAuditCancellation = null;
            if (familyWorkspace != null) familyWorkspace.UseWaitCursor = false;
        }

        private async Task OpenFamilyAudit()
        {
            if (familyAuditCancellation != null || !familyWorkspace.Visible) return;
            string key = workspaceFamilyKey;
            var resident = WorkspaceResident(key);
            var candidate = WorkspaceTray(key);
            if (resident == null && candidate == null) return;
            string name = resident == null ? candidate.Name : resident.Name;
            string capturedProfile = profile;
            var ids = resident == null ? candidate.CasParts.ToArray() : resident.Roster.SelectMany(sim => sim.CasParts).Distinct().ToArray();
            var cancel = new CancellationTokenSource();
            familyAuditCancellation = cancel;
            familyWorkspace.UseWaitCursor = true;
            try {
                var scan = Task.Run(() => FamilyDependencyAudit.Scan(capturedProfile, ids, cancel.Token), cancel.Token);
                if (!scan.IsCompleted) {
                    using (var progress = new FamilyAuditView(name, null, null, null, null, String.Empty, pending: true)) {
                        progress.Shown += async (sender, args) => {
                            try { await scan; }
                            catch (Exception) { /* The caller observes the result, including cancellation. */ }
                            if (!progress.IsDisposed && progress.Visible) progress.DialogResult = DialogResult.OK;
                        };
                        if (progress.ShowDialog(this) != DialogResult.OK) cancel.Cancel();
                    }
                }
                var audit = await scan;
                if (cancel.IsCancellationRequested || IsDisposed || !familyWorkspace.Visible || key != workspaceFamilyKey) return;
                familyWorkspace.UseWaitCursor = false;
                ShowFamilyAudit(name, ids.Length, audit);
            }
            catch (OperationCanceledException) { }
            catch (Exception error) {
                if (!cancel.IsCancellationRequested && !IsDisposed)
                    MessageBox.Show(this, error.Message, L("의존성 검사 실패", "Dependency check failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally {
                if (Object.ReferenceEquals(familyAuditCancellation, cancel)) {
                    familyAuditCancellation = null;
                    if (!IsDisposed) familyWorkspace.UseWaitCursor = false;
                }
                cancel.Dispose();
            }
        }

        private void ShowFamilyAudit(string name, int partCount, FamilyDependencyAuditResult audit)
        {
            var cc = new List<FamilyAuditRow>();
            var dlc = new List<FamilyAuditRow>();
            var report = new StringBuilder().AppendLine(L("심즈 4 가구 콘텐츠 확인", "The Sims 4 household content check"))
                .AppendLine(name).AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
            string ccSummary = LF("직접 의상 참조 {0}개 · 누락 {1} · 미확인 {2}", "{0} direct outfit references · {1} missing · {2} unverified",
                partCount, audit.MissingCc, audit.UnverifiedCc);
            string dlcSummary = LF("누락 {0} · 미확인 {1}", "{0} missing · {1} unverified", audit.MissingDlc, audit.UnverifiedDlc);
            report.AppendLine(ccSummary).AppendLine(L("DLC ", "DLC ") + dlcSummary).AppendLine();
            foreach (var row in audit.Rows) {
                var list = String.Equals(row.Kind, "DLC", StringComparison.OrdinalIgnoreCase) ? dlc : cc;
                var status = row.Status == "missing" ? FamilyAuditStatus.Missing : row.Status == "present" ? FamilyAuditStatus.Available : FamilyAuditStatus.Unverified;
                string item = String.IsNullOrWhiteSpace(row.Name) ? row.Key : row.Name;
                string detail = String.Join(" · ", new[] { row.Key, row.Detail, String.Join(", ", row.Sources ?? new string[0]) }
                    .Where(value => !String.IsNullOrWhiteSpace(value) && !String.Equals(value, item, StringComparison.Ordinal)));
                if (status == FamilyAuditStatus.Available && list == cc) continue;
                list.Add(new FamilyAuditRow(item, status, detail));
                string statusLabel = status == FamilyAuditStatus.Missing ? L("누락", "Missing") : status == FamilyAuditStatus.Available ? L("확인됨", "Available") : L("미확인", "Unverified");
                report.AppendLine(row.Kind + " | " + statusLabel + " | " + item + (String.IsNullOrEmpty(detail) ? "" : " | " + detail));
            }
            string scope = L("의상에 직접 기록된 리소스를 비교합니다. 원래 패키지 이름이나 가구별 요구 팩 근거가 없으면 미확인으로 표시합니다.",
                "Checks direct outfit references. Original package names and household pack requirements need matching evidence.");
            report.AppendLine().AppendLine(scope);
            foreach (string note in audit.Notes) report.AppendLine(note);
            using (var dialog = new FamilyAuditView(name, ccSummary, cc, dlcSummary, dlc, report.ToString(), null,
                scope + (audit.Notes.Count == 0 ? "" : " " + audit.Notes[0]))) dialog.ShowDialog(this);
        }
    }
}
