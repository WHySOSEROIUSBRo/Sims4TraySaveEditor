using System;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private void FillSimSkillsCareers(SimSkillsEntry entry, SimStateSnapshot saved, SimStateChange pending, bool catalogReady)
        {
            var view = entry.View;
            bool fromTray = entry.Addition != null || entry.Sim.HouseholdId == 0;
            view.CareerDataLoaded = fromTray || saved != null;
            if (saved != null) {
                view.CareerAdditionBlockedReason = saved.CareerAdditionBlockedReason;
                foreach (var source in saved.Careers) {
                    CareerChoice known;
                    bool hasLabel = CareerCatalog.TryGet(source.CareerId, source.TrackId, source.Level, out known);
                    view.Careers.Add(new SimSkillsCareer {
                        CareerId = source.CareerId, OriginalTrackId = source.TrackId, TrackId = source.TrackId,
                        OriginalLevel = source.Level, Level = source.Level, IsOccupation = source.IsOccupation,
                        CanEdit = catalogReady && source.CanEdit && !TraitCatalog.HasCareerOverride(source.CareerId, source.TrackId,
                            hasLabel ? known.LevelId : 0),
                        BlockReason = !source.CanEdit ? saved.CareerAdditionBlockedReason ??
                            L("현재 저장된 직업 정보가 유지됩니다.", "This saved career is preserved.") : null,
                        OriginalName = hasLabel ? L(known.KoreanCareer, known.EnglishCareer) :
                            LF("직업 ID {0}", "Career ID {0}", source.CareerId)
                    });
                }
            }
            if (pending != null && pending.Careers != null) {
                foreach (var change in pending.Careers) {
                    var row = view.Careers.FirstOrDefault(item => item.CareerId == change.CareerId);
                    if (row == null) {
                        row = new SimSkillsCareer { CareerId = change.CareerId, CanEdit = catalogReady, IsOccupation = true };
                        view.Careers.Add(row);
                    }
                    row.TrackId = change.TrackId;
                    row.Level = change.Remove ? (int?)null : change.Level;
                }
            }
            ulong? previousAge = null;
            view.RefreshCareerOptions = () => {
                var stage = view.State.FirstOrDefault(field => field.Key == LifeStageKey);
                ulong age = stage == null ? entry.Sim.AgeFlags.GetValueOrDefault() : (ulong)stage.Value.GetValueOrDefault();
                bool human = CompatibleSave && !entry.Sim.IsDeceased && (entry.Sim.SpeciesCode ?? 1) == 1;
                view.CareerChoices = human && catalogReady && view.CareerDataLoaded
                    ? CareerCatalog.Choices(age).Where(choice => choice.CanEdit && choice.IsOccupation &&
                        CareerCatalog.IsInstalled(choice) && !TraitCatalog.HasCareerOverride(choice.CareerId, choice.TrackId, choice.LevelId)).ToArray() : new CareerChoice[0];
                // An edited occupation that cannot exist in the selected age group reverts to its
                // original state, allowing the existing life-stage writer to handle native job transitions.
                if (previousAge.HasValue && previousAge.Value != age && catalogReady) {
                    foreach (var job in view.Careers.Where(item => item.Changed && item.Level.HasValue).ToArray()) {
                        if (view.CareerChoices.Any(choice => choice.CareerId == job.CareerId && choice.TrackId == job.TrackId &&
                                choice.UserLevel == job.Level)) continue;
                        job.TrackId = job.OriginalTrackId;
                        job.Level = job.OriginalLevel;
                    }
                }
                previousAge = age;
            };
            if (!catalogReady)
                view.CareerAdditionBlockedReason = L("직업 튜닝과 모드 정보를 확인하지 못했습니다.", "Career tuning and mod overrides could not be checked.");
            else if (!view.CareerDataLoaded)
                view.CareerAdditionBlockedReason = L("현재 저장된 직업을 읽지 못했습니다.", "The saved career state could not be read.");
            else if (view.Careers.Any(job => job.IsOccupation && job.Level.HasValue && !job.CanEdit) &&
                String.IsNullOrWhiteSpace(view.CareerAdditionBlockedReason))
                view.CareerAdditionBlockedReason = L("현재 직업의 보존이 필요한 기록이 있어 다른 직업을 추가할 수 없습니다.",
                    "The current job has records that prevent adding another career.");
            view.RefreshCareerOptions();
        }

        private static SimCareerChange[] SimSkillsCareerEdits(SimSkillsMember view, SimCareerChange[] previous)
        {
            if (!view.CareerDataLoaded) return previous ?? new SimCareerChange[0];
            return view.Careers.Where(job => job.Changed).Select(job => new SimCareerChange {
                CareerId = job.CareerId,
                TrackId = job.Level.HasValue ? job.TrackId : job.OriginalTrackId,
                Level = job.Level ?? job.OriginalLevel.GetValueOrDefault(),
                Remove = !job.Level.HasValue
            }).ToArray();
        }
    }
}
