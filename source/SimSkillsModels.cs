using System;
using System.Collections.Generic;

namespace SimsTrayPlanner
{
    internal sealed class SimSkillsMember
    {
        internal string Key, ThumbnailPath, Species, Age, FirstName, LastName;
        internal bool CanRename;
        internal Func<string> ValidateTraitChanges;
        internal Func<SimSkillsStateField, bool> StateChanged;
        internal Action RefreshTraitOptions;
        internal readonly List<SimSkillsSkill> Skills = new List<SimSkillsSkill>();
        internal ulong[] LearnableSkills = new ulong[0];
        internal readonly List<SimSkillsTrait> TraitItems = new List<SimSkillsTrait>();
        internal readonly List<SimSkillsTraitOption> TraitChoices = new List<SimSkillsTraitOption>();
        internal readonly List<SimSkillsStateField> State = new List<SimSkillsStateField>();

        internal string DisplayName {
            get {
                string name = (FirstName + " " + LastName).Trim();
                return String.IsNullOrWhiteSpace(name) ? EditorLocale.Text("이름 없음", "Unnamed Sim") : name;
            }
        }
    }

    internal sealed class SimSkillsTrait
    {
        internal ulong Id;
        internal string Name, BlockReason;
        internal bool CanRemove, Present, OriginalPresent;
    }

    internal sealed class SimSkillsTraitOption
    {
        internal ulong Id;
        internal string Name, SearchText, BlockReason;
        internal bool CanAdd, SearchOnly;
    }

    internal sealed class SimSkillsSkill
    {
        internal ulong Id;
        internal string Name;
        internal int? OriginalLevel, Level, Maximum;
        internal bool Removed, IsNew;
        internal bool CanEdit { get { return (IsNew || OriginalLevel.HasValue) && Maximum.HasValue; } }
    }

    internal sealed class SimSkillsStateField
    {
        internal string Key, Label, Group, DisplayValue;
        internal string BlockReason;
        internal decimal? Original, Value;
        internal decimal Minimum, Maximum, Increment;
        internal bool CanEdit, IsMotive;
        internal readonly List<SimSkillsStateOption> Options = new List<SimSkillsStateOption>();
    }

    internal sealed class SimSkillsStateOption
    {
        internal decimal Value;
        internal string Label, BlockReason;
        public override string ToString() { return Label; }
    }
}
