using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private const string ElapsedDaysKey = "age-days", SavedMoodKey = "saved-mood", MoodPresetKey = "mood-preset";
        private const string LifeStageKey = "life-stage", OccultKey = "occult";
        private const string MotiveKeyPrefix = "motive-";
        private SaveSnapshot simStatesSource;
        private Dictionary<ulong, SimStateSnapshot> simStates = new Dictionary<ulong, SimStateSnapshot>();

        private async Task FillSimSkillsState(LotToolSubject subject, List<SimSkillsEntry> entries)
        {
            if (!subject.IsTray && simStatesSource != subject.Save) {
                SetBusy(true, L("심 상태를 읽는 중입니다.", "Reading Sim state."));
                try {
                    var states = await Task.Run(() => EditorSaveWriter.ReadSimStates(subject.Save.Path, subject.Save.Fingerprint));
                    if (snapshot != subject.Save) return;
                    simStates = states;
                    simStatesSource = subject.Save;
                }
                catch (Exception) {
                    simStates = new Dictionary<ulong, SimStateSnapshot>();
                }
                finally { if (!IsDisposed) SetBusy(false, null); }
            }
            if (!IsCurrentToolSubject(subject)) return;
            Task traitLabels = EditorLabels.PrepareTraits(profile);
            bool traitsReady = true;
            if (traitLabels.Status != TaskStatus.RanToCompletion) {
                SetBusy(true, L("특성 이름과 모드 설정을 확인하는 중입니다.", "Checking trait names and mod overrides."));
                try { await traitLabels; }
                catch (Exception) { traitsReady = false; }
                finally { if (!IsDisposed) SetBusy(false, null); }
                if (!IsCurrentToolSubject(subject)) return;
            }
            var queued = EditQueue().Where(edit => edit.SimState != null).ToDictionary(
                edit => SocialPairs.SimKey(edit.SimState.Sim), edit => edit.SimState, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries) {
                SimStateSnapshot known = null;
                if (!subject.IsTray && entry.Addition == null && simStatesSource == subject.Save) simStates.TryGetValue(entry.Sim.Id, out known);
                SimStateChange pending;
                queued.TryGetValue(SocialPairs.SimKey(entry.Reference(subject.Tray)), out pending);
                FillStateFields(entry, known, pending);
                FillSimSkillsTraits(entry, pending, traitsReady);
            }
        }

        private void FillStateFields(SimSkillsEntry entry, SimStateSnapshot saved, SimStateChange pending)
        {
            string aging = L("생애 단계", "Life stage");
            string play = L("플레이 상태", "Gameplay state");
            string motives = L("욕구", "Needs");
            decimal? originalDays = StateNumber(saved == null ? entry.Sim.TrayElapsedDays : saved.ElapsedDays);
            bool trayMember = entry.Addition != null || entry.Sim.HouseholdId == 0;
            bool editHuman = CompatibleSave && !entry.Sim.IsDeceased && (entry.Sim.SpeciesCode ?? 0) <= 1;
            bool setInitialMotives = trayMember && editHuman && SimStateCatalog.CanSetTrayInitialMotives(entry.Sim);
            ulong baseAge = entry.Sim.AgeFlags.GetValueOrDefault(), shownAge = pending != null && pending.AgeStage.HasValue ?
                pending.AgeStage.Value : baseAge;
            var stage = new SimSkillsStateField {
                Key = LifeStageKey, Group = aging, Label = L("나이", "Age"), Original = baseAge, Value = shownAge,
                DisplayValue = AgeName(baseAge),
                BlockReason = L("나이 변경은 청소년 이상 인간형 심에서 지원합니다.",
                    "Life-stage changes are available for human-bodied Sims who are teens or older.")
            };
            foreach (var option in SimLifeStageCatalog.Options) {
                string reason = SimLifeStageCatalog.Check(entry.Sim, option.Id);
                if (reason == null && option.Id == SimLifeStageCatalog.Teen && baseAge != option.Id && saved != null)
                    reason = SimLifeStageCatalog.TeenCareerProblem(saved.TeenCareerCompatibility);
                stage.Options.Add(new SimSkillsStateOption { Value = option.Id, Label = L(option.Korean, option.English),
                    BlockReason = reason });
            }
            stage.CanEdit = CompatibleSave && (shownAge != baseAge ||
                stage.Options.Any(option => option.Value != baseAge && option.BlockReason == null));
            var occult = new SimSkillsStateField {
                Key = OccultKey, Group = aging, Label = L("종족·오컬트", "Species and occult"),
                Original = SimOccultCatalog.SelectedType(entry.Sim),
                DisplayValue = entry.View.Species
            };
            occult.Value = pending != null && pending.OccultType.HasValue ? (decimal?)pending.OccultType.Value : occult.Original;
            FillOccultChoices(entry, occult, shownAge);
            var elapsed = new SimSkillsStateField {
                Key = ElapsedDaysKey, Group = aging, Label = trayMember ?
                    L("입주 시 경과 일수", "Elapsed days at move-in") : L("현재 단계 경과 일수", "Days elapsed in this life stage"),
                Minimum = 0, Increment = 0.25m
            };
            var rememberedDays = new Dictionary<ulong, decimal?>();
            Func<ulong, decimal?> startingDays = age => age != baseAge ? 0m : trayMember ? null : originalDays;
            Action<ulong> updateDays = age => {
                decimal? upper = StateNumber(age != baseAge || (saved == null && trayMember) ?
                    SimStateCatalog.MaxAgeDays(age) : saved == null ? null : saved.MaxElapsedDays);
                decimal? edited;
                elapsed.Original = startingDays(age);
                elapsed.Value = rememberedDays.TryGetValue(age, out edited) ? edited : elapsed.Original;
                elapsed.Maximum = upper ?? 0;
                elapsed.CanEdit = editHuman && upper.HasValue &&
                    (!elapsed.Value.HasValue || (elapsed.Value >= 0 && elapsed.Value <= upper));
                elapsed.DisplayValue = elapsed.Value.HasValue ? LF("{0:0.##}일", "{0:0.##} days", elapsed.Value.Value) :
                    L("저장된 일수 없음", "No saved age progress");
            };
            if (pending != null && pending.ElapsedDays.HasValue) rememberedDays[shownAge] = StateNumber(pending.ElapsedDays);
            updateDays(shownAge);
            entry.View.State.AddRange(new[] { stage, occult, elapsed });
            entry.View.StateChanged = changed => {
                if (changed != stage || !stage.Value.HasValue) return false;
                rememberedDays[shownAge] = elapsed.Value;
                shownAge = (ulong)stage.Value.Value;
                updateDays(shownAge);
                FillOccultChoices(entry, occult, shownAge);
                if (entry.View.RefreshTraitOptions != null) entry.View.RefreshTraitOptions();
                return true;
            };
            string mood = saved == null || !saved.MoodId.HasValue ? null : SimStateCatalog.MoodName(saved.MoodId.Value);
            entry.View.State.Add(new SimSkillsStateField {
                Key = SavedMoodKey, Group = play, Label = L("마지막 저장 감정", "Last saved mood"),
                DisplayValue = mood ?? L("확인 안 됨", "Unknown")
            });
            if (saved != null && saved.EditorMoodlets.Count != 0)
                entry.View.State.Add(new SimSkillsStateField {
                    Key = "saved-moodlets", Group = play, Label = L("저장된 임시 무드렛", "Saved temporary moodlets"),
                    DisplayValue = String.Join(" · ", saved.EditorMoodlets.OrderByDescending(item => item.Value)
                        .Select(item => LF("{0} {1:0.#}분", "{0} {1:0.#} min", SimStateCatalog.MoodName(item.Key), item.Value)))
                });
            var moodField = new SimSkillsStateField {
                Key = MoodPresetKey, Group = play, Label = L("임시 감정 (2시간)", "Moodlet (2 Sim hours)"),
                Original = 0, Value = pending == null ? 0 : pending.MoodPresetId.GetValueOrDefault(),
                CanEdit = editHuman && (saved != null || trayMember),
                DisplayValue = L("무드렛 적용 미지원", "Moodlets unavailable")
            };
            moodField.Options.Add(new SimSkillsStateOption { Value = 0, Label = L("선택 없음", "No moodlet") });
            foreach (var option in SimStateCatalog.Moods)
                moodField.Options.Add(new SimSkillsStateOption { Value = option.Id, Label = L(option.Korean, option.English) });
            entry.View.State.Add(moodField);

            foreach (var motive in SimStateCatalog.Motives) {
                float value;
                decimal? before = saved != null && saved.Motives.TryGetValue(motive.Id, out value) ? StateNumber(value) : null;
                var staged = pending == null || pending.Motives == null ? null : pending.Motives.FirstOrDefault(item => item.Id == motive.Id);
                entry.View.State.Add(new SimSkillsStateField {
                    Key = MotiveKeyPrefix + motive.Id.ToString(CultureInfo.InvariantCulture), Group = motives,
                    IsMotive = true,
                    Label = L(motive.Korean, motive.English), Original = before,
                    Value = staged == null ? before : StateNumber(staged.Value),
                    Minimum = -100, Maximum = 100, Increment = 1,
                    CanEdit = setInitialMotives || (editHuman && before.HasValue && before >= -100 && before <= 100),
                    DisplayValue = before.HasValue ? before.Value.ToString("0.##", CultureInfo.CurrentCulture) : L("저장값 없음", "No saved value")
                });
            }
        }

        private void FillOccultChoices(SimSkillsEntry entry, SimSkillsStateField field, ulong age)
        {
            field.Options.Clear();
            foreach (var option in SimOccultCatalog.Choices(entry.Sim, age))
                field.Options.Add(new SimSkillsStateOption { Value = option.Id, Label = L(option.Korean, option.English) });
            if (field.Value != field.Original && !field.Options.Any(option => option.Value == field.Original)) {
                field.Options.Add(new SimSkillsStateOption { Value = field.Original.GetValueOrDefault(), Label = entry.View.Species });
                field.Options.Add(new SimSkillsStateOption { Value = field.Value.GetValueOrDefault(),
                    Label = L("전환 예정", "Pending change"),
                    BlockReason = L("현재는 이 전환을 적용할 수 없습니다.", "This transition is currently unavailable.") });
            }
            field.CanEdit = CompatibleSave && field.Options.Count > 1;
            field.BlockReason = L("현재 저장된 종족과 오컬트 상태를 유지합니다. 전환 항목은 설치 팩과 저장된 외형에 따라 표시됩니다.",
                "The current species and occult state are preserved. Choices depend on installed packs and stored forms.");
        }

        private static decimal? StateNumber(float? value)
        {
            return value.HasValue && !Single.IsNaN(value.Value) && !Single.IsInfinity(value.Value) &&
                Math.Abs(value.Value) < (float)Decimal.MaxValue ? (decimal?)value.Value : null;
        }

        private static void UpdateSimSkillsStateDraft(LotToolSubject subject, IEnumerable<SimSkillsEntry> members,
            List<EditorSaveChange> draft)
        {
            foreach (var entry in members) {
                var target = entry.Reference(subject.Tray);
                var edit = draft.FirstOrDefault(item => item.SimState != null && SocialPairs.IsSameSim(item.SimState.Sim, target));
                var stage = entry.View.State.FirstOrDefault(field => field.Key == LifeStageKey && field.CanEdit);
                var occult = entry.View.State.FirstOrDefault(field => field.Key == OccultKey && field.CanEdit);
                var elapsed = entry.View.State.FirstOrDefault(field => field.Key == ElapsedDaysKey && field.CanEdit);
                var mood = entry.View.State.FirstOrDefault(field => field.Key == MoodPresetKey && field.CanEdit);
                var updated = new SimStateChange { Sim = target,
                    AgeStage = edit == null ? null : edit.SimState.AgeStage,
                    OccultType = edit == null ? null : edit.SimState.OccultType,
                    ElapsedDays = edit == null ? null : edit.SimState.ElapsedDays, MoodPresetId = edit == null ? null : edit.SimState.MoodPresetId };
                if (stage != null) updated.AgeStage = stage.Value != stage.Original ? (ulong?)stage.Value : null;
                if (occult != null) updated.OccultType = occult.Value != occult.Original ? (ulong?)occult.Value : null;
                if (elapsed != null) updated.ElapsedDays = elapsed.Value != elapsed.Original ? (float?)elapsed.Value : null;
                if (mood != null) updated.MoodPresetId = mood.Value.HasValue && mood.Value.Value != 0 ? (ulong?)mood.Value.Value : null;
                var motives = (edit == null ? null : edit.SimState.Motives) ?? new SimMotiveChange[0];
                var byId = motives.ToDictionary(item => item.Id);
                foreach (var field in entry.View.State.Where(item => item.CanEdit && item.Key.StartsWith(MotiveKeyPrefix, StringComparison.Ordinal))) {
                    ulong id = UInt64.Parse(field.Key.Substring(MotiveKeyPrefix.Length), CultureInfo.InvariantCulture);
                    if (field.Value.HasValue && field.Value != field.Original)
                        byId[id] = new SimMotiveChange { Id = id, Value = (float)field.Value.Value };
                    else byId.Remove(id);
                }
                updated.Motives = byId.Values.OrderBy(item => item.Id).ToArray();
                updated.Traits = SimSkillsTraitEdits(entry.View);
                bool empty = updated.Motives.Length == 0 && updated.Traits.Length == 0 &&
                    !updated.AgeStage.HasValue && !updated.OccultType.HasValue &&
                    !updated.ElapsedDays.HasValue && !updated.MoodPresetId.HasValue;
                if (edit == null) {
                    if (!empty) draft.Add(new EditorSaveChange { SimState = updated });
                }
                else if (empty) draft.Remove(edit);
                else draft[draft.IndexOf(edit)] = new EditorSaveChange { SimState = updated };
            }
        }
    }
}
