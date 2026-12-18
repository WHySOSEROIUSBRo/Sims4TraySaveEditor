using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static class SimOccultCatalog
    {
        internal const ulong Human = 1, Alien = 2, Vampire = 4, Mermaid = 8, Spellcaster = 16, Werewolf = 32, Fairy = 64;
        // Ghosts use the death tracker, so this display option is not a native occult-type bit.
        internal const ulong Ghost = 128, GhostHunger = 129, GhostDrowned = 130, GhostOldAge = 131;
        private const ulong GhostOther = 132;
        private const ulong KnownMask = 127;
        private static readonly Lazy<string> Game = new Lazy<string>(WorldMapData.FindInstallation);
        private static readonly IDictionary<ulong, string> Packs = new Dictionary<ulong, string> {
            { Alien, "EP01" }, { Vampire, "GP04" }, { Mermaid, "EP07" }, { Spellcaster, "GP08" }, { Werewolf, "GP12" }, { Fairy, "EP19" }
        };
        private static readonly IDictionary<ulong, ulong[]> ConversionTraits = new Dictionary<ulong, ulong[]> {
            { Alien, new ulong[] { 102784, 102785, 103230 } },
            { Vampire, new ulong[] { 149527, 149528, 153867 } },
            { Mermaid, new ulong[] { 199043, 199044, 211545 } },
            { Spellcaster, new ulong[] { 213050, 213061 } },
            { Werewolf, new ulong[] { 276221, 276222, 289780 } },
            { Fairy, new ulong[] { 414620, 414621, 433287 } }
        };
        private static readonly SimStateOption HumanSpecies = new SimStateOption(Human, "사람", "Human");
        private static readonly SimStateOption HumanForm = new SimStateOption(Human, "사람 외형", "Human form");
        private static readonly SimStateOption[] Species = {
            new SimStateOption(Alien, "외계인으로 전환", "Become an Alien"),
            new SimStateOption(Vampire, "뱀파이어로 전환", "Become a Vampire"),
            new SimStateOption(Mermaid, "인어로 전환", "Become a Mermaid"),
            new SimStateOption(Spellcaster, "마법사로 전환", "Become a Spellcaster"),
            new SimStateOption(Werewolf, "늑대인간으로 전환", "Become a Werewolf"),
            new SimStateOption(Fairy, "요정으로 전환", "Become a Fairy")
        };
        private static readonly SimStateOption[] Forms = {
            new SimStateOption(Alien, "외계인 외형", "Alien form"),
            new SimStateOption(Vampire, "뱀파이어 외형", "Vampire form"),
            new SimStateOption(Mermaid, "인어 외형", "Mermaid form"),
            new SimStateOption(Spellcaster, "마법사 외형", "Spellcaster form"),
            new SimStateOption(Werewolf, "늑대인간 외형", "Werewolf form"),
            new SimStateOption(Fairy, "요정 외형", "Fairy form")
        };
        // Native DeathType values and the corresponding base-game ghost traits.
        private static readonly SimStateOption[] Ghosts = {
            new SimStateOption(Ghost, "유령 · 화재 사망", "Ghost · Fire", 101676),
            new SimStateOption(GhostHunger, "유령 · 굶주림", "Ghost · Hunger", 101683),
            new SimStateOption(GhostDrowned, "유령 · 익사", "Ghost · Drowning", 103599),
            new SimStateOption(GhostOldAge, "유령 · 노령 사망", "Ghost · Old age", 101685)
        };
        private static readonly IDictionary<ulong, ulong> GhostDeathTypes = new Dictionary<ulong, ulong> {
            { Ghost, 72 }, { GhostHunger, 64 }, { GhostDrowned, 73 }, { GhostOldAge, 65 }
        };
        // Complete stock ghost-trait map on the supported game build, including ghosts
        // that were saved with a ghost trait but without a populated death tracker.
        private static readonly IDictionary<ulong, ulong> DeathTraitTypes = new Dictionary<ulong, ulong> {
            { 101683, 64 }, { 101685, 65 }, { 101704, 66 }, { 101681, 67 }, { 101679, 68 }, { 101684, 69 },
            { 101680, 70 }, { 101682, 71 }, { 101676, 72 }, { 103599, 73 }, { 119951, 74 }, { 137461, 75 },
            { 151547, 76 }, { 176264, 77 }, { 181918, 78 }, { 182185, 79 }, { 184951, 80 }, { 186331, 81 },
            { 190748, 82 }, { 204157, 83 }, { 216974, 84 }, { 228335, 85 }, { 234848, 86 }, { 249747, 87 },
            { 250224, 88 }, { 258168, 89 }, { 267992, 90 }, { 294292, 91 }, { 284364, 92 }, { 285905, 93 },
            { 343869, 94 }, { 379066, 95 }, { 375452, 96 }, { 475485, 97 }, { 235995, 67585 }, { 444624, 129025 }
        };
        private static readonly HashSet<ulong> IncompatibleTraits = new HashSet<ulong> {
            102784, 102785, 103230, 149527, 149528, 153867, 162668, 199043, 199044, 211545,
            213050, 213061, 218444, 276221, 276222, 289780, 414620, 414621, 433287
        };

        internal static ulong SelectedType(SavedSim sim)
        {
            if (sim.IsDeceased)
                return GhostDeathTypes.Where(pair => pair.Value == sim.DeathType).Select(pair => pair.Key).DefaultIfEmpty(GhostOther).Single();
            return sim.PendingOccultType == 0 ? sim.ActiveOccultType : sim.PendingOccultType;
        }

        internal static bool IsSupportedValue(ulong value)
        {
            return IsNativeOccultValue(value) || IsGhost(value);
        }

        private static bool IsNativeOccultValue(ulong value)
        {
            return value == Human || Species.Any(option => option.Id == value);
        }

        internal static bool IsGhost(ulong value) { return GhostDeathTypes.ContainsKey(value); }

        internal static ulong GhostDeathType(ulong selected) { return GhostDeathTypes[selected]; }

        internal static ulong GhostTrait(ulong selected) { return Ghosts.Single(option => option.Id == selected).CommodityId; }

        internal static void DetectGhostTrait(SavedSim sim)
        {
            if (sim.IsDeceased) return;
            var discovered = sim.Traits.Where(DeathTraitTypes.ContainsKey).Select(id => DeathTraitTypes[id]).Distinct().ToArray();
            if (discovered.Length == 0) return;
            sim.IsDeceased = true;
            sim.DeathType = discovered.Length == 1 ? discovered[0] : 0;
        }

        internal static string GhostLabel(SavedSim sim)
        {
            if (sim == null || !sim.IsDeceased) return null;
            if (sim.SpeciesCode.GetValueOrDefault() > Human) return null;
            var option = Ghosts.FirstOrDefault(item => item.Id == SelectedType(sim));
            return option == null ? EditorLocale.Text("유령", "Ghost") : option.Name;
        }

        internal static IReadOnlyList<SimStateOption> Choices(SavedSim sim, ulong? projectedAge = null)
        {
            ulong age = projectedAge ?? (sim == null ? 0 : sim.AgeFlags.GetValueOrDefault());
            return BrowseChoices(sim, age).Where(option => BlockReason(sim, age, option.Id) == null).ToArray();
        }

        internal static IReadOnlyList<SimStateOption> BrowseChoices(SavedSim sim, ulong age)
        {
            bool hasOccult = sim != null && (sim.OccultTypes & (KnownMask ^ Human)) != 0;
            var entries = new List<SimStateOption> { hasOccult ? HumanForm : HumanSpecies };
            foreach (var species in Species)
                entries.Add(hasOccult && (sim.OccultTypes & species.Id) != 0 ? Forms.Single(form => form.Id == species.Id) : species);
            entries.AddRange(Ghosts);
            if (sim != null && sim.IsDeceased && SelectedType(sim) == GhostOther)
                entries.Add(new SimStateOption(GhostOther, "유령 · 기존 사인", "Ghost · Existing death type"));
            return entries;
        }

        internal static string BlockReason(SavedSim sim, ulong age, ulong type)
        {
            if (sim == null || (!IsSupportedValue(type) && type != GhostOther))
                return EditorLocale.Text("이 심의 종족 정보를 확인할 수 없습니다.", "This Sim's occult state is unavailable.");
            if (sim.IsDeceased)
            {
                if (SelectedType(sim) == type) return null;
                return EditorLocale.Text("유령의 기존 사망 상태를 보존합니다.", "The existing ghost death state is preserved.");
            }
            if (type == GhostOther)
                return EditorLocale.Text("이 사망 유형은 기존 정보 조회 전용입니다.", "This death type is available only for existing ghosts.");
            if (sim.SpeciesCode.GetValueOrDefault() > Human)
                return EditorLocale.Text("이 기능은 인간형 심에만 적용할 수 있습니다.", "This feature is for human Sims.");
            if (sim.HasPregnancy)
                return EditorLocale.Text("임신 중인 심은 오컬트 외형 변경을 지원하지 않습니다.", "Occult changes are unavailable during pregnancy.");
            if (!sim.OccultFormAvailable || !sim.HasBaseAppearance || (sim.OccultTypes & ~KnownMask) != 0 ||
                !IsNativeOccultValue(sim.ActiveOccultType) || (sim.PendingOccultType != 0 && !IsNativeOccultValue(sim.PendingOccultType)))
                return EditorLocale.Text("원본 외형 또는 오컬트 상태를 확인할 수 없습니다.", "The Sim's original appearance or occult state is unavailable.");

            bool cleanHuman = sim.OccultTypes <= Human && sim.ActiveOccultType == Human && (!sim.HasOccultAppearance || sim.HasPendingAlienSeed);
            if (cleanHuman && type == Human)
                return null; // Also permits cancelling a deferred native conversion.
            if (!IsSupportedAge(age) && !(age == 4 && (type == Alien || type == Ghost)))
                return EditorLocale.Text("이 설정은 현재 나이 단계에서 지원하지 않습니다.", "This setting is unavailable for the current life stage.");
            if (IsGhost(type))
            {
                if (!cleanHuman || sim.Traits.Any(IncompatibleTraits.Contains))
                    return EditorLocale.Text("기존 특수 종족과 외형의 보존을 위해 일반 사람 심만 유령으로 바꿀 수 있습니다.",
                        "Only ordinary human Sims can be made ghosts without altering existing occult state.");
                if (type == GhostOldAge && age != 64)
                    return EditorLocale.Text("노령 사망 상태는 노인 심에서 설정할 수 있습니다.", "Old-age death is limited to elder Sims.");
                if (sim.Traits.Any(DeathTraitTypes.ContainsKey) || TraitCatalog.HasOverride(GhostTrait(type)))
                    return EditorLocale.Text("기존 사망 특성 또는 설치된 모드의 사망 특성과 충돌할 수 있습니다.",
                        "An existing or mod-overridden ghost trait conflicts with the requested state.");
                return null;
            }
            if (type != Human && !HasPack(type))
                return EditorLocale.Text("이 종족에 필요한 DLC가 설치되어 있지 않습니다.", "The required DLC for this occult is not installed.") + " (" + Packs[type] + ")";

            if (cleanHuman)
            {
                if (type == Alien && sim.HasUncopyableAlienAppearance)
                    return EditorLocale.Text("현재 외형의 전용 텍스처 또는 문신 데이터를 외계인 변장에 온전히 전달할 수 없습니다.",
                        "The Sim has custom appearance records that cannot be copied safely to an Alien disguise.");
                if (sim.Traits.Any(IncompatibleTraits.Contains))
                    return EditorLocale.Text("기존 특수 종족이나 오컬트 특성과 충돌할 수 있습니다.", "The Sim has existing special species or occult traits.");
                if (ConversionTraits[type].Any(TraitCatalog.HasOverride))
                    return EditorLocale.Text("설치된 모드가 해당 종족의 필수 특성을 변경하고 있습니다.", "An installed mod overrides this occult's required traits.");
                return null;
            }

            if (type != Human && (sim.OccultTypes & type) == 0)
                return EditorLocale.Text("기존 오컬트 종족을 보존합니다. 다른 종족 추가는 혼합 종족이 될 수 있습니다.",
                    "The existing occult species is preserved. Adding an unrelated type may create a hybrid.");
            if (type == sim.ActiveOccultType)
                return null; // Allows cancelling a pending alternate-form switch.
            if (!sim.OccultForms.Contains(type) || !sim.OccultForms.Contains(Human))
                return EditorLocale.Text("이 외형의 원본 CAS 데이터가 완전하게 저장되어 있지 않습니다.", "The original CAS data for this form is incomplete.");
            if (type != Human && ConversionTraits[type].Any(TraitCatalog.HasOverride))
                return EditorLocale.Text("설치된 모드가 해당 종족의 필수 특성을 변경하고 있습니다.", "An installed mod overrides this occult's required traits.");
            return null;
        }

        private static bool IsSupportedAge(ulong age)
        {
            return age == 8 || age == 16 || age == 32 || age == 64;
        }

        private static bool HasPack(ulong type)
        {
            string folder;
            return Game.Value != null && Packs.TryGetValue(type, out folder) &&
                File.Exists(Path.Combine(Game.Value, folder, "SimulationFullBuild0.package"));
        }
    }

    internal static partial class EditorSaveWriter
    {
        private static void ValidateOccultStateRequest(ulong? type)
        {
            if (type.HasValue && !SimOccultCatalog.IsSupportedValue(type.Value))
                throw OccultStateProblem();
        }

        private static void ApplyOccultState(SaveRecords records, EditorSaveMessage sim, ulong? type, AppliedSimState expected)
        {
            if (!type.HasValue) return;
            var attributes = sim.Message(30);
            var occult = OptionalChild(attributes, 17);
            var formState = ReadOccultState(sim, attributes, occult);
            string blocked = SimOccultCatalog.BlockReason(formState, formState.AgeFlags.GetValueOrDefault(), type.Value);
            if (blocked != null) throw new InvalidDataException(blocked);

            // Alien generation normally creates a new disguise. A verified native human-form
            // snapshot makes the game retain the original human form when generating the Alien.
            bool removeSeed = formState.HasPendingAlienSeed && type.Value != SimOccultCatalog.Alien;
            bool addSeed = type.Value == SimOccultCatalog.Alien && formState.OccultTypes <= 1 && !formState.HasOccultAppearance;
            if (removeSeed || addSeed)
            {
                occult = EnsureChild(EnsureChild(sim, 30), 17);
                if (removeSeed) occult.RemoveMessage(3, occult.Messages(3).Single());
                if (addSeed) occult.AppendMessage(3, CaptureHumanForm(sim));
                expected.OccultTracker = occult.Serialize();
            }

            if (SimOccultCatalog.IsGhost(type.Value))
            {
                if (!formState.IsDeceased)
                    ApplyGhostState(records, sim, type.Value, expected);
                return;
            }

            // Native post_load consumes this field and runs the game's own form setup.
            // The saved current form and existing CAS records remain byte-identical here.
            occult = EnsureChild(EnsureChild(sim, 30), 17);
            var unedited = occult.WithoutFields(4).Serialize();
            occult.SetNumber(4, 0, type.Value == formState.ActiveOccultType ? 0 : type.Value);
            if (!unedited.SequenceEqual(occult.WithoutFields(4).Serialize()))
                throw OccultStateProblem();
            expected.OccultTracker = occult.Serialize();
        }

        private static EditorSaveMessage CaptureHumanForm(EditorSaveMessage sim)
        {
            var human = EditorSaveMessage.Parse(new byte[0]);
            human.SetNumber(1, 0, SimOccultCatalog.Human);
            foreach (var pair in new[] { Tuple.Create(12, 11), Tuple.Create(18, 12), Tuple.Create(28, 17), Tuple.Create(21, 21) })
                if (!sim.SelectFields(pair.Item1).IsEmpty) human.SetBytes(pair.Item2, sim.Bytes(pair.Item1, true));
            foreach (var pair in new[] { Tuple.Create(9, 13), Tuple.Create(67, 22) })
                if (!sim.SelectFields(pair.Item1).IsEmpty) human.SetFloat(pair.Item2, sim.Float(pair.Item1));
            foreach (var pair in new[] { Tuple.Create(11, 14), Tuple.Create(54, 15), Tuple.Create(10, 16), Tuple.Create(29, 18) })
                if (!sim.SelectFields(pair.Item1).IsEmpty) human.SetNumber(pair.Item2, 0, sim.Number(pair.Item1, 0));
            return human;
        }

        internal static bool MatchesCapturedHumanForm(EditorSaveMessage sim, EditorSaveMessage form)
        {
            return form != null && form.Serialize().SequenceEqual(CaptureHumanForm(sim).Serialize());
        }

        private static void ApplyGhostState(SaveRecords records, EditorSaveMessage sim, ulong type, AppliedSimState expected)
        {
            ulong ticks = SlotGameplay(records).Number(1, 0);
            if (ticks == 0) throw KinshipProblem("세이브의 게임 시간 정보를 확인할 수 없습니다.", "The save's game clock is unavailable.");
            var attributes = EnsureChild(sim, 30);
            var death = EnsureChild(attributes, 7);
            if (death.Number(1, 0) != 0 || death.Number(3, 0) != 0)
                throw OccultStateProblem();
            death.SetNumber(1, 0, SimOccultCatalog.GhostDeathType(type));
            death.SetNumber(2, 0, ticks);
            expected.DeathTracker = death.Serialize();
            records.NewlyConvertedGhosts.Add(sim.Number(1, 1));

            var traits = EnsureChild(attributes, 10);
            ulong trait = SimOccultCatalog.GhostTrait(type);
            traits.EditVarintMembers(1, new HashSet<ulong>(), new[] { trait });
            expected.Traits = traits.Serialize();

            // A native conversion may have been chosen in an earlier edit of the source slot.
            // Cancel its pending request so the new ghost cannot accidentally become a hybrid.
            var occult = OptionalChild(attributes, 17);
            if (occult != null && occult.Number(4, 0) != 0)
            {
                occult.SetNumber(4, 0, 0);
                expected.OccultTracker = occult.Serialize();
            }
        }

        private static SavedSim ReadOccultState(EditorSaveMessage sim, EditorSaveMessage attributes, EditorSaveMessage occult)
        {
            var pregnancy = OptionalChild(attributes, 8);
            var death = OptionalChild(attributes, 7);
            var traits = OptionalChild(attributes, 10);
            var outfits = sim.Message(21);
            var info = new SavedSim {
                AgeFlags = sim.Number(8, 0), SpeciesCode = sim.Number(60, 0),
                DeathType = death == null ? 0 : death.Number(1, 0),
                IsDeceased = death != null && death.Number(1, 0) != 0,
                HasBaseAppearance = !sim.SelectFields(18).IsEmpty && sim.Bytes(18, true).Length != 0 &&
                    !sim.SelectFields(28).IsEmpty && sim.Bytes(28, true).Length != 0 && outfits != null && outfits.Messages(1).Any(),
                HasUncopyableAlienAppearance = sim.Number(62, 0) != 0 || !sim.SelectFields(63, 75, 76).IsEmpty,
                HasPregnancy = (!sim.SelectFields(48).IsEmpty && sim.Float(48) != 0) || (pregnancy != null &&
                    (pregnancy.FixedIds(2).Any(id => id != 0) || pregnancy.Number(4, 0) != 0 || pregnancy.Number(6, 1) != 0))
            };
            if (traits != null) info.Traits.AddRange(traits.VarintList(1));
            SimOccultCatalog.DetectGhostTrait(info);
            if (occult == null) return info;
            info.OccultTypes = occult.Number(1, 0);
            info.ActiveOccultType = occult.Number(2, 0);
            if (info.ActiveOccultType == 0) info.ActiveOccultType = SimOccultCatalog.Human;
            info.PendingOccultType = occult.Number(4, 0);
            info.OccultFormAvailable = occult.SelectFields(5).IsEmpty || occult.Number(5, 0) == 1;
            var seen = new HashSet<ulong>();
            foreach (var form in occult.Messages(3))
            {
                info.HasOccultAppearance = true;
                ulong id = form.Number(1, 0, true);
                if (!seen.Add(id)) throw OccultStateProblem();
                var formOutfits = form.Message(21);
                if (!form.SelectFields(12).IsEmpty && form.Bytes(12, true).Length != 0 &&
                    formOutfits != null && formOutfits.Messages(1).Any()) info.OccultForms.Add(id);
            }
            if (info.PendingOccultType == SimOccultCatalog.Alien && info.OccultTypes <= 1 && info.ActiveOccultType == 1 &&
                info.OccultForms.SetEquals(new[] { SimOccultCatalog.Human }) && occult.Messages(3).Count() == 1)
                info.HasPendingAlienSeed = MatchesCapturedHumanForm(sim, occult.Messages(3).Single());
            return info;
        }

        private static void VerifyOccultState(EditorSaveMessage sim, AppliedSimState expected)
        {
            if (expected.OccultTracker != null)
            {
                var occult = OptionalChild(sim.Message(30), 17);
                if (occult == null || !expected.OccultTracker.SequenceEqual(occult.Serialize())) throw OccultStateProblem();
            }
            if (expected.DeathTracker != null)
            {
                var death = OptionalChild(sim.Message(30), 7);
                if (death == null || !expected.DeathTracker.SequenceEqual(death.Serialize())) throw OccultStateProblem();
            }
        }

        private static InvalidDataException OccultStateProblem()
        {
            return KinshipProblem("이 심은 선택한 오컬트 형태로 안전하게 전환할 수 없습니다.",
                "The selected occult form is unavailable for this Sim.");
        }
    }
}
