using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SimStateChange
    {
        public SocialSimReference Sim;
        public float? ElapsedDays;
        public SimMotiveChange[] Motives;
        public ulong? AgeStage, MoodPresetId, OccultType;
        internal SimTraitChange[] Traits;
        internal SimCareerChange[] Careers;
        internal bool? SchoolDroppedOut;
        internal int? SchoolGrade;
    }

    internal sealed class SimMotiveChange
    {
        public ulong Id;
        public float Value;
    }

    internal sealed class SimStateSnapshot
    {
        public float? ElapsedDays, MaxElapsedDays;
        public bool AgeWillRandomize;
        internal SimLifeStageCatalog.TeenCareerCompatibility TeenCareerCompatibility;
        public ulong? MoodId;
        public uint? MoodIntensity;
        internal string CareerAdditionBlockedReason;
        internal readonly List<SimCareerSnapshot> Careers = new List<SimCareerSnapshot>();
        internal bool? SchoolDroppedOut;
        internal string SchoolEnrollmentBlockedReason;
        internal int? SchoolGrade;
        internal string SchoolGradeBlockedReason;
        public readonly Dictionary<ulong, float> Motives = new Dictionary<ulong, float>();
        public readonly Dictionary<ulong, float> EditorMoodlets = new Dictionary<ulong, float>();
    }

    internal sealed class SimStateOption
    {
        public readonly ulong Id, CommodityId;
        public readonly string Korean, English;
        public string Name { get { return EditorLocale.Text(Korean, English); } }

        public SimStateOption(ulong id, string korean, string english, ulong commodityId = 0)
        {
            Id = id;
            Korean = korean;
            English = english;
            CommodityId = commodityId;
        }
    }

    internal static class SimStateCatalog
    {
        private const ulong PlantSimTrait = 162668UL, ServoTrait = 218444UL;

        // Base-game persisted human motives from the installed game’s commodity tuning.
        internal static readonly IReadOnlyList<SimStateOption> Motives = Array.AsReadOnly(new[] {
            new SimStateOption(16656, "허기", "Hunger"), new SimStateOption(16652, "용변", "Bladder"),
            new SimStateOption(16654, "에너지", "Energy"), new SimStateOption(16655, "재미", "Fun"),
            new SimStateOption(16658, "사교", "Social"), new SimStateOption(16657, "위생", "Hygiene")
        });

        // Mood ID and lowercase FNV-1 runtime commodity key of the corresponding regular EA moodlet.
        internal static readonly IReadOnlyList<SimStateOption> Moods = Array.AsReadOnly(new[] {
            new SimStateOption(14640, "행복함", "Happy", 1512728227203038513UL),
            new SimStateOption(14641, "영감을 받음", "Inspired", 2545929713136524391UL),
            new SimStateOption(14634, "자신만만함", "Confident", 14243674846535444887UL),
            new SimStateOption(14636, "활기참", "Energized", 9001662341496387170UL),
            new SimStateOption(14639, "집중함", "Focused", 1142167593523187580UL),
            new SimStateOption(14638, "유혹적임", "Flirty", 17847497853590481959UL),
            new SimStateOption(14642, "장난스러움", "Playful", 14705806834559311388UL),
            new SimStateOption(14643, "슬픔", "Sad", 689098421803648559UL),
            new SimStateOption(14632, "화남", "Angry", 3227615877139062044UL),
            new SimStateOption(14633, "지루함", "Bored", 5367148905526749033UL),
            new SimStateOption(14635, "창피함", "Embarrassed", 7902487374507616056UL),
            new SimStateOption(14644, "멍함", "Dazed", 4079577283119582593UL),
            new SimStateOption(14645, "긴장함", "Tense", 4943477082170023430UL),
            new SimStateOption(14646, "불편함", "Uncomfortable", 13880759676693859096UL),
            new SimStateOption(251719, "두려움", "Scared", 11510242271344405117UL)
        });

        internal static string MoodName(ulong id)
        {
            if (id == 14637) return EditorLocale.Text("괜찮음", "Fine");
            var choice = Moods.FirstOrDefault(item => item.Id == id);
            return choice == null ? null : choice.Name;
        }

        internal static bool CanSetTrayInitialMotives(SavedSim sim)
        {
            return sim != null && !sim.IsDeceased && CanSetTrayInitialMotives(sim.AgeFlags.GetValueOrDefault(),
                sim.SpeciesCode.GetValueOrDefault(), sim.OccultTypes, sim.Traits);
        }

        internal static bool CanSetTrayInitialMotives(ulong age, ulong species, ulong occult, IEnumerable<ulong> traits)
        {
            return species <= 1 && occult <= 1 && (age == 8 || age == 16 || age == 32 || age == 64) &&
                !traits.Any(id => id == PlantSimTrait || id == ServoTrait);
        }

        internal static float? MaxAgeDays(ulong age, float? current = null)
        {
            // Short lifespan is the lowest standard human duration. Keep one hundredth of a day
            // below transition, and permit decreasing a progress value already saved beyond this bound.
            float shortDuration;
            switch (age)
            {
                case 1: shortDuration = 0.5f; break;
                case 128: shortDuration = 2.5f; break;
                case 2: shortDuration = 3.5f; break;
                case 4: shortDuration = 7f; break;
                case 8: shortDuration = 10.5f; break;
                case 16: shortDuration = 14f; break;
                case 32: shortDuration = 21f; break;
                case 64: shortDuration = 7f; break;
                default: return null;
            }
            return Math.Max(shortDuration - 0.01f, current.GetValueOrDefault());
        }
    }

    internal static partial class EditorSaveWriter
    {
        private const float MoodletDurationMinutes = 120f;

        private sealed class AppliedSimState
        {
            public ulong Id;
            public float? Age;
            public ulong? LifeStage;
            public byte[] LifeStageCareers, OccultTracker, DeathTracker;
            public byte[] Commodities;
            public byte[] Traits;
            public List<TraitKnowledgeEdit> TraitKnowledge;
        }

        internal static Dictionary<ulong, SimStateSnapshot> ReadSimStates(string path, string sha)
        {
            CheckFingerprint(sha);
            var result = new Dictionary<ulong, SimStateSnapshot>();
            var duplicate = new HashSet<ulong>();
            SlotCopy.Read(path, sha, data => {
                foreach (var row in EditorSaveMessage.Parse(data).Messages(6))
                {
                    ulong id = row.Number(1, 1);
                    if (id == 0 || duplicate.Contains(id)) continue;
                    if (result.ContainsKey(id)) { result.Remove(id); duplicate.Add(id); continue; }
                    try { result.Add(id, SnapshotSimState(row)); }
                    catch (InvalidDataException) { }
                }
            });
            return result;
        }

        private static SimStateSnapshot SnapshotSimState(EditorSaveMessage record)
        {
            var state = new SimStateSnapshot();
            float elapsed = record.SelectFields(13).IsEmpty ? 0 : record.Float(13);
            if (IsFiniteStateValue(elapsed) && elapsed >= 0) state.ElapsedDays = elapsed;
            state.AgeWillRandomize = record.Number(71, 0) != 0;
            state.TeenCareerCompatibility = SimLifeStageCatalog.ReadTeenCareerCompatibility(record);
            ReadCareers(record, state);
            ReadSchoolEnrollment(record, state);
            ReadSchoolGrade(record, state);
            if (CanEditRelationshipOf(record) && state.ElapsedDays.HasValue)
                state.MaxElapsedDays = SimStateCatalog.MaxAgeDays(record.Number(8, 0), state.AgeWillRandomize ? null : state.ElapsedDays);
            ulong mood = record.Number(41, 1), intensity = record.Number(42, 0);
            if (mood != 0)
            {
                state.MoodId = mood;
                if (intensity <= UInt32.MaxValue) state.MoodIntensity = (uint)intensity;
            }
            var tracker = OptionalChild(record.Message(30), 2);
            if (tracker == null) return state;
            var knownMotives = new HashSet<ulong>(SimStateCatalog.Motives.Select(option => option.Id));
            var knownMoodlets = SimStateCatalog.Moods.ToDictionary(option => option.CommodityId, option => option.Id);
            foreach (var group in tracker.Messages(1).GroupBy(row => row.Number(1, 0))
                .Where(rows => (knownMotives.Contains(rows.Key) || knownMoodlets.ContainsKey(rows.Key)) && rows.Count() == 1))
            {
                var row = group.Single();
                if (row.SelectFields(2).IsEmpty) continue;
                float value = row.Float(2);
                if (!IsFiniteStateValue(value)) continue;
                if (knownMotives.Contains(group.Key) && value >= -100 && value <= 100) state.Motives.Add(group.Key, value);
                ulong moodId;
                if (knownMoodlets.TryGetValue(group.Key, out moodId) && value > 0 && row.Number(3, 0) != 0)
                    state.EditorMoodlets.Add(moodId, value);
            }
            return state;
        }

        private static bool IsFiniteStateValue(float value) { return !Single.IsNaN(value) && !Single.IsInfinity(value); }

        private static void ValidateSimStateRequest(EditorSaveChange edit)
        {
            var state = edit.SimState;
            if (edit.HouseholdId != 0 || edit.Funds.HasValue || edit.ZoneId.HasValue || edit.SimId.HasValue || edit.EvictZoneId.HasValue ||
                HasMemberChange(edit) || edit.HouseholdName != null || edit.Description != null || edit.TrayPath != null ||
                edit.TrayExpectedSha256 != null || edit.TrayMemberEdits != null || edit.TrayMember != null || edit.MemberRemoval != null ||
                edit.Social != null || edit.FamilyRelation != null)
                throw KinshipProblem("심 상태 편집을 별도 변경 항목으로 지정해 주세요.", "Submit Sim state edits as a separate change.");
            ValidateSocialEndpoint(state.Sim);
            var motives = state.Motives ?? new SimMotiveChange[0];
            if (!state.AgeStage.HasValue && !state.OccultType.HasValue && !state.ElapsedDays.HasValue && !state.MoodPresetId.HasValue && motives.Length == 0 &&
                (state.Traits == null || state.Traits.Length == 0) && (state.Careers == null || state.Careers.Length == 0) &&
                !state.SchoolDroppedOut.HasValue && !state.SchoolGrade.HasValue)
                throw KinshipProblem("저장할 심 상태 변경이 없습니다.", "There are no Sim state changes to save.");
            if (state.AgeStage.HasValue && !SimLifeStageCatalog.IsKnownStage(state.AgeStage.Value))
                throw KinshipProblem("지원되는 나이 단계를 선택해 주세요.", "Select a supported life stage.");
            if (state.SchoolDroppedOut.HasValue && state.AgeStage.HasValue && state.AgeStage.Value != SimLifeStageCatalog.Teen)
                throw CareerProblem("고등학교 재학 상태는 청소년만 설정할 수 있습니다.", "Only teens can change high school enrollment.");
            if (state.SchoolGrade.HasValue &&
                (state.SchoolGrade.Value < 1 || state.SchoolGrade.Value > 5 || state.SchoolDroppedOut == true ||
                 (state.AgeStage.HasValue && !SimSchoolCatalog.IsStudentAge(state.AgeStage.Value))))
                throw CareerProblem("재학 예정인 어린이 또는 청소년 심의 F~A 등급을 선택해 주세요.",
                    "Choose an F–A school grade for a child or teen who will be enrolled.");
            ValidateOccultStateRequest(state.OccultType);
            if (state.ElapsedDays.HasValue && (!IsFiniteStateValue(state.ElapsedDays.Value) || state.ElapsedDays.Value < 0))
                throw KinshipProblem("경과 일수에 0 이상인 숫자를 입력하세요.", "Enter a valid, nonnegative number of elapsed days.");
            if (motives.Length > SimStateCatalog.Motives.Count || motives.Any(item => item == null || !IsFiniteStateValue(item.Value) ||
                item.Value < -100 || item.Value > 100 || !SimStateCatalog.Motives.Any(option => option.Id == item.Id)) ||
                motives.GroupBy(item => item.Id).Any(group => group.Count() != 1))
                throw KinshipProblem("욕구 값은 항목마다 한 번씩, -100부터 100까지 입력하세요.",
                    "Enter one value between -100 and 100 for each supported need.");
            if (state.MoodPresetId.HasValue && !SimStateCatalog.Moods.Any(option => option.Id == state.MoodPresetId.Value))
                throw KinshipProblem("사용할 수 있는 무드렛을 선택해 주세요.", "Select a supported moodlet.");
            ValidateTraits(state.Traits);
            ValidateCareerRequests(state.Careers);
        }

        private static List<AppliedSimState> ApplySimStates(SaveRecords records, IEnumerable<SimStateChange> requests,
            Dictionary<string, TrayImport> imports, Dictionary<Guid, ulong> addedMembers, HashSet<Tuple<string, ulong, ulong>> touched)
        {
            var applied = new List<AppliedSimState>();
            foreach (var request in requests)
            {
                ulong id = ResolveSocialSim(request.Sim, imports, addedMembers);
                var sim = RequireHousedSim(records, id);
                Reserve(touched, "심 상태", id);
                var expected = new AppliedSimState { Id = id };
                applied.Add(expected);
                if (request.Careers != null && request.AgeStage.HasValue)
                    ApplyCareers(records, sim, request.Careers.Where(item => item.Remove).ToArray(), expected);
                ApplyLifeStage(records, sim, request.AgeStage, expected);
                ApplyCareers(records, sim, request.Careers == null || !request.AgeStage.HasValue ?
                    request.Careers : request.Careers.Where(item => !item.Remove).ToArray(), expected);
                ApplyTraits(records, sim, request.Traits, expected);
                ApplySchoolEnrollment(records, sim, request.SchoolDroppedOut, expected);
                ApplySchoolGrade(records, sim, request.SchoolGrade, expected);
                if (request.ElapsedDays.HasValue)
                {
                    var initial = SnapshotSimState(sim);
                    if (!initial.MaxElapsedDays.HasValue || request.ElapsedDays.Value > initial.MaxElapsedDays.Value)
                        throw KinshipProblem("현재 나이 단계에서 설정할 수 있는 경과 일수 범위를 벗어났습니다.",
                            "The requested days are outside the supported range for this life stage.");
                    sim.SetFloat(13, request.ElapsedDays.Value);
                    sim.SetNumber(71, 0, 0);
                    expected.Age = request.ElapsedDays.Value;
                }
                var motives = request.Motives ?? new SimMotiveChange[0];
                if (motives.Length == 0 && !request.MoodPresetId.HasValue)
                {
                    ApplyOccultState(records, sim, request.OccultType, expected);
                    continue;
                }
                var tracker = EnsureChild(EnsureChild(sim, 30), 2);
                foreach (var edit in motives)
                {
                    var row = FindStateCommodity(tracker, edit.Id);
                    if (row == null)
                    {
                        if (request.OccultType.HasValue && request.OccultType.Value != SimOccultCatalog.Human)
                            throw KinshipProblem("오컬트로 전환하는 심의 초기 욕구는 게임에서 생성됩니다. 욕구 편집은 전환 후 저장된 기록에서 할 수 있습니다.",
                                "The game initializes needs for converted occults. Edit those needs after the game has saved their records.");
                        if (!MayInitializeTrayMotives(request.Sim, sim))
                            throw KinshipProblem("이 심에게 저장된 해당 욕구 기록이 없습니다.", "This Sim does not have a saved record for the selected need.");
                        row = EditorSaveMessage.Parse(new byte[0]);
                        row.SetNumber(1, 0, edit.Id);
                        row.SetFloat(2, edit.Value);
                        tracker.AppendMessage(1, row);
                        continue;
                    }
                    if (row.SelectFields(2).IsEmpty)
                        throw KinshipProblem("이 심에게 저장된 해당 욕구 기록이 없습니다.", "This Sim does not have a saved record for the selected need.");
                    float value = row.Float(2);
                    if (!IsFiniteStateValue(value) || value < -100 || value > 100)
                        throw KinshipProblem("기존 욕구 값이 지원 범위를 벗어났습니다.", "The existing need value is outside the supported range.");
                    row.SetFloat(2, edit.Value);
                }
                if (request.MoodPresetId.HasValue)
                {
                    ulong commodityId = SimStateCatalog.Moods.Single(option => option.Id == request.MoodPresetId.Value).CommodityId;
                    var row = FindStateCommodity(tracker, commodityId);
                    if (row == null)
                    {
                        row = EditorSaveMessage.Parse(new byte[0]);
                        row.SetNumber(1, 0, commodityId);
                        row.SetFloat(2, MoodletDurationMinutes);
                        row.SetNumber(3, 0, 1);
                        tracker.AppendMessage(1, row);
                    }
                    else
                    {
                        row.SetFloat(2, MoodletDurationMinutes);
                        row.SetNumber(3, 0, 1);
                    }
                }
                expected.Commodities = tracker.Serialize();
                ApplyOccultState(records, sim, request.OccultType, expected);
            }
            return applied;
        }

        private static bool MayInitializeTrayMotives(SocialSimReference endpoint, EditorSaveMessage sim)
        {
            if (endpoint.TrayFile == null && endpoint.DraftMemberId == Guid.Empty) return false;
            var attributes = sim.Message(30);
            var occult = OptionalChild(attributes, 17);
            ulong occultTypes = occult == null ? 0 : occult.Number(1, 0) | occult.Number(2, 0) | occult.Number(4, 0);
            if (occult != null && occult.Messages(3).Any(form => form.Number(1, 0) > 1)) return false;
            var traits = OptionalChild(attributes, 10);
            return SimStateCatalog.CanSetTrayInitialMotives(sim.Number(8, 0), sim.Number(60, 0), occultTypes,
                traits == null ? Enumerable.Empty<ulong>() : traits.VarintList(1));
        }

        private static EditorSaveMessage FindStateCommodity(EditorSaveMessage tracker, ulong id)
        {
            var rows = tracker.Messages(1).Where(row => row.Number(1, 0, true) == id).Take(2).ToArray();
            if (rows.Length > 1)
                throw KinshipProblem("같은 욕구 또는 무드렛이 중복 저장되어 있습니다.", "This need or moodlet has conflicting duplicate records.");
            return rows.SingleOrDefault();
        }

        private static void VerifySimStates(SaveRecords records, IEnumerable<AppliedSimState> applied)
        {
            foreach (var edit in applied)
            {
                var sim = RequireHousedSim(records, edit.Id, edit.DeathTracker != null);
                var tracker = OptionalChild(sim.Message(30), 2);
                if ((edit.Age.HasValue && (sim.Float(13) != edit.Age.Value || sim.Number(71, 0) != 0)) ||
                    (edit.Commodities != null && (tracker == null || !edit.Commodities.SequenceEqual(tracker.Serialize()))))
                    throw KinshipProblem("새 세이브에서 심 상태를 다시 읽은 결과가 일치하지 않습니다.",
                        "The Sim state did not match after re-reading the new save.");
                VerifyLifeStage(sim, edit);
                if (edit.LifeStageCareers != null &&
                    !sim.Message(30, true).Message(12, true).Serialize().SequenceEqual(edit.LifeStageCareers))
                    throw CareerProblem("설정한 직업 정보를 다시 읽을 수 없습니다.",
                        "The saved career tracker does not match the requested changes.");
                VerifyTraits(records, sim, edit);
                VerifyOccultState(sim, edit);
            }
        }
    }
}
