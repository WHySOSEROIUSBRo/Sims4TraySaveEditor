using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class CareerChoice
    {
        public readonly ulong CareerId, TrackId, LevelId, AgeMask, CompanyNameHash, DailyPay, ShiftType;
        public readonly int CareerLevel, UserLevel;
        public readonly bool CanFollow, CanEdit, IsOccupation;
        internal readonly bool PlayerVisible;
        public readonly string KoreanCareer, EnglishCareer, KoreanTrack, EnglishTrack, KoreanRank, EnglishRank;
        public readonly string Pack, Category, TuningName;

        internal CareerChoice(ulong careerId, ulong trackId, ulong levelId, ulong ageMask, ulong companyNameHash,
            ulong dailyPay, ulong shiftType, int careerLevel, int userLevel, bool canFollow, bool canEdit,
            bool occupation, bool playerVisible, string koreanCareer, string englishCareer, string koreanTrack,
            string englishTrack, string koreanRank, string englishRank, string pack, string category, string tuningName)
        {
            CareerId = careerId; TrackId = trackId; LevelId = levelId; AgeMask = ageMask;
            CompanyNameHash = companyNameHash; DailyPay = dailyPay; ShiftType = shiftType;
            CareerLevel = careerLevel; UserLevel = userLevel;
            CanFollow = canFollow; CanEdit = canEdit; IsOccupation = occupation; PlayerVisible = playerVisible;
            KoreanCareer = koreanCareer; EnglishCareer = englishCareer; KoreanTrack = koreanTrack;
            EnglishTrack = englishTrack; KoreanRank = koreanRank; EnglishRank = englishRank;
            Pack = pack; Category = category; TuningName = tuningName;
        }
    }

    internal static class CareerCatalog
    {
        private static readonly IReadOnlyList<CareerChoice> Rows = Array.AsReadOnly(CareerCatalogData.Rows);
        private static readonly Dictionary<Tuple<ulong, ulong, int>, CareerChoice> ByDisplayedRank =
            Rows.ToDictionary(row => Tuple.Create(row.CareerId, row.TrackId, row.UserLevel));
        private static readonly Dictionary<Tuple<ulong, ulong, int>, CareerChoice> ByNativeRank =
            Rows.ToDictionary(row => Tuple.Create(row.CareerId, row.TrackId, row.CareerLevel));
        private static readonly HashSet<ulong> ProtectedCareers = new HashSet<ulong>(Rows.Where(
            row => row.Category == "School" || row.Category == "UniversityCourse" || row.Category == "Volunteer")
            .Select(row => row.CareerId));
        private static readonly Lazy<string> GameRoot = new Lazy<string>(WorldMapData.FindInstallation);

        internal static IReadOnlyList<CareerChoice> Choices(ulong age)
        {
            if (age == 0 || (age & (age - 1)) != 0) return new CareerChoice[0];
            return Rows.Where(row => row.PlayerVisible && (row.AgeMask & age) != 0 && IsInstalled(row)).ToArray();
        }

        internal static bool TryGet(ulong careerId, ulong trackId, int userLevel, out CareerChoice choice)
        {
            return ByDisplayedRank.TryGetValue(Tuple.Create(careerId, trackId, userLevel), out choice);
        }

        internal static bool TryGetNative(ulong careerId, ulong trackId, int careerLevel, out CareerChoice choice)
        {
            return ByNativeRank.TryGetValue(Tuple.Create(careerId, trackId, careerLevel), out choice);
        }

        internal static bool IsInstalled(CareerChoice choice)
        {
            return choice != null && (String.IsNullOrEmpty(choice.Pack) ||
                (GameRoot.Value != null && File.Exists(Path.Combine(GameRoot.Value, choice.Pack, "SimulationFullBuild0.package"))));
        }

        internal static bool IsProtectedCareer(ulong careerId)
        {
            return ProtectedCareers.Contains(careerId);
        }
    }
}
