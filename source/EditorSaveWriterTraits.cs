using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SimTraitChange
    {
        public ulong Id;
        public bool Add;
    }

    internal enum SimTraitCategory { Personality, Reward, Aspiration }

    internal sealed class SimTraitChoice
    {
        public readonly ulong Id;
        public readonly string Korean, English, TuningName, RequiredPack;
        internal readonly SimTraitCategory Category;
        internal readonly ulong AgeMask;
        internal readonly ulong[] Conflicts;

        internal SimTraitChoice(ulong id, string korean, string english, string tuningName, ulong ageMask,
            string requiredPack, SimTraitCategory category, params ulong[] conflicts)
        {
            Id = id;
            Korean = korean;
            English = english;
            TuningName = tuningName;
            AgeMask = ageMask;
            RequiredPack = requiredPack;
            Category = category;
            Conflicts = conflicts;
        }

        public string Name {
            get {
                string name;
                return TraitCatalog.TryGetLocalizedName(Id, EditorLocale.English, out name) ? name : EditorLocale.Text(Korean, English);
            }
        }
    }

    internal static class SimTraitCatalog
    {
        internal static readonly IReadOnlyList<SimTraitChoice> Choices = SimTraitChoiceData.Choices;

        private static readonly Dictionary<ulong, SimTraitChoice> ById = Choices.ToDictionary(choice => choice.Id);
        private static readonly Lazy<string> GameRoot = new Lazy<string>(WorldMapData.FindInstallation);

        internal static bool IsEditable(ulong id) { return ById.ContainsKey(id); }
        internal static IEnumerable<ulong> PersonalityIds { get { return SimTraitStockMetadata.PersonalityIds; } }

        internal static SimTraitCategory? CategoryOf(ulong id)
        {
            SimTraitChoice choice;
            if (ById.TryGetValue(id, out choice)) return choice.Category;
            return SimTraitStockMetadata.IsPersonality(id) ? (SimTraitCategory?)SimTraitCategory.Personality : null;
        }

        internal static bool IsAvailable(SimTraitChoice choice)
        {
            return String.IsNullOrEmpty(choice.RequiredPack) ||
                (GameRoot.Value != null && File.Exists(Path.Combine(GameRoot.Value, choice.RequiredPack, "SimulationFullBuild0.package")));
        }

        internal static string CategoryLabel(SimTraitCategory category)
        {
            switch (category) {
                case SimTraitCategory.Personality: return EditorLocale.Text("성격 특성", "Personality");
                case SimTraitCategory.Reward: return EditorLocale.Text("보상 특성", "Reward");
                default: return EditorLocale.Text("야망 보너스", "Aspiration bonus");
            }
        }

        internal static bool CanEditTraits(SavedSim sim)
        {
            return sim != null && !sim.IsDeceased && sim.SpeciesCode.GetValueOrDefault() <= 1 && IsSupportedAge(sim.AgeFlags.GetValueOrDefault());
        }

        internal static bool IsSupportedAge(ulong age) { return age == 4 || age == 8 || age == 16 || age == 32 || age == 64; }

        internal static string Check(SavedSim sim, IReadOnlyCollection<ulong> projectedTraits, SimTraitChange[] edits)
        {
            if (!CanEditTraits(sim)) return EditorLocale.Text("어린이 이상 생존 인간 심의 특성을 편집할 수 있습니다.",
                "Traits can be edited for living human Sims who are children or older.");
            return Check(sim.AgeFlags.GetValueOrDefault(), sim.Traits, projectedTraits, edits);
        }

        internal static string Check(ulong age, IEnumerable<ulong> initialTraits, IReadOnlyCollection<ulong> projectedTraits, SimTraitChange[] edits)
        {
            foreach (var edit in edits)
            {
                SimTraitChoice option;
                if (!ById.TryGetValue(edit.Id, out option))
                    return EditorLocale.Text("검증된 게임 특성만 편집할 수 있습니다.", "Only verified game traits can be edited.");
                if (TraitCatalog.HasOverride(edit.Id))
                    return EditorLocale.Format("모드가 {0} 특성의 동작을 바꾸고 있어 편집할 수 없습니다.",
                        "A mod overrides {0}, so its stock behavior could not be verified.", option.Name);
                if (!IsAvailable(option))
                    return EditorLocale.Format("{0} 특성에 필요한 팩 {1}이 설치되어 있지 않습니다.",
                        "{0} requires pack {1}, which is not installed.", option.Name, option.RequiredPack);
                if (!edit.Add) continue;
                if ((option.AgeMask & age) == 0)
                    return EditorLocale.Format("{0} 특성은 현재 나이 단계에서 장착할 수 없습니다.",
                        "{0} is unavailable for the Sim’s life stage.", option.Name);
                ulong conflict = projectedTraits.FirstOrDefault(id => option.Conflicts.Contains(id) ||
                    SimTraitStockMetadata.IncomingConflict(option.Id, id));
                if (conflict != 0)
                {
                    string name;
                    if (!TraitCatalog.TryGetName(conflict, EditorLocale.English, out name)) name = conflict.ToString();
                    return EditorLocale.Format("{0} 특성은 {1} 특성과 함께 장착할 수 없습니다.",
                        "{0} conflicts with {1}.", option.Name, name);
                }
            }

            // Reward and aspiration bonuses do not occupy CAS personality slots.
            if (!edits.Any(edit => SimTraitStockMetadata.IsPersonality(edit.Id))) return null;
            int before = initialTraits.Distinct().Count(SimTraitStockMetadata.IsPersonality);
            int after = projectedTraits.Distinct().Count(SimTraitStockMetadata.IsPersonality);
            if (after == 0)
                return EditorLocale.Text("게임이 마지막 성격 특성을 자동 선택할 수 있으므로 성격 특성을 하나 이상 남겨 주세요.",
                    "Leave at least one personality trait equipped so the game does not randomly assign a replacement.");
            int slots = age == 4 ? 1 : age == 8 ? 2 : 3;
            if (after > Math.Max(before, slots))
                return EditorLocale.Text("현재 나이 단계의 성격 특성 슬롯이 가득 찼습니다. 특성을 하나 해제하고 추가하세요.",
                    "This life stage has no verified free personality slots. Remove a trait before adding one.");
            if (after > before && projectedTraits.Any(id => !SimTraitStockMetadata.IsKnown(id)))
                return EditorLocale.Text("분류할 수 없는 기존 특성이 있어 빈 슬롯을 확인할 수 없습니다. 기존 특성 하나를 교체할 수 있습니다.",
                    "An unresolved equipped trait makes the free slot count uncertain. You can replace one supported trait.");
            return null;
        }
    }

    internal static partial class EditorSaveWriter
    {
        private sealed class TraitKnowledgeEdit
        {
            public ulong Owner, Observer;
            public bool Legacy;
            public byte[] Expected;
        }

        private static void ValidateTraits(SimTraitChange[] edits)
        {
            if (edits == null || edits.Length == 0) return;
            if (edits.Length > SimTraitCatalog.Choices.Count || edits.Any(edit => edit == null || !SimTraitCatalog.IsEditable(edit.Id)) ||
                edits.Select(edit => edit.Id).Distinct().Count() != edits.Length)
                throw KinshipProblem("중복 없이 검증된 특성만 추가하거나 해제해 주세요.",
                    "Add or remove only verified traits, with one change per trait.");
        }

        private static void ApplyTraits(SaveRecords records, EditorSaveMessage sim, SimTraitChange[] edits, AppliedSimState expected)
        {
            if (edits == null || edits.Length == 0) return;
            var tracker = EnsureChild(EnsureChild(sim, 30), 10);
            var initial = tracker.VarintList(1);
            var removed = new HashSet<ulong>(edits.Where(edit => !edit.Add).Select(edit => edit.Id));
            var added = edits.Where(edit => edit.Add).Select(edit => edit.Id).ToArray();
            if (added.Any(initial.Contains) || removed.Any(id => initial.Count(trait => trait == id) != 1))
                throw KinshipProblem("선택한 특성이 이미 장착되어 있거나 해제할 단일 기록을 확인할 수 없습니다.",
                    "A selected trait is already equipped, missing, or duplicated.");
            var projected = initial.Where(id => !removed.Contains(id)).Concat(added).ToArray();
            ulong age = sim.Number(8, 0);
            if (!SimTraitCatalog.IsSupportedAge(age))
                throw KinshipProblem("어린이 이상 생존 인간 심의 특성을 편집할 수 있습니다.",
                    "Traits can be edited for living human Sims who are children or older.");
            string problem = SimTraitCatalog.Check(age, initial, projected, edits);
            if (problem != null) throw new InvalidDataException(problem);

            tracker.EditVarintMembers(1, removed, added);
            expected.Traits = tracker.Serialize();
            if (removed.Count != 0) expected.TraitKnowledge = RemoveSavedTraitKnowledge(records, expected.Id, removed);
        }

        private static List<TraitKnowledgeEdit> RemoveSavedTraitKnowledge(SaveRecords records, ulong owner, ISet<ulong> removed)
        {
            var changes = new List<TraitKnowledgeEdit>();
            var service = OptionalChild(SlotGameplay(records), 13);
            if (service != null)
                foreach (var pair in service.Messages(1))
                {
                    ulong first = pair.Number(1, 0), second = pair.Number(2, 0);
                    if (owner != first && owner != second) continue;
                    ulong observer = owner == first ? second : first;
                    var knowledge = OptionalChild(pair.Message(owner == first ? 5 : 4), 3);
                    RemoveKnowledgeIds(changes, knowledge, owner, observer, false, removed);
                }
            foreach (var observer in records.Root.Messages(6).Where(row => row.Number(1, 1) != owner))
            {
                var tracker = OptionalChild(observer.Message(30), 1);
                if (tracker == null) continue;
                foreach (var relationship in tracker.Messages(1).Where(row => row.Number(1, 0) == owner))
                    RemoveKnowledgeIds(changes, relationship.Message(6), owner, observer.Number(1, 1), true, removed);
            }
            if (changes.GroupBy(edit => new { edit.Observer, edit.Legacy }).Any(group => group.Count() > 1))
                throw KinshipProblem("같은 심이 알고 있는 특성 기록이 중복됩니다.", "This Sim’s learned trait records are duplicated.");
            return changes;
        }

        private static void RemoveKnowledgeIds(List<TraitKnowledgeEdit> changes, EditorSaveMessage knowledge,
            ulong owner, ulong observer, bool legacy, ISet<ulong> removed)
        {
            if (knowledge == null || !knowledge.VarintList(1).Any(removed.Contains)) return;
            knowledge.EditVarintMembers(1, removed, null);
            changes.Add(new TraitKnowledgeEdit { Owner = owner, Observer = observer, Legacy = legacy, Expected = knowledge.Serialize() });
        }

        private static void VerifyTraits(SaveRecords records, EditorSaveMessage sim, AppliedSimState expected)
        {
            if (expected.Traits == null) return;
            if (!expected.Traits.SequenceEqual(sim.Message(30, true).Message(10, true).Serialize()))
                throw KinshipProblem("새 세이브에서 장착된 특성을 다시 확인할 수 없습니다.", "The equipped traits did not match in the new save.");
            foreach (var edit in expected.TraitKnowledge ?? Enumerable.Empty<TraitKnowledgeEdit>())
            {
                EditorSaveMessage knowledge;
                if (edit.Legacy)
                {
                    var observer = records.Sims[edit.Observer];
                    var tracker = observer.Message(30, true).Message(1, true);
                    knowledge = SingleRelationship(tracker.Messages(1).Where(row => row.Number(1, 0) == edit.Owner)).Message(6, true);
                }
                else
                {
                    var pair = FindServicePair(records, edit.Owner, edit.Observer);
                    knowledge = pair.Message(pair.Number(1, 0) == edit.Owner ? 5 : 4, true).Message(3, true);
                }
                if (!edit.Expected.SequenceEqual(knowledge.Serialize()))
                    throw KinshipProblem("새 세이브의 알려진 특성 기록이 일치하지 않습니다.", "The learned trait records did not match in the new save.");
            }
        }
    }
}
