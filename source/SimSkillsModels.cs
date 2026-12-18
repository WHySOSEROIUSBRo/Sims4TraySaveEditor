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
        internal Action RefreshSkillOptions;
        internal Action RefreshCareerOptions;
        internal Action RefreshSchoolOptions;
        internal readonly List<SimSkillsSkill> Skills = new List<SimSkillsSkill>();
        internal ulong[] LearnableSkills = new ulong[0];
        internal readonly List<SimSkillsTrait> TraitItems = new List<SimSkillsTrait>();
        internal readonly List<SimSkillsTraitOption> TraitChoices = new List<SimSkillsTraitOption>();
        internal readonly List<SimSkillsStateField> State = new List<SimSkillsStateField>();
        internal readonly List<SimSkillsCareer> Careers = new List<SimSkillsCareer>();
        internal CareerChoice[] CareerChoices = new CareerChoice[0];
        internal string CareerAdditionBlockedReason;
        internal bool CareerDataLoaded;
        internal SimSkillsSchool School;

        internal void ProjectSchoolTrait()
        {
            var item = TraitItems.Find(trait => trait.Id == SimSchoolCatalog.DropoutTrait);
            if (School == null || !School.Visible || School.IsElementary || !School.Value.HasValue) {
                if (item != null && item.ManagedBySchool) item.Present = item.OriginalPresent;
                return;
            }
            if (item == null && School.Value.Value) {
                item = new SimSkillsTrait { Id = SimSchoolCatalog.DropoutTrait,
                    ManagedBySchool = true };
                TraitItems.Add(item);
            }
            if (item == null) return;
            item.ManagedBySchool = true;
            item.Name = EditorLocale.Text("고등학교 중퇴자", "High School Dropout");
            item.CanRemove = false;
            item.Present = School.Value.Value;
            item.BlockReason = EditorLocale.Text("고등학교 상태에 맞춰 자동으로 관리됩니다.",
                "Managed automatically by the high school enrollment setting.");
        }

        internal string DisplayName {
            get {
                string name = (FirstName + " " + LastName).Trim();
                return String.IsNullOrWhiteSpace(name) ? EditorLocale.Text("이름 없음", "Unnamed Sim") : name;
            }
        }
    }

    internal sealed class SimSkillsSchool
    {
        internal bool? Original, Value;
        internal bool Visible, CanEdit;
        internal string Grade, BlockReason, OtherExitLabel;
        internal bool IsElementary, GradeCanEdit;
        internal int? OriginalGrade, GradeLevel;
        internal int[] AvailableGrades = new int[0];
        internal string GradeBlockedReason;
        internal bool Changed { get { return Visible && Original != Value; } }
        internal bool GradeChanged { get { return Visible && Value != true && GradeLevel.HasValue && OriginalGrade != GradeLevel; } }
    }

    internal sealed class SimSkillsCareer
    {
        internal ulong CareerId, OriginalTrackId, TrackId;
        internal int? OriginalLevel, Level;
        internal bool CanEdit, IsOccupation;
        internal string OriginalName, BlockReason;

        internal bool Changed { get { return OriginalLevel != Level ||
            (Level.HasValue && OriginalTrackId != TrackId); } }
    }

    internal sealed class SimSkillsTrait
    {
        internal ulong Id;
        internal string Name, BlockReason;
        internal bool CanRemove, Present, OriginalPresent;
        internal bool ManagedBySchool;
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
        internal bool CanEdit, IsMotive, BrowseOptions;
        internal readonly List<SimSkillsStateOption> Options = new List<SimSkillsStateOption>();
    }

    internal sealed class SimSkillsStateOption
    {
        internal decimal Value;
        internal string Label, BlockReason;
        public override string ToString() { return Label; }
    }
}
