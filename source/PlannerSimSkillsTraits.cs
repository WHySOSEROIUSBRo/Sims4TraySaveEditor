using System;
using System.Globalization;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private void FillSimSkillsTraits(SimSkillsEntry entry, SimStateChange pending, bool traitsReady)
        {
            var view = entry.View;
            if (view.RefreshSkillOptions != null) view.RefreshSkillOptions();
            var queued = (pending == null || pending.Traits == null ? new SimTraitChange[0] : pending.Traits)
                .ToDictionary(change => change.Id);
            bool canEdit = traitsReady && CompatibleSave && !entry.Sim.IsDeceased && entry.Sim.SpeciesCode.GetValueOrDefault() <= 1;
            string editBlocked = !CompatibleSave ? L("이 버전의 세이브는 읽기 전용입니다.", "This save version is read-only.") :
                !traitsReady ? L("모드의 특성 설정을 읽지 못했습니다.", "The mod trait overrides could not be read.") :
                !canEdit ? L("이 심의 특성은 현재 편집을 지원하지 않습니다.", "Trait editing is unavailable for this Sim.") : null;
            foreach (var choice in SimTraitCatalog.Choices)
            {
                string id = choice.Id.ToString(CultureInfo.InvariantCulture);
                view.TraitChoices.Add(new SimSkillsTraitOption {
                    Id = choice.Id, Name = choice.Name,
                    SearchText = String.Join(" ", choice.Korean, choice.English, choice.TuningName, id,
                        choice.RequiredPack, SimTraitCatalog.CategoryLabel(choice.Category), choice.Category.ToString(),
                        "0x" + choice.Id.ToString("X", CultureInfo.InvariantCulture))
                });
            }
            view.RefreshTraitOptions = () => {
                ulong age = TraitEditingAge(entry);
                foreach (var choice in SimTraitCatalog.Choices) {
                    var option = view.TraitChoices.First(item => item.Id == choice.Id);
                    bool overridden = TraitCatalog.HasOverride(choice.Id), fitsAge = (choice.AgeMask & age) != 0;
                    bool installed = SimTraitCatalog.IsAvailable(choice);
                    option.CanAdd = canEdit && !overridden && installed && fitsAge;
                    option.BlockReason = overridden ?
                        L("모드가 덮어쓴 특성이어서 원래 설정을 보존합니다.", "A mod overrides this trait. Its settings are preserved.") :
                        !installed ? LF("필요한 팩 {0}을 설치하면 이 특성을 추가할 수 있습니다.", "Install pack {0} to use this trait.", choice.RequiredPack) :
                        !fitsAge ? L("현재 생애 단계에서는 이 특성을 추가할 수 없습니다.", "This trait is unavailable for the current life stage.") : editBlocked;
                }
                foreach (var item in view.TraitItems) {
                    var definition = SimTraitCatalog.Choices.FirstOrDefault(choice => choice.Id == item.Id);
                    bool writable = definition != null && canEdit && SimTraitCatalog.IsSupportedAge(age) &&
                        SimTraitCatalog.IsAvailable(definition) && !TraitCatalog.HasOverride(item.Id);
                    item.CanRemove = !item.ManagedBySchool && (writable || item.Present != item.OriginalPresent);
                }
            };
            view.RefreshTraitOptions();
            foreach (ulong id in SimTraitCatalog.PersonalityIds.Where(id => !SimTraitCatalog.IsEditable(id)))
            {
                string korean, english;
                TraitCatalog.TryGetName(id, false, out korean);
                TraitCatalog.TryGetName(id, true, out english);
                if (korean == null && english == null) continue;
                view.TraitChoices.Add(new SimSkillsTraitOption { Id = id, SearchOnly = true,
                    Name = L(korean ?? english, english ?? korean),
                    SearchText = String.Join(" ", korean, english, id.ToString(CultureInfo.InvariantCulture)),
                    BlockReason = L("이 특성은 쓰기 동작 검증이 필요합니다. 이미 장착된 경우 그대로 보존됩니다.",
                        "This trait’s save behavior needs validation. It is preserved when already equipped.") });
            }
            foreach (ulong id in entry.Sim.Traits.Concat(queued.Keys).Distinct())
            {
                bool original = entry.Sim.Traits.Contains(id);
                SimTraitChange change;
                bool present = queued.TryGetValue(id, out change) ? change.Add : original;
                var choice = view.TraitChoices.FirstOrDefault(option => option.Id == id);
                var definition = SimTraitCatalog.Choices.FirstOrDefault(candidate => candidate.Id == id);
                bool removable = definition != null && canEdit && SimTraitCatalog.IsSupportedAge(TraitEditingAge(entry)) &&
                    SimTraitCatalog.IsAvailable(definition) && !TraitCatalog.HasOverride(id);
                view.TraitItems.Add(new SimSkillsTrait {
                    Id = id, Name = choice == null ? EditorLabels.Trait(id) : choice.Name,
                    OriginalPresent = original, Present = present, CanRemove = removable || original != present,
                    BlockReason = choice == null ? L("이 특성은 원본 그대로 보존됩니다.", "This trait is preserved as stored.") :
                        !removable ? choice.BlockReason : null
                });
            }
            view.TraitItems.Sort((first, second) => {
                int byEditability = second.CanRemove.CompareTo(first.CanRemove);
                return byEditability != 0 ? byEditability : StringComparer.CurrentCultureIgnoreCase.Compare(first.Name, second.Name);
            });
            view.ValidateTraitChanges = () => {
                var edits = SimSkillsTraitEdits(view);
                if (edits.Length == 0) return null;
                if (!traitsReady) return editBlocked;
                var overridden = edits.FirstOrDefault(edit => TraitCatalog.HasOverride(edit.Id));
                if (overridden != null) return LF("{0} · 모드가 덮어쓴 특성 {1}의 편집을 취소하세요.",
                    "{0} · Undo the edit to {1}, which is overridden by a mod.", view.DisplayName, EditorLabels.Trait(overridden.Id));
                string issue = !canEdit ? editBlocked : !SimTraitCatalog.IsSupportedAge(TraitEditingAge(entry))
                    ? L("어린이 이상 심의 특성을 편집할 수 있습니다.", "Trait edits apply to children and older Sims.")
                    : SimTraitCatalog.Check(TraitEditingAge(entry), entry.Sim.Traits,
                    view.TraitItems.Where(item => item.Present).Select(item => item.Id).ToArray(), edits);
                return issue == null ? null : view.DisplayName + " · " + issue;
            };
        }

        private static ulong TraitEditingAge(SimSkillsEntry entry)
        {
            var stage = entry.View.State.FirstOrDefault(field => field.Key == LifeStageKey);
            return stage == null || !stage.Value.HasValue ? entry.Sim.AgeFlags.GetValueOrDefault() : (ulong)stage.Value.Value;
        }

        private static SimTraitChange[] SimSkillsTraitEdits(SimSkillsMember view)
        {
            return view.TraitItems.Where(item => !item.ManagedBySchool && item.Present != item.OriginalPresent)
                .OrderBy(item => item.Id).Select(item => new SimTraitChange { Id = item.Id, Add = item.Present }).ToArray();
        }
    }
}
