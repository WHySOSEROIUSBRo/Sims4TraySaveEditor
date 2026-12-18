using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace SimsTrayPlanner
{
    internal static class EditorFeatures
    {
        public static bool ExistingMoves { get { return true; } }
        public static bool SkillEdits { get { return true; } }
    }

    internal static class EditorLabels
    {
        internal static Task PrepareTraits(string profile) { return TraitCatalog.Prepare(profile); }
        internal static Task PrepareInstalledTraits() { return TraitCatalog.PrepareInstalled(); }

        internal static string Trait(ulong id)
        {
            string label;
            return TraitCatalog.TryGetName(id, EditorLocale.English, out label)
                ? label : EditorLocale.Text("이름 미확인 · 특성 ", "Unidentified trait · ") + id.ToString(CultureInfo.InvariantCulture);
        }

        internal static string OccultSpecies(ulong types)
        {
            if ((types & ~1UL) == 0) return null;
            var names = new List<string>();
            if ((types & 2) != 0) names.Add(EditorLocale.Text("외계인", "Alien"));
            if ((types & 4) != 0) names.Add(EditorLocale.Text("뱀파이어", "Vampire"));
            if ((types & 8) != 0) names.Add(EditorLocale.Text("인어", "Mermaid"));
            if ((types & 16) != 0) names.Add(EditorLocale.Text("마법사", "Spellcaster"));
            if ((types & 32) != 0) names.Add(EditorLocale.Text("늑대인간", "Werewolf"));
            if ((types & 64) != 0) names.Add(EditorLocale.Text("요정", "Fairy"));
            ulong unknownTypes = types & ~127UL;
            if (unknownTypes != 0) names.Add(EditorLocale.Format("미확인 오컬트 0x{0:X}", "Unknown occult 0x{0:X}", unknownTypes));
            return String.Join(" · ", names);
        }

        internal static string SimOccultSpecies(SavedSim sim)
        {
            string ghost = SimOccultCatalog.GhostLabel(sim);
            string occult = OccultSpecies(sim.OccultTypes | sim.PendingOccultType);
            if (ghost != null && occult != null) return ghost + " · " + occult;
            return ghost ?? occult;
        }

        internal static string Skill(ulong id)
        {
            string label;
            return SkillCatalog.TryGetName(id, EditorLocale.English, out label)
                ? label : EditorLocale.Text("기술 ID ", "Skill ID ") + id.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool TryGetSkillLevel(ulong tuningId, float rawXp, out int level, out int maxLevel)
        {
            return SkillCatalog.TryGetLevel(tuningId, rawXp, out level, out maxLevel);
        }

        internal static bool TryGetSkillXpForLevel(ulong tuningId, int level, out float rawXp)
        {
            return SkillCatalog.TryGetLevelStart(tuningId, level, out rawXp);
        }

        internal static string DescribeSkill(ulong tuningId, float? rawXp)
        {
            int level, maximum;
            return rawXp.HasValue && TryGetSkillLevel(tuningId, rawXp.Value, out level, out maximum)
                ? EditorLocale.Format("{0} · 레벨 {1}", "{0} · Level {1}", Skill(tuningId), level)
                : Skill(tuningId);
        }

        internal static string DescribeSkillChange(ulong tuningId, float? before, float? after, bool removed)
        {
            string result = removed ? EditorLocale.Text("삭제 예정", "Removal queued") : SkillValue(tuningId, after);
            return EditorLocale.Format("{0} · 변경 전 {1} → 변경 후 {2}", "{0} · Before {1} → After {2}",
                Skill(tuningId), SkillValue(tuningId, before), result);
        }

        private static string SkillValue(ulong tuningId, float? rawXp)
        {
            if (!rawXp.HasValue) return EditorLocale.Text("XP 미확인", "XP unknown");
            string xp = rawXp.Value.ToString("R", CultureInfo.CurrentCulture);
            int level, maximum;
            return TryGetSkillLevel(tuningId, rawXp.Value, out level, out maximum)
                ? EditorLocale.Format("레벨 {0} (XP {1})", "level {0} (XP {1})", level, xp)
                : "XP " + xp;
        }

        internal static string Relation(ulong code)
        {
            switch (code)
            {
                case 0: return EditorLocale.Text("어머니", "Mother");
                case 1: return EditorLocale.Text("아버지", "Father");
                case 7: return EditorLocale.Text("부모", "Parent");
                case 9: return EditorLocale.Text("배우자", "Spouse");
                case 10: return EditorLocale.Text("약혼", "Fiancé / fiancée");
                default: return EditorLocale.Text("가족 관계 ", "Family relationship ") + code;
            }
        }
    }
}
