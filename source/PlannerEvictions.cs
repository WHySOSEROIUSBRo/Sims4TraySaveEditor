using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private EditorSaveChange QueuedEviction(ulong zone)
        {
            return EditQueue().FirstOrDefault(item => item.EvictZoneId == zone);
        }

        private bool CanReceiveFamily(LotEntry lot)
        {
            return PlacementRules.CanAssign(lot) || (PlacementRules.CanAssignAfterEviction(lot) && QueuedEviction(lot.ZoneId) != null);
        }

        private bool CanKickResident(LotEntry lot, ExistingFamily resident)
        {
            return CompatibleSave && resident != null && resident.RosterVerified && resident.Members > 0 &&
                PlacementRules.CanAssignAfterEviction(lot) && lot.OccupantId == resident.Id && resident.HomeZone == lot.ZoneId;
        }

        private EditorSaveChange[] WithRequiredEvictions(IEnumerable<EditorSaveChange> arrivals)
        {
            var requests = arrivals.ToArray();
            var zones = new HashSet<ulong>(requests.Where(item => item.ZoneId.HasValue).Select(item => item.ZoneId.Value));
            return EditQueue().Where(item => item.EvictZoneId.HasValue && zones.Contains(item.EvictZoneId.Value)).Concat(requests).ToArray();
        }

        private int RemoveArrivalReservations(ISet<ulong> zones)
        {
            int trayCount = ((List<Placement>)Queue()).RemoveAll(item => zones == null || zones.Contains(item.ZoneId));
            return trayCount + EditQueue().RemoveAll(item => item.ZoneId.HasValue && (zones == null || zones.Contains(item.ZoneId.Value)));
        }

        private async Task ToggleResidentEviction()
        {
            var lot = selectedLot;
            var resident = Resident();
            if (busy || !CanKickResident(lot, resident)) return;
            var previous = QueuedEviction(lot.ZoneId);
            string title = L("가구 퇴거", "Move household out");
            if (previous != null) {
                if (Reserved(lot.ZoneId) && MessageBox.Show(this,
                    L("이 가구의 퇴거를 취소하면 같은 부지에 잡힌 새 가구의 입주 예약도 취소됩니다. 진행할까요?",
                      "Cancelling this move-out also cancels the incoming household’s reservation for this lot. Continue?"),
                    title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                RememberDraftEdit(L("퇴거 예약 취소", "Cancel move-out"));
                EditQueue().Remove(previous);
                RemoveArrivalReservations(new HashSet<ulong> { lot.ZoneId });
                RefreshEvictionViews(L("퇴거 예약을 취소했습니다.", "Cancelled the move-out."));
                return;
            }
            string question = LF("{0} 가구를 {1}에서 내보낼까요? 가구와 심은 미입주 상태로 남습니다. 새 슬롯을 저장할 때 반영됩니다.",
                "Move {0} out of {1}? The household and its Sims will remain unhoused. This applies when you save a new slot.",
                resident.Name, EditorLocale.Lot(lot));
            if (MessageBox.Show(this, question, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var request = new EditorSaveChange { HouseholdId = resident.Id, EvictZoneId = lot.ZoneId };
            if (!await ValidateChanges(new[] { request }) || IsDisposed || selectedLot != lot) return;
            RememberDraftEdit(L("가구 퇴거", "Move household out"));
            EditQueue().Add(request);
            RefreshEvictionViews(LF("{0} 가구 퇴거를 예약했습니다. 이 부지에 새로 입주할 가족을 고를 수 있습니다.",
                "Queued a move-out for {0}. You can now select an incoming household for this lot.", resident.Name));
        }

        private void RefreshEvictionViews(string noticeText)
        {
            int removed = RemoveUnplacedSocialEdits();
            MarkDraftChanged();
            RefreshWorld();
            if (familyWorkspace != null && familyWorkspace.Visible && selectedLot != null) OpenFamilyWorkspace(workspaceFamilyKey);
            SetNotice(noticeText + SocialRemovalNotice(removed));
        }

        private void CancelAllReservations()
        {
            if (busy || snapshot == null) return;
            int arriving = Queue().Count + EditQueue().Count(item => item.ZoneId.HasValue);
            int leaving = EditQueue().Count(item => item.EvictZoneId.HasValue);
            if (arriving + leaving == 0) return;
            string text = LF("이 세이브의 모든 월드에서 입주 {0}건과 퇴거 {1}건의 예약을 취소할까요? 가구 정보 편집은 남습니다.",
                "Cancel {0} move-in and {1} move-out reservations across all worlds in this save? Household edits will be kept.", arriving, leaving);
            if (MessageBox.Show(this, text, L("모든 예약 취소", "Cancel all reservations"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            RememberDraftEdit(L("모든 예약 취소", "Cancel all reservations"));
            RemoveArrivalReservations(null);
            EditQueue().RemoveAll(item => item.EvictZoneId.HasValue);
            RefreshEvictionViews(L("모든 월드의 입주·퇴거 예약을 취소했습니다.", "Cancelled all move-in and move-out reservations."));
        }

        private async Task ClearResidentialLots(bool allWorlds)
        {
            if (busy || !CompatibleSave) return;
            var source = snapshot;
            string scopeName = allWorlds ? L("모든 월드", "All worlds") : EditorLocale.World(CurrentWorld);
            var lots = (allWorlds ? source.Lots : CurrentLots()).ToList();
            var zones = new HashSet<ulong>(lots.Select(lot => lot.ZoneId));
            int arrivals = Queue().Count(item => zones.Contains(item.ZoneId)) +
                EditQueue().Count(item => item.ZoneId.HasValue && zones.Contains(item.ZoneId.Value));
            var queued = new HashSet<ulong>(EditQueue().Where(item => item.EvictZoneId.HasValue).Select(item => item.EvictZoneId.Value));
            var occupied = lots.Where(lot => lot.Status == "occupied" && !queued.Contains(lot.ZoneId)).ToList();
            HashSet<ulong> eligible;
            SetBusy(true, L("퇴거를 예약할 수 있는 주거 부지를 확인하는 중입니다.", "Checking which residential lots can be cleared."));
            try { eligible = await Task.Run(() => EditorSaveWriter.FindEvictableZones(source.Path, source.Fingerprint)); }
            catch (Exception error) {
                if (!IsDisposed) MessageBox.Show(this, error.Message, L("부지 비우기", "Clear lots"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { if (!IsDisposed) SetBusy(false, null); }
            if (IsDisposed || snapshot != source) return;
            var exiting = occupied.Where(lot => eligible.Contains(lot.ZoneId)).Select(lot => new EditorSaveChange {
                HouseholdId = lot.OccupantId, EvictZoneId = lot.ZoneId }).ToArray();
            int skipped = occupied.Count - exiting.Length;
            string summary = LF("{0}\n\n입주 예약 취소 {1}건 · 새 퇴거 예약 {2}가구 · 제외 {3}가구\n\n가구와 심은 미입주 상태로 남습니다. 새 슬롯을 저장할 때 반영됩니다.",
                "{0}\n\nCancel {1} move-ins · Queue {2} move-outs · Skip {3} households\n\nHouseholds and Sims remain unhoused. This applies when you save a new slot.",
                scopeName, arrivals, exiting.Length, skipped);
            if (skipped > 0) summary += "\n" + L("플레이 중인 가구나 안전하게 분리할 수 없는 부지는 제외합니다.",
                "The active household and lots with unsupported occupancy records are skipped.");
            if (arrivals == 0 && exiting.Length == 0) { SetNotice(summary.Replace("\n", " ").Trim()); return; }
            if (MessageBox.Show(this, summary, L("부지 비우기", "Clear lots"), MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (exiting.Length > 0 && !await ValidateChanges(exiting)) return;
            if (IsDisposed || snapshot != source) return;
            RememberDraftEdit(L("주거 부지 비우기", "Clear residential lots"));
            RemoveArrivalReservations(zones);
            EditQueue().AddRange(exiting);
            RefreshEvictionViews(LF("{0} · 입주 예약 {1}건 취소, 퇴거 {2}가구 예약, {3}가구 제외",
                "{0} · {1} move-ins cancelled, {2} move-outs queued, {3} households skipped", scopeName, arrivals, exiting.Length, skipped));
        }
    }
}
