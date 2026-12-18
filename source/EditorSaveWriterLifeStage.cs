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
        internal const ulong TeenSchoolTrack = 9546;
        private static readonly HashSet<ulong> TeenCareerIds = new HashSet<ulong> {
            TeenSchoolCareer, 35157, 35218, 35219, 35220, 35221, 122818, 143285, 186513,
            199274, 208881, 260409, 273911, 276602, 276603, 276604, 276605, 277663
        };
        // Stock player careers with an explicit age test excluding teens in this save build.
        // Service roles and university course careers have extra ownership outside this tracker.
        private static readonly HashSet<ulong> AdultCareerIds = new HashSet<ulong> {
            9231, 12893, 27927, 27929, 27930, 27931, 27932, 27933, 106132, 106458, 106460, 107230,
            107255, 135201, 135363, 136115, 186159, 189135, 193202, 204960, 205662, 205686, 206791,
            207568, 207579, 207607, 208405, 208723, 208737, 208761, 208779, 208874, 217872, 219591,
            223298, 248315, 252593, 273912, 277662
        };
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
            if (sim.HasPregnancy) return PregnancyBlock();
            string issue = Check(sim.AgeFlags.Value, stage, sim.Traits);
            if (issue != null) return issue;
            if (stage == Teen && EligibleForHighSchool(sim.Traits) && TraitCatalog.HasCareerOverride(TeenSchoolCareer, TeenSchoolTrack))
                return TeenCareerProblem(TeenCareerCompatibility.ModdedSchool);
            return null;
        }

        internal static string Check(ulong from, ulong to, IEnumerable<ulong> traits)
        {
            if (from == to) return null;
            if (!IsKnownStage(from) || !IsKnownStage(to)) return Unsupported();
            var touchedAgeTraits = traits.Where(IsAgeTrait).Concat(new[] { AgeTrait(from), AgeTrait(to) });
            if (touchedAgeTraits.Any(TraitCatalog.HasOverride))
                return EditorLocale.Text("모드에서 이 나이 특성을 덮어써 변경할 수 없습니다.",
                    "A mod overrides a required age trait.");
            return null;
        }

        internal static bool EligibleForHighSchool(IEnumerable<ulong> traits)
        {
            return SimSchoolCatalog.EligibleForAutomaticEnrollment(traits);
        }

        internal enum TeenCareerCompatibility { Compatible, Unverified, SchoolConflict, ModdedSchool }

        internal static TeenCareerCompatibility ReadTeenCareerCompatibility(EditorSaveMessage sim)
        {
            ulong stage = sim.Number(8, 0);
            if (stage == Teen || !IsKnownStage(stage)) return TeenCareerCompatibility.Compatible;
            try
            {
                var attributes = sim.Message(30);
                return CheckTeenCareer(attributes == null ? null : attributes.Message(12));
            }
            catch (InvalidDataException) { return TeenCareerCompatibility.Unverified; }
        }

        internal static TeenCareerCompatibility CheckTeenCareer(EditorSaveMessage careerTracker)
        {
            if (careerTracker == null) return TeenCareerCompatibility.Compatible;
            if (careerTracker.Number(3, 0) != 0) return TeenCareerCompatibility.Unverified;
            var active = careerTracker.Messages(1).ToArray();
            var school = active.Where(career => career.Number(1, 0) == TeenSchoolCareer).Take(2).ToArray();
            if (school.Length > 1 || (school.Length == 1 && school[0].Number(2, 0) != TeenSchoolTrack))
                return TeenCareerCompatibility.SchoolConflict;
            var otherJobs = active.Where(career => !IsTeenCareer(career.Number(1, 0))).ToArray();
            if (otherJobs.GroupBy(career => career.Number(1, 0)).Any(group => group.Count() != 1) ||
                otherJobs.Any(career => CareerHistoryToPreserve(careerTracker, career) == null))
                return TeenCareerCompatibility.Unverified;
            return TeenCareerCompatibility.Compatible;
        }

        internal static bool IsTeenCareer(ulong id)
        {
            return TeenCareerIds.Contains(id) || CareerCatalog.Choices(Teen)
                .Any(choice => choice.CareerId == id && CareerCatalog.IsInstalled(choice));
        }

        internal static EditorSaveMessage CareerHistoryToPreserve(EditorSaveMessage tracker, EditorSaveMessage active)
        {
            ulong careerId = active.Number(1, 0), trackId = active.Number(2, 0);
            CareerChoice choice;
            ulong level = active.Number(4, 0);
            bool verifiedOccupation = level <= Int32.MaxValue &&
                CareerCatalog.TryGet(careerId, trackId, (int)level, out choice) &&
                choice.CanEdit && choice.IsOccupation && CareerCatalog.IsInstalled(choice) &&
                (choice.AgeMask & Teen) == 0 && (ulong)choice.CareerLevel == active.Number(3, 0);
            if ((!AdultCareerIds.Contains(careerId) && !verifiedOccupation) || trackId == 0 || TraitCatalog.HasCareerOverride(careerId, trackId) ||
                active.Number(5, 0) != 0 || active.Number(13, 1) != 0 || active.Number(14, 1) != 0 ||
                active.Number(23, 0) != 0 || active.Number(37, 0) != 0 ||
                !active.SelectFields(20, 22, 29, 32, 38, 39, 44).IsEmpty)
                return null;
            var histories = tracker.Messages(2).Where(row => row.Number(1, 0) == careerId && row.Number(2, 0) == trackId).Take(2).ToArray();
            return histories.Length == 1 ? histories[0] : null;
        }

        internal static string TeenCareerProblem(TeenCareerCompatibility compatibility)
        {
            if (compatibility == TeenCareerCompatibility.Unverified)
                return EditorLocale.Text("현재 직업·은퇴 또는 근무 상태를 청소년 단계에 유지할 수 있는지 확인되지 않았습니다.",
                    "The active career, retirement, or work session could not be verified for a teen.");
            if (compatibility == TeenCareerCompatibility.SchoolConflict)
                return EditorLocale.Text("기존 고등학교 기록이 중복되거나 학교 과정이 확인되지 않습니다.",
                    "The existing high school enrollment is duplicated or uses an unverified school track.");
            if (compatibility == TeenCareerCompatibility.ModdedSchool)
                return EditorLocale.Text("모드가 고등학교 진로나 과정을 변경해 자동으로 배정할 수 없습니다.",
                    "A mod overrides high school or its track, so it cannot be assigned automatically.");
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
        private static void ApplyLifeStage(SaveRecords records, EditorSaveMessage sim, ulong? stage, AppliedSimState expected)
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

            var careerTracker = OptionalChild(attributes, 12);
            // Keep jobs that remain valid for the selected age. End verified, idle adult jobs
            // on conversion to teen using the matching native history instead of deleting it.
            if (current == SimLifeStageCatalog.Teen)
            {
                if (careerTracker != null)
                {
                    var gameplay = OptionalChild(records.Root.Message(2), 8);
                    ulong now = gameplay == null ? 0 : gameplay.Number(1, 0);
                    foreach (var school in careerTracker.Messages(1)
                        .Where(career => career.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer).ToArray())
                        careerTracker.RemoveMessage(1, school);
                    // Age-specific stock part-time jobs can have separate teen and adult
                    // tunings. End an incompatible idle job and retain its actual history.
                    foreach (var job in careerTracker.Messages(1).ToArray())
                    {
                        CareerChoice choice;
                        ulong displayedLevel = job.Number(4, 0);
                        if (displayedLevel > Int32.MaxValue ||
                            !CareerCatalog.TryGet(job.Number(1, 0), job.Number(2, 0), (int)displayedLevel, out choice) ||
                            !choice.IsOccupation || (choice.AgeMask & stage.Value) != 0)
                            continue;
                        if (!TryReadEditableCareer(job, out choice))
                            throw CareerProblem("나이를 변경하기 전에 진행 중이거나 확인되지 않은 직업을 종료해 주세요.",
                                "End the active or unverified occupation before changing the Sim's life stage.");
                        UpdateCareerHistory(careerTracker, job, choice, now, true);
                        careerTracker.RemoveMessage(1, job);
                    }
                    expected.LifeStageCareers = careerTracker.Serialize();
                }
            }
            else if (stage.Value == SimLifeStageCatalog.Teen)
            {
                bool eligible = SimLifeStageCatalog.EligibleForHighSchool(traits);
                var compatibility = eligible && TraitCatalog.HasCareerOverride(SimLifeStageCatalog.TeenSchoolCareer, SimLifeStageCatalog.TeenSchoolTrack)
                    ? SimLifeStageCatalog.TeenCareerCompatibility.ModdedSchool : SimLifeStageCatalog.CheckTeenCareer(careerTracker);
                string careerProblem = SimLifeStageCatalog.TeenCareerProblem(compatibility);
                if (careerProblem != null) throw new InvalidDataException(careerProblem);
                if (eligible && careerTracker == null) careerTracker = EnsureChild(attributes, 12);
                if (careerTracker != null)
                {
                    var gameplay = OptionalChild(records.Root.Message(2), 8);
                    ulong now = gameplay == null ? 0 : gameplay.Number(1, 0);
                    foreach (var career in careerTracker.Messages(1).Where(career => !SimLifeStageCatalog.IsTeenCareer(career.Number(1, 0))).ToArray())
                    {
                        var history = SimLifeStageCatalog.CareerHistoryToPreserve(careerTracker, career);
                        if (history == null) throw new InvalidDataException(
                            SimLifeStageCatalog.TeenCareerProblem(SimLifeStageCatalog.TeenCareerCompatibility.Unverified));
                        history.SetNumber(3, 0, career.Number(3, 0)); // Level within this track.
                        history.SetNumber(4, 0, career.Number(4, 0)); // Displayed level across tracks.
                        history.SetNumber(5, 0, now);
                        history.SetNumber(6, 0, Math.Max(history.Number(6, 0), career.Number(4, 0)));
                        history.SetNumber(7, 0, career.Number(21, 0));
                        history.SetNumber(12, 0, career.Number(33, 0));
                        careerTracker.RemoveMessage(1, career);
                    }
                    var school = careerTracker.Messages(1)
                        .SingleOrDefault(career => career.Number(1, 0) == SimLifeStageCatalog.TeenSchoolCareer);
                    if (eligible && school == null) careerTracker.AppendMessage(1, NewHighSchoolEnrollment(now, traits));
                    else if (!eligible && school != null) careerTracker.RemoveMessage(1, school);
                    expected.LifeStageCareers = careerTracker.Serialize();
                }
            }
            tracker.EditVarintMembers(1, new HashSet<ulong>(traits.Where(SimLifeStageCatalog.IsAgeTrait)),
                new[] { SimLifeStageCatalog.AgeTrait(stage.Value) });
            sim.SetNumber(8, 0, stage.Value);
            sim.SetFloat(13, 0);
            sim.SetNumber(71, 0, 0);
            expected.Age = 0;
            expected.LifeStage = stage.Value;
        }

        private static EditorSaveMessage NewHighSchoolEnrollment(ulong worldTime, IEnumerable<ulong> traits)
        {
            // Stock High School starts at grade C. Its entry modifiers can move the starting grade
            // by one level based on the elementary-school A, D or F grade trait.
            ulong gradeLevel = traits.Contains(98698UL) ? 3UL : traits.Contains(98701UL) || traits.Contains(98702UL) ? 1UL : 2UL;
            var school = EditorSaveMessage.Parse(new byte[0]);
            school.SetNumber(1, 0, SimLifeStageCatalog.TeenSchoolCareer);
            school.SetNumber(2, 0, SimLifeStageCatalog.TeenSchoolTrack);
            school.SetNumber(3, 0, gradeLevel);
            school.SetNumber(4, 0, gradeLevel + 1);
            school.SetNumber(5, 0, 0); // Has not attended a session in this enrollment.
            school.SetNumber(9, 0, 4267553291); // Stock school company name hash.
            if (worldTime != 0) school.SetNumber(17, 0, worldTime); // Career join time is in simulation ticks.
            school.SetNumber(40, 0, 1); // The standard school allows active follow on supported installations.
            return school;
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
