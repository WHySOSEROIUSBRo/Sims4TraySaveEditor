using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private RelationshipGenealogy workspaceGenealogy;
        private string genealogyMemberKey;
        private RelationshipTreePanel workspaceTree;
        private SocialTarget workspaceTreeOriginal;

        private static string WorkMemberKey(Guid id) { return "work:" + id.ToString("N"); }

        private static bool SameFile(string first, string second) { return String.Equals(first, second, StringComparison.OrdinalIgnoreCase); }

        private IEnumerable<TrayMemberAddition> MemberAdditions(ExistingFamily resident, TrayFamily receiver)
        {
            return EditQueue().Where(edit => edit.TrayMember != null).Select(edit => edit.TrayMember).Where(addition =>
                resident != null ? addition.RecipientHouseholdId == resident.Id :
                receiver != null && SameFile(addition.RecipientTrayFile, receiver.FileName) &&
                    SameFile(addition.RecipientTraySha256, receiver.Digest));
        }

        private static TrayFamily FindMemberDonor(TrayMemberAddition addition, IEnumerable<TrayFamily> sources)
        {
            return sources.FirstOrDefault(source => SameFile(source.FileName, Path.GetFileName(addition.DonorPath)) &&
                SameFile(source.Digest, addition.DonorSha256));
        }

        private static FamilyWorkspaceMember DescribeMember(TrayFamily donor, SavedSim sim)
        {
            string photo;
            donor.SimThumbnailPaths.TryGetValue(sim.Id, out photo);
            return new FamilyWorkspaceMember {
                Key = sim.Id.ToString(CultureInfo.InvariantCulture), Name = sim.Name, ThumbnailPath = photo, SourceName = donor.Name,
                Species = EditorLabels.OccultSpecies(sim.OccultTypes) ?? SpeciesName(sim.SpeciesCode), Age = AgeName(sim.AgeFlags),
                Status = L("감정 · 미확인\r\n욕구 · 미확인", "Mood · Unverified\r\nNeeds · Unverified"),
                Skills = String.Join(Environment.NewLine, sim.Skills.Select(skill => EditorLabels.DescribeSkill(skill.TuningId, skill.RawValue))),
                Traits = String.Join(Environment.NewLine, sim.Traits.Select(EditorLabels.Trait))
            };
        }

        private static string AddedMemberDisplayName(TrayMemberAddition addition, SavedSim sim)
        {
            var edits = addition.MemberEdits;
            if (edits == null || edits.Length == 0) return sim.Name;
            var first = edits.LastOrDefault(item => item.FirstName != null);
            var last = edits.LastOrDefault(item => item.LastName != null);
            if (first == null && last == null) return sim.Name;
            return ((first == null ? sim.FirstName : first.FirstName) + " " +
                (last == null ? sim.LastName : last.LastName)).Trim();
        }

        private void ShowTrayMemberSources()
        {
            if (busy || !familyWorkspace.Visible) return;
            var recipient = WorkspaceTray(workspaceFamilyKey);
            familyWorkspace.ShowTrayMemberPicker(tray.Where(family => family.Sims.Any(sim => sim.Id != 0) &&
                !String.IsNullOrEmpty(family.Digest) && (recipient == null || !SameFile(family.FileName, recipient.FileName)))
                .OrderBy(family => family.Name, StringComparer.CurrentCultureIgnoreCase).Select(DescribeTrayFamily));
        }

        private static FamilyWorkspaceTrayFamily DescribeTrayFamily(TrayFamily family)
        {
            return new FamilyWorkspaceTrayFamily { Key = TrayKey(family), Name = family.Name,
                ThumbnailPath = family.ThumbnailPath, Members = family.Sims.Where(sim => sim.Id != 0)
                    .Select(sim => DescribeMember(family, sim)).ToList() };
        }

        private async Task AddWorkspaceMember(string donorKey, string memberKey)
        {
            if (busy || !familyWorkspace.Visible || !CompatibleSave) return;
            string recipientKey = workspaceFamilyKey;
            var captured = snapshot;
            var resident = WorkspaceResident(recipientKey);
            var receiver = WorkspaceTray(recipientKey);
            var donor = WorkspaceTray(donorKey);
            ulong simId;
            if ((resident == null && receiver == null) || donor == null || donor == receiver ||
                !UInt64.TryParse(memberKey, NumberStyles.None, CultureInfo.InvariantCulture, out simId) ||
                !donor.Sims.Any(sim => sim.Id == simId)) return;
            var additions = MemberAdditions(resident, receiver).ToArray();
            var duplicate = additions.FirstOrDefault(addition => addition.DonorSimId == simId &&
                SameFile(addition.DonorSha256, donor.Digest));
            if (duplicate != null) { familyWorkspace.CompleteTrayMemberAdd(WorkMemberKey(duplicate.WorkId)); return; }
            var reservation = receiver == null ? null : Queue().FirstOrDefault(item => TraySource(item) == receiver);
            if ((resident != null ? resident.Roster.Count : receiver.Sims.Count) - RemovedWorkspaceMembers(resident, reservation).Count +
                additions.Length >= 8) {
                WorkspaceProblem(L("이 가구에는 심을 8명까지 둘 수 있습니다.", "This household can hold up to eight Sims."));
                return;
            }
            var additionRequest = new TrayMemberAddition {
                WorkId = Guid.NewGuid(), DonorPath = Path.Combine(profile, "Tray", donor.FileName),
                DonorSha256 = donor.Digest, DonorSimId = simId, RecipientHouseholdId = resident == null ? 0 : resident.Id,
                RecipientTrayFile = receiver == null ? null : receiver.FileName,
                RecipientTraySha256 = receiver == null ? null : receiver.Digest
            };
            TrayImportPreflight preflight;
            SetBusy(true, L("선택한 심의 Tray 데이터를 확인하는 중입니다.", "Checking the selected Sim’s Tray data."));
            try {
                preflight = await Task.Run(() => TrayImport.PreflightMember(additionRequest.DonorPath, donor.Digest, simId));
            }
            finally { if (!IsDisposed) SetBusy(false, null); }
            if (!WorkspaceStillOpen(captured, recipientKey)) return;
            if (!preflight.CanImport) { WorkspaceProblem(preflight.BlockingReason); return; }
            var change = new EditorSaveChange { TrayMember = additionRequest };
            if (!await ValidateWorkspaceDraft(EditQueue().Concat(new[] { change })) ||
                !WorkspaceStillOpen(captured, recipientKey)) return;
            RememberDraftEdit(L("가구원 추가", "Add household member"));
            EditQueue().Add(change);
            MarkDraftChanged();
            RefreshWorld();
            familyWorkspace.SetDetail(BuildWorkspaceDetail(recipientKey));
            string key = WorkMemberKey(additionRequest.WorkId);
            familyWorkspace.CompleteTrayMemberAdd(key);
        }

        private bool WorkspaceStillOpen(SaveSnapshot captured, string key)
        {
            return !IsDisposed && captured == snapshot && familyWorkspace.Visible && SameFile(workspaceFamilyKey, key);
        }

        private void WorkspaceProblem(string description)
        {
            SetNotice(description);
            System.Windows.Forms.MessageBox.Show(this, description, L("가구와 족보", "Household and family tree"));
        }

        private async Task<bool> ValidateWorkspaceDraft(IEnumerable<EditorSaveChange> edits, IEnumerable<Placement> placements = null)
        {
            try {
                var ready = ResolveDraftChanges(tray, edits, placements ?? Queue());
                return ready.Count == 0 || await ValidateChanges(ready);
            }
            catch (InvalidOperationException error) { WorkspaceProblem(error.Message); return false; }
        }

        private async Task RemoveWorkspaceMember(string memberKey)
        {
            if (busy || !familyWorkspace.Visible) return;
            string recipient = workspaceFamilyKey;
            var source = snapshot;
            var resident = WorkspaceResident(recipient);
            var receiver = WorkspaceTray(recipient);
            var inclusion = MemberAdditions(resident, receiver)
                .FirstOrDefault(item => WorkMemberKey(item.WorkId) == memberKey);
            if (inclusion == null) return;
            var edits = EditQueue();
            var groups = new HashSet<Guid>(edits.Where(edit => edit.FamilyRelation != null && edit.FamilyRelation.GroupId != Guid.Empty &&
                WorkEndpoints(edit).Any(reference => reference.DraftMemberId == inclusion.WorkId)).Select(edit => edit.FamilyRelation.GroupId));
            var placement = receiver == null ? null : Queue().FirstOrDefault(item => TraySource(item) == receiver);
            Predicate<EditorSaveChange> remove = edit => edit.TrayMember == inclusion ||
                WorkEndpoints(edit).Any(reference => reference.DraftMemberId == inclusion.WorkId) ||
                (edit.FamilyRelation != null && groups.Contains(edit.FamilyRelation.GroupId));
            if (placement != null && placement.TrayExcludedSimIds != null) {
                if (receiver.Sims.Count - placement.TrayExcludedSimIds.Length + MemberAdditions(null, receiver).Count() <= 1) {
                    WorkspaceProblem(L("예약 가구에 심이 한 명은 있어야 합니다. 원래 가구원을 복원하거나 배치 예약을 취소하세요.",
                        "Keep a Sim in the household. Restore an original member or cancel the household's move-in."));
                    return;
                }
                if (!await ValidateWorkspaceDraft(edits.Where(edit => !remove(edit))) ||
                    !WorkspaceStillOpen(source, recipient)) return;
            }
            RememberDraftEdit(L("추가한 가구원 빼기", "Remove added member"));
            edits.RemoveAll(remove);
            ResetWorkspaceGenealogy();
            MarkDraftChanged();
            RefreshWorld();
            familyWorkspace.SetDetail(BuildWorkspaceDetail(workspaceFamilyKey));
        }

        private HashSet<ulong> RemovedWorkspaceMembers(ExistingFamily resident, Placement placement)
        {
            return resident == null ? new HashSet<ulong>(placement == null ? new ulong[0] : placement.TrayExcludedSimIds ?? new ulong[0]) :
                new HashSet<ulong>(EditQueue().Where(change => change.MemberRemoval != null &&
                    change.MemberRemoval.HouseholdId == resident.Id).Select(change => change.MemberRemoval.SimId));
        }

        private async Task RemoveOriginalWorkspaceMember(string memberKey)
        {
            if (busy || !CompatibleSave || !familyEditDetail || !familyWorkspace.Visible) return;
            string recipient = workspaceFamilyKey;
            var source = snapshot;
            var lot = selectedLot;
            var projected = ProjectOccupancy(lot);
            var resident = projected.Household;
            var reserved = projected.Reservation;
            ulong simId;
            if (!SameFile(recipient, LotHouseholdKey()) ||
                !UInt64.TryParse(memberKey, NumberStyles.None, CultureInfo.InvariantCulture, out simId) || simId == 0) return;
            var roster = resident != null ? resident.Roster : projected.Tray == null ? null : projected.Tray.Sims;
            var sim = roster == null ? null : roster.FirstOrDefault(item => item.Id == simId);
            if (sim == null) return;
            var removed = RemovedWorkspaceMembers(resident, reserved);
            if (!removed.Add(simId)) return;
            var edits = EditQueue();
            var draft = edits.ToList();
            var plan = Queue().ToList();
            if (resident != null) {
                if (roster.Count <= removed.Count) {
                    WorkspaceProblem(L("마지막 구성원을 빼려면 부지에서 가구 퇴거를 사용하세요.",
                        "To remove the last member, use the household move-out on the lot."));
                    return;
                }
                draft.Add(new EditorSaveChange { MemberRemoval = new SavedMemberRemoval {
                    HouseholdId = resident.Id, SimId = simId
                } });
            }
            else {
                if (roster.Count + MemberAdditions(null, projected.Tray).Count() <= removed.Count) {
                    WorkspaceProblem(L("예약 가구에 심이 한 명은 있어야 합니다. 배치 예약 취소로 가구 전체를 뺄 수 있습니다.",
                        "Keep at least one Sim in this move-in. Cancel the move-in to remove the entire household."));
                    return;
                }
                int index = plan.IndexOf(reserved);
                if (index < 0) return;
                var revised = DraftRecoveryState.CopyPlacement(reserved);
                revised.TrayExcludedSimIds = removed.OrderBy(id => id).ToArray();
                plan[index] = revised;
            }
            if (!await ValidateWorkspaceDraft(draft, plan) || !WorkspaceStillOpen(source, recipient) || selectedLot != lot) return;
            int placementIndex = reserved == null ? -1 : Queue().IndexOf(reserved);
            if (resident == null && placementIndex < 0) return;
            RememberDraftEdit(L("가구원 빼기", "Remove household member"));
            if (resident != null) {
                edits.Clear();
                edits.AddRange(draft);
            }
            else {
                Queue()[placementIndex] = plan[placementIndex];
            }
            ResetWorkspaceGenealogy();
            MarkDraftChanged();
            RefreshWorld();
            familyWorkspace.SetDetail(BuildWorkspaceDetail(recipient));
            SetNotice(resident != null ? LF("{0} · 저장하면 새 미입주 가구로 분리됩니다.", "{0} · Moves to a new unhoused household on save.", sim.Name)
                : LF("{0} · 이 입주 명단에서 뺐습니다.", "{0} · Removed from this move-in.", sim.Name));
        }

        private void ResetWorkspaceGenealogy()
        {
            workspaceGenealogy = null;
            genealogyMemberKey = null;
            workspaceTree = null;
            workspaceTreeOriginal = null;
            if (familyWorkspace != null) familyWorkspace.CloseInlineGenealogy();
        }

        private void DiscardWorkspaceGenealogy()
        {
            if (busy || workspaceGenealogy == null) return;
            if (workspaceGenealogy.Changed && System.Windows.Forms.MessageBox.Show(this,
                L("아직 적용하지 않은 혈연 변경을 취소하고 가구 상세로 돌아갈까요?",
                    "Discard unapplied family links and return to household details?"),
                L("혈연 편집 취소", "Cancel family tree edits"), System.Windows.Forms.MessageBoxButtons.YesNo,
                System.Windows.Forms.MessageBoxIcon.Question, System.Windows.Forms.MessageBoxDefaultButton.Button2) !=
                System.Windows.Forms.DialogResult.Yes) return;
            ResetWorkspaceGenealogy();
        }

        private SocialTarget AddedSocialTarget(TrayMemberAddition addition, ExistingFamily resident, TrayFamily receiver,
            string name, LotEntry lot, bool includePortraits, string householdPhoto)
        {
            var donor = FindMemberDonor(addition, tray);
            var donorSim = donor == null ? null : donor.Sims.FirstOrDefault(sim => sim.Id == addition.DonorSimId);
            if (donorSim == null) return null;
            string photo = null;
            if (includePortraits) donor.SimThumbnailPaths.TryGetValue(donorSim.Id, out photo);
            return new SocialTarget { Reference = new SocialSimReference { DraftMemberId = addition.WorkId },
                ZoneId = lot == null ? 0 : lot.ZoneId, HouseholdId = resident == null ? 0 : resident.Id,
                HouseholdScope = resident != null ? ResidentKey(resident) : TrayKey(receiver), Name = AddedMemberDisplayName(addition, donorSim), Household = name,
                World = lot == null ? "" : EditorLocale.World(EditorLocale.WorldKey(lot)),
                Lot = lot == null ? "" : EditorLocale.Lot(lot), Age = donorSim.AgeFlags,
                CanEditFamily = CanListSocialSim(donorSim), CanEditSocial = lot != null && CanListSocialSim(donorSim),
                PortraitIsIndividual = photo != null, ThumbnailPath = photo, HouseholdThumbnailPath = householdPhoto
            };
        }

        private IEnumerable<SocialTarget> UnplacedTrayMembers(TrayFamily receiver, bool photos)
        {
            foreach (var sim in receiver.Sims.Where(sim => sim.Id != 0))
            {
                var row = new SocialTarget { Reference = new SocialSimReference { SimId = sim.Id, TrayFile = receiver.FileName },
                    HouseholdScope = TrayKey(receiver), Household = receiver.Name, Name = sim.Name, Age = sim.AgeFlags,
                    CanEditFamily = CanListSocialSim(sim), CanEditSocial = false };
                if (photos) ApplyPortrait(row, receiver.SimThumbnailPaths, receiver.ThumbnailPath);
                yield return row;
            }
            foreach (var addition in MemberAdditions(null, receiver))
            {
                var row = AddedSocialTarget(addition, null, receiver, receiver.Name, null, photos, receiver.ThumbnailPath);
                if (row != null) yield return row;
            }
        }

        private async Task OpenWorkspaceGenealogy(string centerKey, string addedKey)
        {
            if (busy || !CompatibleSave || !familyWorkspace.Visible) return;
            if (genealogyMemberKey == addedKey && familyWorkspace.ResumeInlineGenealogy()) return;
            var captured = snapshot;
            string recipientKey = workspaceFamilyKey;
            var receiver = WorkspaceTray(recipientKey);
            var read = genealogyRead;
            IReadOnlyList<FamilyRelationshipSnapshot> baseline;
            try { baseline = read == null ? new FamilyRelationshipSnapshot[0] : await read; }
            catch (Exception error) { WorkspaceProblem(error.Message); return; }
            if (!WorkspaceStillOpen(captured, recipientKey)) return;
            var directory = PlacedSocialSims(true).ToList();
            var family = directory.Where(sim => SameFile(sim.HouseholdScope, recipientKey)).ToArray();
            bool unplaced = family.Length == 0 && receiver != null;
            if (unplaced) family = UnplacedTrayMembers(receiver, true).ToArray();
            if (unplaced) directory = family.ToList();
            var added = family.FirstOrDefault(sim => sim.Reference.DraftMemberId != Guid.Empty &&
                WorkMemberKey(sim.Reference.DraftMemberId) == addedKey);
            var center = family.FirstOrDefault(sim => sim.Reference.DraftMemberId == Guid.Empty &&
                sim.Reference.SimId.ToString(CultureInfo.InvariantCulture) == centerKey);
            if (added == null || center == null) return;
            ResetWorkspaceGenealogy();
            genealogyMemberKey = addedKey;
            workspaceGenealogy = new RelationshipGenealogy(PlacedFamilyLinks(baseline, receiver), EditQueue());
            var tree = new RelationshipTreePanel(directory, familyWorkspace.SharedPhotos, workspaceGenealogy, read != null) {
                AllowCenterNavigation = false
            };
            var picker = new RelationshipFamilyPanel(directory, familyWorkspace.SharedPhotos);
            var social = new RelationshipDraft(savedSocial, EditQueue(), CompatibleSave);
            Action<SocialTarget> showCandidates = root => {
                if (root == null) return;
                picker.SetDnaMode(root, target => workspaceGenealogy.IsFamily(root, target),
                    target => social.Read(root, target).Friendship, target => social.Read(root, target).Romance);
            };
            picker.DnaMemberSelected += tree.SelectCandidate;
            tree.AddRequested += showCandidates;
            tree.CenterChanged += showCandidates;
            tree.SetCompactRoots(family.Where(sim => sim.Reference.DraftMemberId == Guid.Empty), center);
            showCandidates(center);
            tree.SetCandidate(added);
            workspaceTree = tree;
            workspaceTreeOriginal = added;
            familyWorkspace.ShowInlineGenealogy(tree, picker);
        }

        private async Task ApplyWorkspaceGenealogy()
        {
            var genealogy = workspaceGenealogy;
            if (busy || genealogy == null || !familyWorkspace.InlineGenealogyVisible) return;
            var captured = snapshot;
            string recipient = workspaceFamilyKey;
            if (genealogy.Changed)
            {
                var edits = EditQueue();
                var pending = genealogy.Pending.ToArray();
                if (!await ValidateWorkspaceDraft(edits.Where(edit => edit.FamilyRelation == null).Concat(pending)) ||
                    !WorkspaceStillOpen(captured, recipient) || genealogy != workspaceGenealogy) return;
                RememberDraftEdit(L("혈연 편집", "Edit family links"));
                edits.RemoveAll(edit => edit.FamilyRelation != null);
                edits.AddRange(pending);
                MarkDraftChanged();
                RefreshWorld();
            }
            ResetWorkspaceGenealogy();
            familyWorkspace.SetDetail(BuildWorkspaceDetail(recipient));
        }

        private IEnumerable<string> DescribeAddedFamilyLinks(TrayMemberAddition addition, TrayFamily receiver,
            IList<SocialTarget> placed)
        {
            var reference = new SocialSimReference { DraftMemberId = addition.WorkId };
            var directory = placed.Count == 0 && receiver != null ? UnplacedTrayMembers(receiver, false).ToList() : placed;
            foreach (var entry in EditQueue().Where(edit => edit.FamilyRelation != null))
            {
                var link = entry.FamilyRelation;
                var relative = RelationshipGenealogy.Other(link, reference);
                if (relative == null) continue;
                var target = directory.FirstOrDefault(sim => SocialPairs.IsSameSim(relative, sim.Reference));
                if (target == null) continue;
                bool first = SocialPairs.IsSameSim(link.First, reference);
                string kind = SpecialFamilyLinks.IsSpecial(link.Operation) ? SpecialFamilyLinks.Role(link.Operation, link.Maternal, first) :
                    RelationshipGenealogy.Spouse(link) ? L("배우자", "Spouse") : first ? L("부모", "Parent") : L("자녀", "Child");
                yield return kind + " · " + target.Name;
            }
        }

        private static IEnumerable<SocialSimReference> WorkEndpoints(EditorSaveChange edit)
        {
            if (edit.SimState != null) yield return edit.SimState.Sim;
            if (edit.Social != null) {
                yield return edit.Social.First;
                yield return edit.Social.Second;
            }
            if (edit.FamilyRelation != null) {
                yield return edit.FamilyRelation.First;
                yield return edit.FamilyRelation.Second;
                if (edit.FamilyRelation.GroupCenter != null) yield return edit.FamilyRelation.GroupCenter;
            }
        }

        private static HashSet<EditorSaveChange> SuspendRemovedMemberRelations(IEnumerable<EditorSaveChange> edits,
            IEnumerable<Placement> placements)
        {
            var removedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var placement in placements.Where(item => item.TrayExcludedSimIds != null))
                foreach (ulong id in placement.TrayExcludedSimIds)
                    removedKeys.Add(SocialPairs.SimKey(new SocialSimReference { TrayFile = placement.TrayFile, SimId = id }));
            var savedRemovals = edits.Where(item => item.MemberRemoval != null).ToDictionary(item => item.MemberRemoval.SimId,
                item => item.MemberRemoval.HouseholdId);
            foreach (var removal in edits.Where(item => item.MemberRemoval != null))
                removedKeys.Add(SocialPairs.SimKey(new SocialSimReference { SimId = removal.MemberRemoval.SimId }));
            var suspended = new HashSet<EditorSaveChange>();
            if (removedKeys.Count == 0) return suspended;
            suspended.UnionWith(edits.Where(edit => WorkEndpoints(edit).Any(reference => removedKeys.Contains(SocialPairs.SimKey(reference)))));
            ulong sourceHousehold;
            suspended.UnionWith(edits.Where(edit => edit.SimId.HasValue &&
                savedRemovals.TryGetValue(edit.SimId.Value, out sourceHousehold) && edit.HouseholdId == sourceHousehold));
            var groups = new HashSet<Guid>(suspended.Where(edit => edit.FamilyRelation != null && edit.FamilyRelation.GroupId != Guid.Empty)
                .Select(edit => edit.FamilyRelation.GroupId));
            if (groups.Count != 0)
                suspended.UnionWith(edits.Where(edit => edit.FamilyRelation != null && groups.Contains(edit.FamilyRelation.GroupId)));
            return suspended;
        }

        private HashSet<EditorSaveChange> DormantMemberEdits(IList<EditorSaveChange> edits, IEnumerable<Placement> placements,
            bool preserveCrossHousehold)
        {
            var paused = new HashSet<EditorSaveChange>();
            var assignments = placements.ToLookup(placement => placement.TrayFile, StringComparer.OrdinalIgnoreCase);
            var moving = new HashSet<ulong>(edits.Where(edit => edit.ZoneId.HasValue).Select(edit => edit.HouseholdId));
            var evicted = new HashSet<ulong>(edits.Where(edit => edit.EvictZoneId.HasValue).Select(edit => edit.HouseholdId));
            var dormant = new Dictionary<string, List<TrayMemberAddition>>(StringComparer.OrdinalIgnoreCase);
            foreach (var edit in edits.Where(item => item.TrayMember != null))
            {
                var addition = edit.TrayMember;
                var receiver = addition.RecipientHouseholdId == 0 ? null : snapshot.FindFamily(addition.RecipientHouseholdId);
                bool active = addition.RecipientTrayFile != null ?
                    assignments[addition.RecipientTrayFile].Any(item => SameFile(item.TrayDigest, addition.RecipientTraySha256)) :
                    receiver != null && (moving.Contains(receiver.Id) || (receiver.HomeZone != 0 && !evicted.Contains(receiver.Id)));
                if (active) continue;
                string household = addition.RecipientTrayFile ?? addition.RecipientHouseholdId.ToString(CultureInfo.InvariantCulture);
                List<TrayMemberAddition> entries;
                if (!dormant.TryGetValue(household, out entries)) dormant.Add(household, entries = new List<TrayMemberAddition>());
                entries.Add(addition);
                paused.Add(edit);
            }
            foreach (var household in dormant.Values)
            {
                var representative = household[0];
                var memberIds = new HashSet<Guid>(household.Select(addition => addition.WorkId));
                var allChanges = edits.Where(edit => edit.FamilyRelation != null || edit.Social != null || edit.SimState != null);
                var grouped = allChanges.Where(edit => edit.FamilyRelation != null && edit.FamilyRelation.GroupId != Guid.Empty)
                    .ToLookup(edit => edit.FamilyRelation.GroupId);
                var bundles = grouped.Select(group => (IEnumerable<EditorSaveChange>)group)
                    .Concat(allChanges.Where(edit => edit.FamilyRelation == null || edit.FamilyRelation.GroupId == Guid.Empty)
                        .Select(edit => (IEnumerable<EditorSaveChange>)new[] { edit }));
                foreach (var bundle in bundles)
                {
                    var refs = bundle.SelectMany(WorkEndpoints).ToArray();
                    if (!refs.Any(reference => memberIds.Contains(reference.DraftMemberId) ||
                        (representative.RecipientTrayFile != null && SameFile(reference.TrayFile, representative.RecipientTrayFile)))) continue;
                    if (preserveCrossHousehold || refs.All(reference => {
                        if (reference.DraftMemberId != Guid.Empty) return memberIds.Contains(reference.DraftMemberId);
                        if (reference.TrayFile != null) return SameFile(reference.TrayFile, representative.RecipientTrayFile);
                        var sim = snapshot.FindSim(reference.SimId);
                        return sim != null && sim.HouseholdId == representative.RecipientHouseholdId;
                    })) paused.UnionWith(bundle);
                }
            }
            return paused;
        }
    }
}
