using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private static PlayStartChange LotPlayStart(LotEntry lot, ProjectedOccupancy occupant)
        {
            if (occupant.Tray != null)
                return new PlayStartChange {
                    ZoneId = lot.ZoneId, TrayFile = occupant.Reservation.TrayFile, TraySha256 = occupant.Reservation.TrayDigest
                };
            return occupant.Household == null ? null : new PlayStartChange {
                ZoneId = lot.ZoneId, HouseholdId = occupant.Household.Id
            };
        }

        private PlayStartChange ResolvePlayStart(IList<EditorSaveChange> draft, IEnumerable<Placement> reservations)
        {
            var choice = draft.Select(edit => edit.PlayStart).SingleOrDefault(item => item != null);
            if (choice == null || snapshot == null) return null;
            if (choice.Clear) return choice;
            if (choice.TrayFile != null)
                return reservations.Any(item => choice.MatchesTray(item.ZoneId, item.TrayFile, item.TrayDigest)) ? choice : null;

            var move = draft.FirstOrDefault(edit => edit.HouseholdId == choice.HouseholdId && edit.ZoneId.HasValue);
            if (move != null) return new PlayStartChange { HouseholdId = choice.HouseholdId, ZoneId = move.ZoneId.Value };
            if (draft.Any(edit => edit.HouseholdId == choice.HouseholdId && edit.EvictZoneId.HasValue)) return null;
            var family = snapshot.FindFamily(choice.HouseholdId);
            return family != null && family.HomeZone != 0 && snapshot.FindResident(family.HomeZone) == family &&
                !reservations.Any(item => item.ZoneId == family.HomeZone) ?
                new PlayStartChange { HouseholdId = family.Id, ZoneId = family.HomeZone } : null;
        }

        private bool IsPlayStartSelected(PlayStartChange lot)
        {
            if (lot == null || snapshot == null) return false;
            var current = ResolvePlayStart(EditQueue(), Queue());
            if (current == null) return lot.HouseholdId != 0 && snapshot.ActiveHouseholdId == lot.HouseholdId;
            return !current.Clear && lot.ZoneId == current.ZoneId && lot.HouseholdId == current.HouseholdId &&
                SameFile(lot.TrayFile, current.TrayFile) && SameFile(lot.TraySha256, current.TraySha256);
        }

        private void RefreshPlaySelection(LotEntry lot, ProjectedOccupancy occupant)
        {
            var target = LotPlayStart(lot, occupant);
            lotCard.SetPlaySelection(target != null, target != null && !busy && CompatibleSave, IsPlayStartSelected(target));
        }

        private async Task TogglePlayHousehold()
        {
            if (busy || !CompatibleSave || selectedLot == null || activeLotTool != null || familyWorkspace.Visible) return;
            var source = snapshot;
            var lot = selectedLot;
            var occupant = ProjectOccupancy(lot);
            var target = LotPlayStart(lot, occupant);
            if (target == null) return;

            bool clear = IsPlayStartSelected(target);
            var draft = EditQueue().Where(edit => edit.PlayStart == null).ToList();
            if (clear)
                draft.Add(new EditorSaveChange { PlayStart = new PlayStartChange { Clear = true } });
            else if (target.HouseholdId == 0 || target.HouseholdId != source.ActiveHouseholdId)
                draft.Add(new EditorSaveChange { PlayStart = target });
            if (!clear && !await ValidateWorkspaceDraft(draft)) return;
            if (IsDisposed || snapshot != source || selectedLot != lot) return;

            RememberDraftEdit(clear ? L("시작 가구 지정 해제", "Clear starting household") : L("시작 가구 선택", "Choose starting household"));
            var changes = EditQueue();
            changes.Clear();
            changes.AddRange(draft);
            MarkDraftChanged();
            RefreshWorld();
            SetNotice(clear ? L("시작 가구 지정을 해제했습니다.", "Cleared the starting household.") :
                LF("시작 가구 · {0}", "Starting household · {0}", occupant.Name));
        }
    }
}
