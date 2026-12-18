using System;
using System.Collections.Generic;
using System.IO;

namespace SimsTrayPlanner
{
    internal static class SkillCatalog
    {
        // The game stores cumulative skill points. These per-level costs come from
        // statistics.skill.Skill.SKILL_LEVEL_LIST in the installed official tuning.
        private static readonly float[] AdultMajor = Starts(100, 1440, 2160, 3600, 5280, 7200, 10140, 13440, 17100, 21120);
        private static readonly float[] AdultMinor = Starts(100, 1440, 2160, 3600, 5280);
        private static readonly float[] Child = Starts(100, 1000, 1680, 2350, 2619, 3150, 3410, 3690, 3970, 4230);
        private static readonly float[] Toddler = Starts(119, 180, 280, 360, 500);
        private static readonly float[] Potty = Starts(119, 280, 360);
        private static readonly float[] VampireLore = Starts(100, 240, 720, 800, 880, 240, 1040, 1260, 1350, 480, 1440, 1440, 480, 1440, 1440);

        private sealed class Definition
        {
            public readonly string Korean, English;
            public readonly float[] LevelStarts;

            public Definition(string korean, string english, float[] levelStarts)
            {
                Korean = korean;
                English = english;
                LevelStarts = levelStarts;
            }
        }

        // IDs, curve types and Korean stat names were read from the game's combined
        // simulation tuning, Skill SimData and Strings_KOR_KR.
        private static readonly Dictionary<ulong, Definition> Skills = new Dictionary<ulong, Definition> {
            { 16659, new Definition("운동", "Fitness", AdultMajor) },
            { 16695, new Definition("음료 혼합", "Mixology", AdultMajor) },
            { 16698, new Definition("코미디", "Comedy", AdultMajor) },
            { 16699, new Definition("카리스마", "Charisma", AdultMajor) },
            { 16700, new Definition("원예", "Gardening", AdultMajor) },
            { 16701, new Definition("고급 요리", "Gourmet Cooking", AdultMajor) },
            { 16702, new Definition("기타", "Guitar", AdultMajor) },
            { 16703, new Definition("프로그래밍", "Programming", AdultMajor) },
            { 16704, new Definition("손재주", "Handiness", AdultMajor) },
            { 16705, new Definition("요리", "Cooking", AdultMajor) },
            { 16706, new Definition("논리", "Logic", AdultMajor) },
            { 16707, new Definition("장난", "Mischief", AdultMajor) },
            { 16708, new Definition("그림", "Painting", AdultMajor) },
            { 16709, new Definition("피아노", "Piano", AdultMajor) },
            { 16710, new Definition("로켓 공학", "Rocket Science", AdultMajor) },
            { 16712, new Definition("비디오 게임", "Video Gaming", AdultMajor) },
            { 16713, new Definition("바이올린", "Violin", AdultMajor) },
            { 16714, new Definition("글쓰기", "Writing", AdultMajor) },
            { 16718, new Definition("창의력", "Creativity", Child) },
            { 16719, new Definition("사고력", "Mental", Child) },
            { 16720, new Definition("민첩성", "Motor", Child) },
            { 16721, new Definition("사교력", "Social", Child) },
            { 39397, new Definition("낚시", "Fishing", AdultMajor) },
            { 104198, new Definition("제빵", "Baking", AdultMajor) },
            { 105774, new Definition("사진", "Photography", AdultMinor) },
            { 111902, new Definition("판매", "Sales", AdultMinor) },
            { 111903, new Definition("직업의식", "Work Ethic", AdultMinor) },
            { 111904, new Definition("관리 기술", "Maintenance", AdultMinor) },
            { 117858, new Definition("웰빙", "Wellness", AdultMajor) },
            { 121612, new Definition("DJ 믹싱", "DJ Mixing", AdultMajor) },
            { 128145, new Definition("댄스", "Dancing", AdultMinor) },
            { 136140, new Definition("이동", "Movement", Toddler) },
            { 137811, new Definition("노래", "Singing", AdultMajor) },
            { 140170, new Definition("언어", "Communication", Toddler) },
            { 140504, new Definition("이해력", "Thinking", Toddler) },
            { 140706, new Definition("상상력", "Imagination", Toddler) },
            { 144913, new Definition("용변", "Potty", Potty) },
            { 149556, new Definition("뱀파이어학", "Vampire Lore", VampireLore) },
            { 149665, new Definition("파이프 오르간", "Pipe Organ", AdultMajor) },
            { 161190, new Definition("수의학", "Veterinarian", AdultMajor) },
            { 161220, new Definition("개 훈련", "Pet Training", AdultMinor) },
            { 179925, new Definition("스케이팅", "Skating", AdultMinor) },
            { 186703, new Definition("꽃꽂이", "Flower Arranging", AdultMajor) },
            { 192655, new Definition("미디어 제작", "Media Production", AdultMinor) },
            { 194727, new Definition("연기", "Acting", AdultMajor) },
            { 212561, new Definition("탁구", "Ping Pong", AdultMinor) },
            { 213548, new Definition("주스 퐁", "Juice Pong", AdultMinor) },
            { 217413, new Definition("로봇공학", "Robotics", AdultMajor) },
            { 221014, new Definition("연구 및 논쟁", "Research & Debate", AdultMajor) },
            { 224672, new Definition("로봇 성능 향상", "Robot Enhancement", AdultMajor) },
            { 239521, new Definition("뜨개질", "Knitting", AdultMajor) },
            { 245613, new Definition("스키", "Skiing", AdultMajor) },
            { 245639, new Definition("암벽 등반", "Rock Climbing", AdultMajor) },
            { 246054, new Definition("스노보드", "Snowboarding", AdultMajor) },
            { 255249, new Definition("영매", "Medium", AdultMinor) },
            { 259758, new Definition("십자수", "Cross-Stitch", AdultMinor) },
            { 274197, new Definition("사업가", "Entrepreneur", AdultMinor) },
            { 450214, new Definition("종이 공예", "Papercraft", AdultMajor) },
            { 452067, new Definition("양궁", "Archery", AdultMinor) },
            { 454328, new Definition("다이빙", "Diving", AdultMinor) }
        };

        private const ulong TeenToElder = 8 | 16 | 32 | 64;
        private const ulong ChildToElder = 4 | TeenToElder;
        private static readonly HashSet<ulong> ChildAndOlder = new HashSet<ulong>
            { 16699, 16706, 16707, 16709, 16712, 16713, 39397, 105774, 137811, 192655,
              217413, 239521, 255249, 259758, 450214, 452067, 454328 };
        private static readonly HashSet<ulong> ExistingOnly = new HashSet<ulong>
            { 111902, 111903, 111904, 179925, 212561, 213548, 224672 };
        private static readonly Dictionary<ulong, string> RequiredPack = new Dictionary<ulong, string> {
            { 104198, "EP01" }, { 117858, "GP02" }, { 121612, "EP02" }, { 128145, "EP02" },
            { 137811, "EP03" }, { 149556, "GP04" }, { 149665, "GP04" }, { 161190, "EP04" },
            { 161220, "EP04" }, { 186703, "EP05" }, { 192655, "EP06" }, { 194727, "EP06" },
            { 217413, "EP08" }, { 221014, "EP08" }, { 239521, "SP17" }, { 245613, "EP10" },
            { 245639, "EP10" }, { 246054, "EP10" }, { 255249, "SP18" }, { 259758, "EP11" }, { 274197, "EP12" }
        };
        private static readonly Lazy<string> GameRoot = new Lazy<string>(WorldMapData.FindInstallation);

        internal static IEnumerable<ulong> Learnable(ulong age)
        {
            foreach (ulong id in Skills.Keys)
                if (CanLearn(id, age)) yield return id;
        }

        internal static bool CanLearn(ulong id, ulong age)
        {
            Definition skill;
            if (!Skills.TryGetValue(id, out skill) || skill.LevelStarts == null || ExistingOnly.Contains(id)) return false;
            ulong ages = skill.LevelStarts == Toddler || skill.LevelStarts == Potty ? 2UL :
                skill.LevelStarts == Child ? 4UL : ChildAndOlder.Contains(id) ? ChildToElder : TeenToElder;
            if (age == 0 || (age & (age - 1)) != 0 || (age & ages) == 0) return false;
            string pack;
            return !RequiredPack.TryGetValue(id, out pack) ||
                (GameRoot.Value != null && File.Exists(Path.Combine(GameRoot.Value, pack, "SimulationFullBuild0.package")));
        }

        internal static bool TryGetName(ulong id, bool english, out string name)
        {
            Definition skill;
            if (!Skills.TryGetValue(id, out skill)) { name = null; return false; }
            name = english ? skill.English : skill.Korean;
            return true;
        }

        internal static bool TryGetLevel(ulong id, float rawXp, out int level, out int maxLevel)
        {
            level = maxLevel = 0;
            Definition skill;
            if (rawXp < 0f || Single.IsNaN(rawXp) || Single.IsInfinity(rawXp) ||
                !Skills.TryGetValue(id, out skill) || skill.LevelStarts == null) return false;
            maxLevel = skill.LevelStarts.Length - 1;
            // Take the last threshold the exact raw value reaches.
            int position = Array.BinarySearch(skill.LevelStarts, rawXp);
            level = position >= 0 ? position : ~position - 1;
            return true;
        }

        internal static bool TryGetLevelStart(ulong id, int level, out float rawXp)
        {
            rawXp = 0f;
            Definition skill;
            if (!Skills.TryGetValue(id, out skill) || skill.LevelStarts == null || level < 0 || level >= skill.LevelStarts.Length)
                return false;
            rawXp = skill.LevelStarts[level];
            return true;
        }

        private static float[] Starts(params float[] costs)
        {
            var starts = new float[costs.Length + 1];
            for (int i = 1; i < starts.Length; i++) starts[i] = starts[i - 1] + costs[i - 1];
            return starts;
        }
    }
}
