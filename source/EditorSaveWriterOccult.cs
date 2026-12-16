using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static class SimOccultCatalog
    {
        internal const ulong Human = 1, Spellcaster = 16;
        private const ulong KnownMask = 127;
        private static readonly Lazy<string> Game = new Lazy<string>(WorldMapData.FindInstallation);
        private static readonly IDictionary<ulong, string> Packs = new Dictionary<ulong, string> {
            { 2, "EP01" }, { 4, "GP04" }, { 8, "EP07" }, { Spellcaster, "GP08" }, { 32, "GP12" }, { 64, "EP19" }
        };
        private static readonly SimStateOption HumanForm = new SimStateOption(Human, "사람 외형", "Human form");
        private static readonly SimStateOption WitchConversion = new SimStateOption(Spellcaster, "마법사로 전환", "Become a Spellcaster");
        private static readonly SimStateOption[] Forms = {
            new SimStateOption(2, "외계인 외형", "Alien form"),
            new SimStateOption(4, "뱀파이어 외형", "Vampire form"),
            new SimStateOption(32, "늑대인간 외형", "Werewolf form"),
            new SimStateOption(64, "요정 외형", "Fairy form")
        };
        private static readonly HashSet<ulong> IncompatibleTraits = new HashSet<ulong> {
            102785, 103230, 149527, 149528, 153867, 162668, 199043, 199044, 211545,
            213050, 213061, 218444, 276221, 276222, 289780, 414620, 414621, 433287
        };

        internal static ulong SelectedType(SavedSim sim)
        {
            return sim.PendingOccultType == 0 ? sim.ActiveOccultType : sim.PendingOccultType;
        }

        internal static bool IsSupportedValue(ulong value)
        {
            return value == Human || value == Spellcaster || Forms.Any(option => option.Id == value);
        }

        internal static IReadOnlyList<SimStateOption> Choices(SavedSim sim, ulong? projectedAge = null)
        {
            if (sim == null || sim.IsDeceased || sim.HasPregnancy || !sim.OccultFormAvailable || !sim.HasBaseAppearance ||
                sim.SpeciesCode.GetValueOrDefault() > Human || !IsSupportedAge(projectedAge ?? sim.AgeFlags.GetValueOrDefault()) ||
                (sim.OccultTypes & ~KnownMask) != 0 || (sim.ActiveOccultType & ~KnownMask) != 0)
                return Array.Empty<SimStateOption>();

            if (sim.OccultTypes <= Human && sim.ActiveOccultType == Human &&
                (sim.PendingOccultType == 0 || sim.PendingOccultType == Spellcaster) &&
                !sim.HasOccultAppearance && HasPack(Spellcaster) &&
                !sim.Traits.Any(id => IncompatibleTraits.Contains(id)) &&
                !TraitCatalog.HasOverride(213050) && !TraitCatalog.HasOverride(213061))
                return new[] { HumanForm, WitchConversion };

            var savedForms = Forms.Where(form => (sim.OccultTypes & form.Id) != 0 &&
                sim.OccultForms.Contains(form.Id) && HasPack(form.Id)).ToList();

            // Mermaids change form automatically with the route surface. An on-land save
            // cannot promise a mermaid form or that the engine will stay in that form.
            if (savedForms.Count == 0 || !sim.OccultForms.Contains(Human) ||
                (sim.ActiveOccultType != Human && !savedForms.Any(form => form.Id == sim.ActiveOccultType)) ||
                (sim.PendingOccultType != 0 && sim.PendingOccultType != Human && !savedForms.Any(form => form.Id == sim.PendingOccultType)))
                return Array.Empty<SimStateOption>();

            savedForms.Insert(0, HumanForm);
            return savedForms;
        }

        private static bool IsSupportedAge(ulong age)
        {
            return age == 8 || age == 16 || age == 32 || age == 64;
        }

        private static bool HasPack(ulong type)
        {
            string folder;
            return Game.Value != null && Packs.TryGetValue(type, out folder) && Directory.Exists(Path.Combine(Game.Value, folder));
        }
    }

    internal static partial class EditorSaveWriter
    {
        private static void ValidateOccultStateRequest(ulong? type)
        {
            if (type.HasValue && !SimOccultCatalog.IsSupportedValue(type.Value))
                throw OccultStateProblem();
        }

        private static void ApplyOccultState(EditorSaveMessage sim, ulong? type, AppliedSimState expected)
        {
            if (!type.HasValue) return;
            var attributes = sim.Message(30);
            var occult = OptionalChild(attributes, 17);
            var formState = ReadOccultState(sim, attributes, occult);
            if (!SimOccultCatalog.Choices(formState).Any(option => option.Id == type.Value))
                throw OccultStateProblem();

            // Native post_load consumes this field and runs the game's own form setup.
            // The saved current form and both sets of CAS attributes remain byte-identical here.
            occult = EnsureChild(EnsureChild(sim, 30), 17);
            var unedited = occult.WithoutFields(4).Serialize();
            occult.SetNumber(4, 0, type.Value == formState.ActiveOccultType ? 0 : type.Value);
            if (!unedited.SequenceEqual(occult.WithoutFields(4).Serialize()))
                throw OccultStateProblem();
            expected.OccultTracker = occult.Serialize();
        }

        private static SavedSim ReadOccultState(EditorSaveMessage sim, EditorSaveMessage attributes, EditorSaveMessage occult)
        {
            var pregnancy = OptionalChild(attributes, 8);
            var death = OptionalChild(attributes, 7);
            var traits = OptionalChild(attributes, 10);
            var outfits = sim.Message(21);
            var info = new SavedSim {
                AgeFlags = sim.Number(8, 0), SpeciesCode = sim.Number(60, 0),
                IsDeceased = death != null && death.Number(1, 0) != 0,
                HasBaseAppearance = !sim.SelectFields(18).IsEmpty && sim.Bytes(18, true).Length != 0 &&
                    !sim.SelectFields(28).IsEmpty && sim.Bytes(28, true).Length != 0 && outfits != null && outfits.Messages(1).Any(),
                HasPregnancy = (!sim.SelectFields(48).IsEmpty && sim.Float(48) != 0) || (pregnancy != null &&
                    (pregnancy.FixedIds(2).Any(id => id != 0) || pregnancy.Number(4, 0) != 0 || pregnancy.Number(6, 1) != 0))
            };
            if (traits != null) info.Traits.AddRange(traits.VarintList(1));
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
            return info;
        }

        private static void VerifyOccultState(EditorSaveMessage sim, AppliedSimState expected)
        {
            if (expected.OccultTracker == null) return;
            var occult = OptionalChild(sim.Message(30), 17);
            if (occult == null || !expected.OccultTracker.SequenceEqual(occult.Serialize())) throw OccultStateProblem();
        }

        private static InvalidDataException OccultStateProblem()
        {
            return KinshipProblem("이 심은 선택한 오컬트 형태로 안전하게 전환할 수 없습니다.",
                "The selected occult form is unavailable for this Sim.");
        }
    }
}
