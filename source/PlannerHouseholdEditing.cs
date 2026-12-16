using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private Placement ReservedTrayAt(LotEntry lot)
        {
            return lot == null ? null : Queue().FirstOrDefault(item => item.ZoneId == lot.ZoneId);
        }

        private ExistingFamily IncomingSaveFamily(LotEntry lot)
        {
            var move = lot == null ? null : EditQueue().FirstOrDefault(item => item.ZoneId == lot.ZoneId);
            return move == null ? null : snapshot.FindFamily(move.HouseholdId);
        }

        private TrayFamily TraySource(Placement placement)
        {
            return placement == null ? null : tray.FirstOrDefault(item =>
                String.Equals(item.FileName, placement.TrayFile, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(item.Digest, placement.TrayDigest, StringComparison.OrdinalIgnoreCase));
        }

        private string LotHouseholdKey()
        {
            var projected = ProjectOccupancy(selectedLot);
            return projected.Tray != null ? TrayKey(projected.Tray) :
                projected.Household != null ? ResidentKey(projected.Household) : null;
        }

        private sealed class ProjectedOccupancy
        {
            internal Placement Reservation;
            internal ExistingFamily Original, Household;
            internal TrayFamily Tray;
            internal bool IsMoving, IsEvicting;
            internal string Problem, Name;
        }

        private ProjectedOccupancy ProjectOccupancy(LotEntry lot)
        {
            var result = new ProjectedOccupancy();
            if (lot == null || snapshot == null) return result;
            result.Original = snapshot.FindResident(lot);
            result.Reservation = ReservedTrayAt(lot);
            result.IsEvicting = QueuedEviction(lot.ZoneId) != null;
            if (result.Reservation != null)
            {
                result.IsMoving = true;
                result.Tray = TraySource(result.Reservation);
                if (result.Tray != null) result.Name = result.Reservation.DisplayName;
                else result.Problem = L("Tray 원본 확인 필요", "Check the original Tray files");
                return result;
            }
            result.IsMoving = EditQueue().Any(edit => edit.ZoneId == lot.ZoneId);
            if (result.IsMoving)
            {
                result.Household = IncomingSaveFamily(lot);
                if (result.Household == null || !result.Household.RosterVerified)
                {
                    result.Household = null;
                    result.Problem = L("입주 가구 확인 필요", "Check the incoming household");
                }
            }
            else if (!result.IsEvicting && result.Original != null && result.Original.RosterVerified)
                result.Household = result.Original;
            result.Name = ScheduledHouseholdName(result.Household);
            return result;
        }

        private string ProjectedPhoto(ProjectedOccupancy projected)
        {
            if (projected.Tray == null)
                return projected.Household == null ? null : TrayLibrary.FindResidentThumbnail(projected.Household, tray);
            var excluded = projected.Reservation.TrayExcludedSimIds;
            if (excluded == null || !projected.Tray.Sims.All(sim => excluded.Contains(sim.Id))) return projected.Tray.ThumbnailPath;
            foreach (var addition in MemberAdditions(null, projected.Tray)) {
                var donor = FindMemberDonor(addition, tray);
                string photo;
                if (donor != null && donor.SimThumbnailPaths.TryGetValue(addition.DonorSimId, out photo)) return photo;
            }
            return null;
        }

        private List<EditorSaveChange> HouseholdEdits(ExistingFamily household)
        {
            return EditQueue().Where(item => item.HouseholdId == household.Id && !item.ZoneId.HasValue && !item.EvictZoneId.HasValue).ToList();
        }

        private ulong? ScheduledFunds(ExistingFamily household)
        {
            var edit = household == null ? null : HouseholdEdits(household).LastOrDefault(item => item.Funds.HasValue);
            return edit == null ? null : edit.Funds;
        }

        private string ScheduledHouseholdName(ExistingFamily household)
        {
            if (household == null) return null;
            var edit = HouseholdEdits(household).LastOrDefault(item => item.HouseholdName != null);
            return edit == null ? household.Name : edit.HouseholdName;
        }

        private Control activeLotTool;

        private sealed class LotToolSubject
        {
            internal SaveSnapshot Save;
            internal LotEntry Lot;
            internal ExistingFamily Family;
            internal Placement Reservation;
            internal TrayFamily Tray;
            internal bool IsTray { get { return Tray != null; } }
            internal string Key { get { return IsTray ? TrayKey(Tray) : ResidentKey(Family); } }
        }

        private LotToolSubject SelectedToolSubject()
        {
            if (IsDisposed || busy || snapshot == null || selectedLot == null || activeLotTool != null) return null;
            var projected = ProjectOccupancy(selectedLot);
            var booking = projected.Reservation;
            var trayFamily = projected.Tray;
            var family = projected.Household;
            if (trayFamily != null) {
                family = new ExistingFamily { Name = trayFamily.Name, Funds = trayFamily.Funds, Description = trayFamily.Description };
                family.Roster.AddRange(trayFamily.Sims);
            }
            return family == null ? null : new LotToolSubject { Save = snapshot, Lot = selectedLot, Family = family, Reservation = booking, Tray = trayFamily };
        }

        private bool IsCurrentToolSubject(LotToolSubject subject)
        {
            return !IsDisposed && subject.Save == snapshot && subject.Lot == selectedLot && subject.Key == LotHouseholdKey();
        }

        private List<EditorSaveChange> PendingToolEdits(LotToolSubject subject)
        {
            if (!subject.IsTray) return HouseholdEdits(subject.Family);
            var reservation = subject.Reservation;
            var pending = (reservation.MemberEdits ?? new EditorSaveChange[0]).ToList();
            pending.Add(new EditorSaveChange { HouseholdName = String.IsNullOrWhiteSpace(reservation.DesiredName) ? null : reservation.DesiredName,
                Funds = reservation.DesiredFunds, Description = reservation.DesiredDescription });
            return pending;
        }

        private async Task OpenLotHouseholdEditor(HouseholdEditorSection section)
        {
            if (section == HouseholdEditorSection.Skills) {
                await OpenLotSimSkills();
                return;
            }
            var subject = SelectedToolSubject();
            if (subject == null) return;
            if (!IsCurrentToolSubject(subject) || activeLotTool != null) return;
            var hidden = RemovedWorkspaceMembers(subject.IsTray ? null : subject.Family, subject.Reservation);
            var editor = new HouseholdEditorForm(subject.Family, ResidentRows(subject.Family, subject.IsTray).Where(row => !hidden.Contains(row.Id)).ToList(),
                PendingToolEdits(subject), section,
                CompatibleSave, CompatibleSave && EditorFeatures.SkillEdits, null, subject.IsTray);
            editor.EditCancelled += CloseLotTool;
            editor.EditsConfirmed += async () => await CommitLotTool(subject, editor.Changes,
                item => HouseholdEditorForm.IsSectionEdit(item, section), null);
            var backdrop = new Panel { BackColor = Color.FromArgb(237, 242, 239) };
            editor.TopLevel = false;
            editor.FormBorderStyle = FormBorderStyle.None;
            editor.MinimumSize = Size.Empty;
            Size desired = editor.Size;
            Action position = () => {
                int width = Math.Min(desired.Width, Math.Max(20, backdrop.Width - 36));
                int height = Math.Min(desired.Height, Math.Max(20, backdrop.Height - 36));
                editor.SetBounds((backdrop.Width - width) / 2, (backdrop.Height - height) / 2, width, height);
            };
            backdrop.Resize += (sender, args) => position();
            backdrop.Controls.Add(editor);
            PresentLotTool(backdrop);
            position();
            editor.Show();
        }

        private void PresentLotTool(Control panel)
        {
            CloseFamilyWorkspace(false);
            CloseLotTool();
            HideChromeTooltips();
            activeLotTool = panel;
            panel.Dock = DockStyle.Fill;
            stage.Controls.Add(panel);
            panel.BringToFront();
            lotCard.Enabled = false;
            lotCard.Hide();
        }

        private void CloseLotTool()
        {
            if (busy || activeLotTool == null) return;
            var previous = activeLotTool;
            activeLotTool = null;
            previous.Hide();
            stage.Controls.Remove(previous);
            previous.Dispose();
            RestoreLotCard();
            stage.Refresh();
        }

        private async Task CommitLotTool(LotToolSubject subject, IEnumerable<EditorSaveChange> localEdits,
            Predicate<EditorSaveChange> replacesLocal, EditorSaveChange[] socialEdits, EditorSaveChange[] genealogyEdits = null)
        {
            var panel = activeLotTool;
            if (busy || panel == null || !IsCurrentToolSubject(subject)) return;
            var newLocal = localEdits.ToArray();
            var pending = EditQueue();
            Predicate<EditorSaveChange> replace = item => (socialEdits != null && item.Social != null) ||
                (genealogyEdits != null && item.FamilyRelation != null) ||
                (!subject.IsTray && replacesLocal != null && item.HouseholdId == subject.Family.Id && replacesLocal(item));
            Placement revised = subject.IsTray && replacesLocal != null ? ApplyTrayHouseholdEdits(subject.Reservation,
                PendingToolEdits(subject).Where(item => !replacesLocal(item)).Concat(newLocal).ToList()) : null;
            var native = subject.IsTray ? new EditorSaveChange[0] : newLocal;
            try {
                EditorSaveChange[] validation;
                if (socialEdits != null || genealogyEdits != null) {
                    var placements = Queue().Select(item => revised != null && item == subject.Reservation ? revised : item);
                    var draft = pending.Where(item => !replace(item)).Concat(native)
                        .Concat(socialEdits ?? new EditorSaveChange[0]).Concat(genealogyEdits ?? new EditorSaveChange[0]);
                    validation = ResolveDraftChanges(tray, draft, placements).ToArray();
                }
                else validation = revised == null ? native : WithRequiredEvictions(new[] { TrayRequest(profile, revised, subject.Tray) });
                if (validation.Length > 0 && !await ValidateChanges(validation)) return;
            }
            catch (InvalidOperationException error) {
                SetNotice(error.Message);
                MessageBox.Show(this, error.Message, L("입주 예약 확인", "Check queued move-ins"));
                return;
            }
            if (!IsCurrentToolSubject(subject) || activeLotTool != panel) return;
            int index = revised == null ? -1 : Queue().IndexOf(subject.Reservation);
            if (revised != null && index < 0) return;
            var replacement = native.Concat(socialEdits ?? new EditorSaveChange[0])
                .Concat(genealogyEdits ?? new EditorSaveChange[0]);
            if ((revised == null || DraftRecoveryFile.SamePlacement(revised, subject.Reservation)) &&
                DraftRecoveryFile.SameEdits(pending.Where(item => replace(item)), replacement)) {
                CloseLotTool();
                return;
            }
            RememberDraftEdit(genealogyEdits != null ? L("혈연 편집", "Edit family links") :
                socialEdits != null ? L("관계·기억 편집", "Edit relationships and sentiments") : L("가구·심 편집", "Edit household or Sim"));
            if (revised != null) {
                Queue()[index] = revised;
            }
            pending.RemoveAll(replace);
            pending.AddRange(replacement);
            CloseLotTool();
            MarkDraftChanged();
            RefreshWorld();
            SetNotice(L("변경을 예약했습니다. 새 슬롯을 저장하면 반영됩니다.", "Edit queued. Save a new slot to apply it."));
        }

        private static Placement ApplyTrayHouseholdEdits(Placement original, List<EditorSaveChange> changes)
        {
            var edited = DraftRecoveryState.CopyPlacement(original);
            var name = changes.LastOrDefault(item => item.HouseholdName != null);
            var funds = changes.LastOrDefault(item => item.Funds.HasValue);
            var description = changes.LastOrDefault(item => item.Description != null);
            edited.DesiredName = name == null ? String.Empty : name.HouseholdName;
            edited.DesiredFunds = funds == null ? null : funds.Funds;
            edited.DesiredDescription = description == null ? null : description.Description;
            edited.MemberEdits = changes.Where(item => item.SimId.HasValue).ToArray();
            return edited;
        }

        private List<ResidentSimRow> ResidentRows(ExistingFamily family, bool isTray)
        {
            var rows = new List<ResidentSimRow>();
            foreach (var sim in family.Roster) {
                var row = new ResidentSimRow { Id = sim.Id, Name = sim.Name, FirstName = sim.FirstName,
                    LastName = sim.LastName, Age = sim.AgeFlags, SpouseId = sim.SignificantOtherId,
                    CanRename = isTray ? sim.Id != 0 && sim.SpeciesCode == 1 :
                        nameEditSnapshot == snapshot && editableSimNames.Contains(sim.Id) };
                foreach (var skill in sim.Skills) {
                    float maximum;
                    row.Skills.Add(new ResidentSkillRow { Id = skill.TuningId, Name = EditorLabels.Skill(skill.TuningId), Experience = skill.RawValue,
                        Maximum = EditorSaveWriter.TryGetSkillLimit(skill.TuningId, out maximum) ? (float?)maximum : null });
                }
                AddResidentRelation(row, family, sim.SignificantOtherId, 9, L("배우자 / 연인", "Spouse / partner"));
                AddResidentRelation(row, family, sim.FianceId, 10, L("약혼", "Engaged"));
                foreach (var relation in sim.FamilyRelations)
                    if (relation.TargetSimId != sim.SignificantOtherId && relation.TargetSimId != sim.FianceId)
                        AddResidentRelation(row, family, relation.TargetSimId, relation.TypeCode, EditorLabels.Relation(relation.TypeCode));
                foreach (var child in DirectHouseholdChildren(family.Roster, sim.Id))
                    AddResidentRelation(row, family, child.Id, null, L("자녀", "Child"));
                rows.Add(row);
            }
            return rows;
        }

        private static IEnumerable<SavedSim> DirectHouseholdChildren(IEnumerable<SavedSim> roster, ulong parent)
        {
            return roster.Where(sim => sim.Id != 0 && sim.Id != parent && sim.FamilyRelations.Any(relation =>
                relation.TargetSimId == parent && (relation.TypeCode == 0 || relation.TypeCode == 1 || relation.TypeCode == 7)));
        }

        private void AddResidentRelation(ResidentSimRow row, ExistingFamily household, ulong id, ulong? type, string label)
        {
            if (id == 0) return;
            var target = household.Roster.Find(sim => sim.Id == id) ?? (household.Id == 0 ? null : snapshot.FindSim(id));
            row.Relations.Add(new ResidentRelationRow { TargetId = id, Type = type, Label = label,
                Name = target == null ? L("심 ", "Sim ") + id.ToString("X16") : target.Name });
        }
    }
}
