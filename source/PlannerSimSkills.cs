using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private sealed class SimSkillsEntry
        {
            internal SavedSim Sim;
            internal TrayMemberAddition Addition;
            internal SimSkillsMember View;
            internal readonly List<EditorSaveChange> Pending = new List<EditorSaveChange>();

            internal SocialSimReference Reference(TrayFamily receiver)
            {
                return Addition == null ? new SocialSimReference { SimId = Sim.Id, TrayFile = receiver == null ? null : receiver.FileName }
                    : Addition.NewReference();
            }
        }

        private async Task OpenLotSimSkills(bool careerOnly = false)
        {
            var subject = SelectedToolSubject();
            if (subject == null) return;
            var save = subject.Save;
            if (!subject.IsTray && CompatibleSave && nameEditSnapshot != save) {
                SetBusy(true, L("가구원 정보를 확인하는 중입니다.", "Checking the household’s Sims."));
                try {
                    editableSimNames = await Task.Run(() => EditorSaveWriter.GetEditableSimNames(save.Path, save.Fingerprint));
                    nameEditSnapshot = save;
                }
                catch (Exception) { editableSimNames = new HashSet<ulong>(); }
                finally { if (!IsDisposed) SetBusy(false, null); }
            }
            if (!IsCurrentToolSubject(subject) || activeLotTool != null) return;
            var entries = SimSkillsRoster(subject);
            if (entries.Count == 0) return;
            await FillSimSkillsState(subject, entries);
            if (!IsCurrentToolSubject(subject) || activeLotTool != null) return;
            string title = subject.IsTray ? subject.Reservation.DisplayName : ScheduledHouseholdName(subject.Family);
            var editor = new SimSkillsWorkspace(title, entries.Select(entry => entry.View), CaptureRelationshipMap, careerOnly);
            editor.Cancelled += CloseLotTool;
            editor.Applied += async () => await CommitSimSkills(subject, entries, careerOnly);
            PresentLotTool(editor);
            editor.AnimateOpen();
        }

        private List<SimSkillsEntry> SimSkillsRoster(LotToolSubject subject)
        {
            var resident = subject.IsTray ? null : subject.Family;
            var removed = RemovedWorkspaceMembers(resident, subject.Reservation);
            var edits = PendingToolEdits(subject);
            IDictionary<ulong, string> portraits = subject.IsTray ? subject.Tray.SimThumbnailPaths :
                ResidentSimPortraits(subject.Family);
            var entries = new List<SimSkillsEntry>();
            foreach (var sim in subject.Family.Roster.Where(item => item.Id != 0 && !removed.Contains(item.Id))) {
                string portrait;
                portraits.TryGetValue(sim.Id, out portrait);
                bool canRename = subject.IsTray ? (sim.SpeciesCode ?? 1) == 1 :
                    nameEditSnapshot == snapshot && editableSimNames.Contains(sim.Id);
                entries.Add(SimSkillsRow(sim, null, edits.Where(edit => edit.SimId == sim.Id), portrait, canRename));
            }
            foreach (var addition in MemberAdditions(resident, subject.Tray)) {
                var donor = FindMemberDonor(addition, tray);
                var sim = donor == null ? null : donor.Sims.FirstOrDefault(item => item.Id == addition.DonorSimId);
                if (sim == null) continue;
                string portrait;
                donor.SimThumbnailPaths.TryGetValue(sim.Id, out portrait);
                entries.Add(SimSkillsRow(sim, addition, addition.MemberEdits ?? new EditorSaveChange[0], portrait, (sim.SpeciesCode ?? 1) == 1));
            }
            return entries;
        }

        private SimSkillsEntry SimSkillsRow(SavedSim sim, TrayMemberAddition addition, IEnumerable<EditorSaveChange> edits,
            string portrait, bool canRename)
        {
            var entry = new SimSkillsEntry { Sim = sim, Addition = addition };
            entry.Pending.AddRange(edits.Where(IsSimSkillsNameOrLevel));
            var first = entry.Pending.LastOrDefault(item => item.FirstName != null);
            var last = entry.Pending.LastOrDefault(item => item.LastName != null);
            var view = new SimSkillsMember {
                Key = addition == null ? sim.Id.ToString(CultureInfo.InvariantCulture) : WorkMemberKey(addition.WorkId),
                FirstName = first == null ? sim.FirstName ?? "" : first.FirstName,
                LastName = last == null ? sim.LastName ?? "" : last.LastName,
                ThumbnailPath = portrait, CanRename = CompatibleSave && canRename,
                Species = EditorLabels.SimOccultSpecies(sim) ?? SpeciesName(sim.SpeciesCode), Age = AgeName(sim.AgeFlags)
            };
            foreach (var source in sim.Skills.OrderBy(skill => EditorLabels.Skill(skill.TuningId), StringComparer.CurrentCultureIgnoreCase)) {
                var pending = entry.Pending.LastOrDefault(item => item.SkillId == source.TuningId);
                float limit;
                int maxLevel = 0, catalogMax;
                int? original = SkillLevel(source.TuningId, source.RawValue);
                bool editable = CompatibleSave && EditorFeatures.SkillEdits && original.HasValue &&
                    EditorSaveWriter.TryGetSkillLimit(source.TuningId, out limit) &&
                    EditorLabels.TryGetSkillLevel(source.TuningId, limit, out maxLevel, out catalogMax);
                view.Skills.Add(new SimSkillsSkill { Id = source.TuningId, Name = EditorLabels.Skill(source.TuningId),
                    OriginalLevel = original, Level = pending == null || pending.RemoveSkill ? original : SkillLevel(source.TuningId, pending.SkillXp),
                    Maximum = editable ? (int?)maxLevel : null, Removed = pending != null && pending.RemoveSkill });
            }
            if (CompatibleSave && EditorFeatures.SkillEdits && !sim.IsDeceased && sim.SpeciesCode.GetValueOrDefault() <= 1)
                view.LearnableSkills = SkillCatalog.Learnable(sim.AgeFlags.GetValueOrDefault()).ToArray();
            var existingSkills = new HashSet<ulong>(view.Skills.Select(skill => skill.Id));
            foreach (var pending in entry.Pending.Where(edit => edit.SkillId.HasValue && edit.SkillXp.HasValue &&
                !existingSkills.Contains(edit.SkillId.Value))) {
                int level, maximum;
                ulong id = pending.SkillId.Value;
                if (!EditorLabels.TryGetSkillLevel(id, pending.SkillXp.Value, out level, out maximum) || level == 0) continue;
                view.Skills.Add(new SimSkillsSkill { Id = id, Name = EditorLabels.Skill(id), IsNew = true,
                    Level = level, Maximum = view.LearnableSkills.Contains(id) ? (int?)maximum : null });
            }
            entry.View = view;
            view.RefreshSkillOptions = () => {
                if (!CompatibleSave || !EditorFeatures.SkillEdits || sim.IsDeceased || sim.SpeciesCode.GetValueOrDefault() > 1) {
                    view.LearnableSkills = new ulong[0];
                    return;
                }
                ulong originalAge = sim.AgeFlags.GetValueOrDefault(), targetAge = TraitEditingAge(entry);
                view.LearnableSkills = SkillCatalog.Learnable(originalAge)
                    .Where(skill => SkillCatalog.CanLearn(skill, targetAge)).ToArray();
            };
            view.RefreshSkillOptions();
            return entry;
        }

        private static int? SkillLevel(ulong skill, float? xp)
        {
            int level, max;
            return xp.HasValue && EditorLabels.TryGetSkillLevel(skill, xp.Value, out level, out max) ? (int?)level : null;
        }

        private static bool IsSimSkillsNameOrLevel(EditorSaveChange edit)
        {
            return edit.SimId.HasValue && !edit.ZoneId.HasValue && !edit.EvictZoneId.HasValue &&
                edit.RelationEdit == SimRelationEdit.None && (edit.SkillId.HasValue || edit.FirstName != null || edit.LastName != null);
        }

        private static EditorSaveChange[] SimSkillEdits(SimSkillsEntry entry, ulong household, SimSkillsMember view)
        {
            var result = new List<EditorSaveChange>();
            ulong id = entry.Sim.Id;
            if (view.CanRename) {
                string first = view.FirstName.Trim(), last = view.LastName.Trim();
                first = first == (entry.Sim.FirstName ?? "") ? null : first;
                last = last == (entry.Sim.LastName ?? "") ? null : last;
                if (first != null || last != null) result.Add(new EditorSaveChange {
                    HouseholdId = household, SimId = id, FirstName = first, LastName = last });
            }
            else result.AddRange(entry.Pending.Where(edit => edit.FirstName != null || edit.LastName != null));
            foreach (var skill in view.Skills) {
                var previous = entry.Pending.LastOrDefault(edit => edit.SkillId == skill.Id);
                if (skill.IsNew && skill.Removed) continue;
                bool wasRemoved = previous != null && previous.RemoveSkill;
                int? original = previous == null || wasRemoved ? skill.OriginalLevel : SkillLevel(skill.Id, previous.SkillXp);
                if (!skill.CanEdit || (skill.Level == original && skill.Removed == wasRemoved)) {
                    if (previous != null) result.Add(previous);
                    continue;
                }
                if (skill.Removed) result.Add(new EditorSaveChange { HouseholdId = household, SimId = id, SkillId = skill.Id, RemoveSkill = true });
                else if (skill.Level != skill.OriginalLevel && skill.Level.HasValue) {
                    float xp;
                    if (EditorLabels.TryGetSkillXpForLevel(skill.Id, skill.Level.Value, out xp))
                        result.Add(new EditorSaveChange { HouseholdId = household, SimId = id, SkillId = skill.Id, SkillXp = xp });
                }
            }
            result.AddRange(entry.Pending.Where(item => item.SkillId.HasValue && !view.Skills.Any(skill => item.SkillId == skill.Id)));
            return result.ToArray();
        }

        private async Task CommitSimSkills(LotToolSubject subject, List<SimSkillsEntry> members, bool careerOnly = false)
        {
            var panel = activeLotTool as SimSkillsWorkspace;
            if (busy || panel == null || !IsCurrentToolSubject(subject)) return;
            var traitIssue = careerOnly ? null : members.Select(member => member.View.ValidateTraitChanges == null ? null : member.View.ValidateTraitChanges())
                .FirstOrDefault(message => !String.IsNullOrWhiteSpace(message));
            if (traitIssue != null) {
                SetNotice(traitIssue);
                System.Windows.Forms.MessageBox.Show(this, traitIssue, L("특성 편집", "Edit traits"));
                return;
            }
            var current = EditQueue();
            var plan = Queue();
            var draft = current.ToList();
            Placement revised = null;
            int index = subject.IsTray ? plan.IndexOf(subject.Reservation) : -1;
            if (subject.IsTray && index < 0) return;
            if (!careerOnly) {
                var added = members.Where(member => member.Addition != null).ToDictionary(member => member.Addition.WorkId);
                foreach (var edit in current.Where(item => item.TrayMember != null && added.ContainsKey(item.TrayMember.WorkId))) {
                    var member = added[edit.TrayMember.WorkId];
                    var retained = (edit.TrayMember.MemberEdits ?? new EditorSaveChange[0]).Where(item => !IsSimSkillsNameOrLevel(item));
                    var copy = DraftRecoveryState.CopyChange(edit);
                    copy.TrayMember.MemberEdits = retained.Concat(SimSkillEdits(member, 0, member.View)).ToArray();
                    draft[draft.IndexOf(edit)] = copy;
                }

                var originalMembers = members.Where(member => member.Addition == null).ToArray();
                var originalIds = new HashSet<ulong>(originalMembers.Select(member => member.Sim.Id));
                var replacement = originalMembers.SelectMany(member => SimSkillEdits(member, subject.Family.Id, member.View)).ToArray();
                Predicate<EditorSaveChange> replaces = edit => IsSimSkillsNameOrLevel(edit) && originalIds.Contains(edit.SimId.Value);
                if (subject.IsTray) {
                    revised = DraftRecoveryState.CopyPlacement(subject.Reservation);
                    revised.MemberEdits = (revised.MemberEdits ?? new EditorSaveChange[0]).Where(item => !replaces(item)).Concat(replacement).ToArray();
                }
                else {
                    draft.RemoveAll(edit => edit.HouseholdId == subject.Family.Id && replaces(edit));
                    draft.AddRange(replacement);
                }
            }
            UpdateSimSkillsStateDraft(subject, members, draft, careerOnly);
            if ((revised == null || DraftRecoveryFile.SamePlacement(revised, subject.Reservation)) &&
                DraftRecoveryFile.SameEdits(current, draft)) {
                await ReloadAppliedSimSkills(subject, members, panel);
                return;
            }
            var placements = plan.Select(item => revised != null && item == subject.Reservation ? revised : item);
            if (!await ValidateWorkspaceDraft(draft, placements) || !IsCurrentToolSubject(subject) || activeLotTool != panel) return;
            RememberDraftEdit(careerOnly ? L("직업·학교 편집", "Edit careers and school") : L("심·기술 편집", "Edit Sims and skills"));
            if (revised != null) {
                plan[index] = revised;
                subject.Reservation = revised;
            }
            current.Clear();
            current.AddRange(draft);
            MarkDraftChanged();
            RefreshWorld();
            if (!await ReloadAppliedSimSkills(subject, members, panel)) return;
            panel.CaptureMap();
            SetNotice(careerOnly ?
                L("직업·학교 변경을 적용했습니다. 계속 편집하거나 새 슬롯을 저장하세요.", "Career and school changes applied. Continue editing or save a new slot.") :
                L("심·기술 변경을 적용했습니다. 계속 편집하거나 새 슬롯을 저장하세요.", "Sim and skill changes applied. Continue editing or save a new slot."));
        }

        private async Task<bool> ReloadAppliedSimSkills(LotToolSubject subject, List<SimSkillsEntry> members, SimSkillsWorkspace panel)
        {
            var refreshed = SimSkillsRoster(subject);
            await FillSimSkillsState(subject, refreshed);
            if (!IsCurrentToolSubject(subject) || activeLotTool != panel) return false;
            members.Clear();
            members.AddRange(refreshed);
            panel.AcceptAppliedChanges(members.Select(member => member.View));
            return true;
        }
    }
}
