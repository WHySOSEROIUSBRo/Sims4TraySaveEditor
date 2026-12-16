using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private ulong? PendingTrayFunds(TrayFamily family)
        {
            if (family == null) return null;
            string path = Path.Combine(profile, "Tray", family.FileName);
            var edit = EditQueue().FirstOrDefault(item => item.IsUnplacedTrayFunds &&
                SameFile(item.TrayPath, path) && SameFile(item.TrayExpectedSha256, family.Digest));
            return edit == null ? null : edit.Funds;
        }

        private void ClearPendingTrayFunds(TrayFamily family)
        {
            string path = Path.Combine(profile, "Tray", family.FileName);
            EditQueue().RemoveAll(item => item.IsUnplacedTrayFunds && SameFile(item.TrayPath, path));
        }

        private bool CanEditWorkspaceFunds(ExistingFamily resident, TrayFamily family, Placement placement)
        {
            if (!CompatibleSave) return false;
            if (resident != null) return resident.RosterVerified;
            return QuickPlacement.CanSelectFamily(family) &&
                (placement == null || (selectedLot != null && placement.ZoneId == selectedLot.ZoneId && TraySource(placement) == family));
        }

        private async Task OpenWorkspaceFunds()
        {
            if (busy || !familyWorkspace.Visible || familyWorkspace.InlineGenealogyVisible) return;
            var source = snapshot;
            var lot = selectedLot;
            string key = workspaceFamilyKey;
            var resident = WorkspaceResident(key);
            var family = WorkspaceTray(key);
            var placement = family == null ? null : Queue().FirstOrDefault(item => SameFile(item.TrayFile, family.FileName));
            if (!CanEditWorkspaceFunds(resident, family, placement)) return;

            ulong? original = resident == null ? family.Funds : resident.Funds;
            ulong? edited = resident != null ? ScheduledFunds(resident) : placement == null ? PendingTrayFunds(family) : placement.DesiredFunds;
            ulong? requested;
            string name = resident != null ? ScheduledHouseholdName(resident) : placement == null ? family.Name : placement.DisplayName;
            using (var dialog = new WorkspaceFundsDialog(name, original, edited)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                requested = dialog.Requested;
            }
            if (requested == original) requested = null;
            if (requested == edited || !WorkspaceStillOpen(source, key) || selectedLot != lot) return;

            var edits = EditQueue();
            if (resident != null) {
                Predicate<EditorSaveChange> oldFunds = item => item.HouseholdId == resident.Id &&
                    item.Funds.HasValue && !item.ZoneId.HasValue && !item.EvictZoneId.HasValue;
                var revised = edits.Where(item => oldFunds(item) && (item.HouseholdName != null || item.Description != null))
                    .Select(DraftRecoveryState.CopyChange).ToList();
                foreach (var change in revised) change.Funds = null;
                if (requested.HasValue) revised.Add(new EditorSaveChange { HouseholdId = resident.Id, Funds = requested });
                if (!await ValidateWorkspaceDraft(edits.Where(item => !oldFunds(item)).Concat(revised)) ||
                    !WorkspaceStillOpen(source, key) || selectedLot != lot) return;
                RememberDraftEdit(L("가구 자금 수정", "Edit household funds"));
                edits.RemoveAll(oldFunds);
                edits.AddRange(revised);
            }
            else if (placement != null) {
                var revised = DraftRecoveryState.CopyPlacement(placement);
                revised.DesiredFunds = requested;
                if (!await ValidateWorkspaceDraft(edits, Queue().Select(item => item == placement ? revised : item)) ||
                    !WorkspaceStillOpen(source, key) || selectedLot != lot) return;
                int index = Queue().IndexOf(placement);
                if (index < 0) return;
                RememberDraftEdit(L("가구 자금 수정", "Edit household funds"));
                Queue()[index] = revised;
            }
            else {
                RememberDraftEdit(L("가구 자금 수정", "Edit household funds"));
                ClearPendingTrayFunds(family);
                if (requested.HasValue) edits.Add(new EditorSaveChange { Funds = requested,
                    TrayPath = Path.Combine(profile, "Tray", family.FileName), TrayExpectedSha256 = family.Digest });
            }
            MarkDraftChanged();
            RefreshWorld();
            familyWorkspace.SetDetail(BuildWorkspaceDetail(key));
            SetNotice(!requested.HasValue ? L("가구 자금을 원래 값으로 되돌렸습니다.", "Restored the household’s original funds.") :
                resident == null && placement == null ? L("입주 예약 시 수정한 자금이 적용됩니다.", "The edited funds will be used when this household moves in.") :
                L("가구 자금 변경을 적용했습니다. 새 슬롯을 저장하면 반영됩니다.", "Household funds updated. Save a new slot to finalize."));
        }
    }

    internal sealed class WorkspaceFundsDialog : PlacementDialog
    {
        private readonly TextBox amount;
        private readonly Label status;
        internal ulong? Requested { get; private set; }

        internal WorkspaceFundsDialog(string household, ulong? original, ulong? edited)
            : base(EditorLocale.Text("가구 자금 수정", "Edit household funds"), 478, 242)
        {
            var content = LayoutRows(33, 29, 32, 0, 44);
            content.Controls.Add(Caption(household, true), 0, 0);
            string baseline = original.HasValue
                ? EditorLocale.Format("원래 자금 §{0:N0}", "Original funds §{0:N0}", original.Value)
                : EditorLocale.Text("원래 자금 미확인", "Original funds unknown");
            content.Controls.Add(Caption(baseline), 0, 1);
            ulong? effective = edited ?? original;
            amount = new TextBox { Dock = DockStyle.Fill, MaxLength = 26, Margin = new Padding(0, 3, 0, 2),
                Text = effective.HasValue ? effective.Value.ToString(CultureInfo.InvariantCulture) : String.Empty,
                AccessibleName = EditorLocale.Text("가구 자금", "Household funds") };
            content.Controls.Add(amount, 0, 2);
            status = Caption(String.Empty);
            content.Controls.Add(status, 0, 3);
            var apply = ActionButton(EditorLocale.Text("적용", "Apply"), 83, true);
            var cancel = ActionButton(EditorLocale.Text("취소", "Cancel"), 79);
            cancel.DialogResult = DialogResult.Cancel;
            var reset = ActionButton(EditorLocale.Text("원래 자금", "Restore original"), 132);
            reset.Visible = edited.HasValue;
            reset.Click += (sender, args) => { Requested = null; DialogResult = DialogResult.OK; };
            apply.Click += (sender, args) => ApplyAmount();
            content.Controls.Add(Footer(apply, cancel, reset), 0, 4);
            AcceptButton = apply;
            CancelButton = cancel;
            Shown += (sender, args) => { amount.Focus(); amount.SelectAll(); };
        }

        private void ApplyAmount()
        {
            ulong value;
            if (!UInt64.TryParse(amount.Text.Trim(), NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value))
            {
                status.Text = EditorLocale.Text("0 이상의 정수를 입력하세요.", "Enter a nonnegative whole number.");
                amount.Focus();
                return;
            }
            Requested = value;
            DialogResult = DialogResult.OK;
        }
    }
}
