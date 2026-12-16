using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static class SimLifeStageCatalog
    {
        internal const ulong Teen = 8, YoungAdult = 16;
        internal const ulong TeenSchoolCareer = 9541;
        private static readonly Dictionary<ulong, ulong> AgeTraits = new Dictionary<ulong, ulong> {
            { Teen, 34317 }, { YoungAdult, 34318 }, { 32, 34319 }, { 64, 34320 }
        };
        private static readonly ulong[] StockAgeTraits = { 34314, 266297, 133125, 34316, 34317, 34318, 34319, 34320 };
        internal static readonly IReadOnlyList<SimStateOption> Options = Array.AsReadOnly(new[] {
            new SimStateOption(Teen, "청소년", "Teen"),
            new SimStateOption(YoungAdult, "청년", "Young adult"),
            new SimStateOption(32, "성인", "Adult"),
            new SimStateOption(64, "노인", "Elder")
        });

        internal static bool IsKnownStage(ulong stage) { return AgeTraits.ContainsKey(stage); }
        internal static bool IsAgeTrait(ulong id) { return StockAgeTraits.Contains(id); }
        internal static ulong AgeTrait(ulong age) { return AgeTraits[age]; }

        internal static bool CanEdit(SavedSim sim)
        {
            return sim != null && !sim.IsDeceased && sim.SpeciesCode.GetValueOrDefault() <= 1 &&
                IsKnownStage(sim.AgeFlags.GetValueOrDefault());
        }

        internal static string Check(SavedSim sim, ulong stage)
        {
            if (sim != null && stage == sim.AgeFlags.GetValueOrDefault()) return null;
            if (!CanEdit(sim)) return Unsupported();
            return sim.HasPregnancy ? PregnancyBlock() : Check(sim.AgeFlags.Value, stage, sim.Traits);
        }

        internal static string Check(ulong from, ulong to, IEnumerable<ulong> traits)
        {
            if (from == to) return null;
            if (!IsKnownStage(from) || !IsKnownStage(to)) return Unsupported();
            if (to == Teen)
                return EditorLocale.Text("청소년으로 되돌리려면 학교와 나이별 상태를 새로 구성해야 합니다.",
                    "Reverting to teen requires creating new school and age-specific state.");
            ulong sourceTrait = AgeTrait(from), targetTrait = AgeTrait(to);
            var storedTraits = traits.Where(IsAgeTrait).ToArray();
            if (storedTraits.Length > 1 || (storedTraits.Length == 1 && storedTraits[0] != sourceTrait))
                return EditorLocale.Text("저장된 나이와 나이 특성이 서로 일치하지 않습니다.",
                    "The saved life stage and its age trait do not match.");
            if (TraitCatalog.HasOverride(sourceTrait) || TraitCatalog.HasOverride(targetTrait))
                return EditorLocale.Text("모드에서 이 나이 특성을 덮어써 변경할 수 없습니다.",
                    "A mod overrides a required age trait.");
            return null;
        }

        private static string Unsupported()
        {
            return EditorLocale.Text("청소년 이상인 인간형 심의 나이 단계만 변경할 수 있습니다.",
                "Life-stage changes are available for human-bodied Sims aged teen or older.");
        }

        internal static string PregnancyBlock()
        {
            return EditorLocale.Text("임신 중인 심의 나이 단계는 변경할 수 없습니다.",
                "The life stage of a pregnant Sim cannot be changed.");
        }
    }

    internal static partial class EditorSaveWriter
    {
        private static void ApplyLifeStage(EditorSaveMessage sim, ulong? stage, AppliedSimState expected)
        {
            if (!stage.HasValue) return;
            ulong current = sim.Number(8, 0, true);
            if (stage.Value == current) return;

            var attributes = EnsureChild(sim, 30);
            var tracker = EnsureChild(attributes, 10);
            var traits = tracker.VarintList(1);
            string problem = SimLifeStageCatalog.Check(current, stage.Value, traits);
            if (problem != null) throw new InvalidDataException(problem);
            var pregnancy = OptionalChild(attributes, 8);
            if ((!sim.SelectFields(48).IsEmpty && sim.Float(48) > 0) ||
                (pregnancy != null && pregnancy.FixedIds(2).Count != 0))
                throw new InvalidDataException(SimLifeStageCatalog.PregnancyBlock());

            // The native school update removes the old school enrollment when a teen ages up.
            // Keep other active careers, school history, and the household's object inventory.
            if (current == SimLifeStageCatalog.Teen)
            {
                var careerTracker = OptionalChild(attributes, 12);
                if (careerTracker != null)
                {
                    foreach (var school in careerTracker.Messages(1)
                        .Where(career => career.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer).ToArray())
                        careerTracker.RemoveMessage(1, school);
                    expected.LifeStageCareers = careerTracker.Serialize();
                }
            }
            tracker.EditVarintMembers(1, new HashSet<ulong> { SimLifeStageCatalog.AgeTrait(current) },
                new[] { SimLifeStageCatalog.AgeTrait(stage.Value) });
            sim.SetNumber(8, 0, stage.Value);
            sim.SetFloat(13, 0);
            sim.SetNumber(71, 0, 0);
            expected.Age = 0;
            expected.LifeStage = stage.Value;
        }

        private static void VerifyLifeStage(EditorSaveMessage record, AppliedSimState expected)
        {
            if (!expected.LifeStage.HasValue) return;
            var attributes = record.Message(30, true);
            var tracker = attributes.Message(10, true);
            if (record.Number(8, 0, true) != expected.LifeStage.Value ||
                !tracker.VarintList(1).Where(SimLifeStageCatalog.IsAgeTrait)
                    .SequenceEqual(new[] { SimLifeStageCatalog.AgeTrait(expected.LifeStage.Value) }) ||
                (expected.LifeStageCareers != null && !attributes.Message(12, true).Serialize().SequenceEqual(expected.LifeStageCareers)))
                throw KinshipProblem("새 슬롯의 나이 단계와 연결된 기록이 일치하지 않습니다.",
                    "The life stage and its related records do not match in the new slot.");
        }
    }
}
