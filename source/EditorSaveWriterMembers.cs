using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static bool HasMemberChange(EditorSaveChange edit)
        {
            return edit.FirstName != null || edit.LastName != null || edit.SkillId.HasValue || edit.SkillXp.HasValue ||
                edit.RemoveSkill || edit.RelationEdit != SimRelationEdit.None || edit.RelationTargetId.HasValue;
        }

        private static void ValidateMemberRequest(EditorSaveChange edit, bool tray)
        {
            if (edit == null || edit.Social != null || edit.FamilyRelation != null || edit.TrayMember != null ||
                edit.MemberRemoval != null || edit.TrayExcludedSimIds != null || edit.PlayStart != null ||
                !edit.SimId.HasValue || edit.SimId == 0 || !HasMemberChange(edit) ||
                (tray && (edit.HouseholdId != 0 || edit.ZoneId.HasValue || edit.EvictZoneId.HasValue || edit.Funds.HasValue ||
                    edit.HouseholdName != null || edit.Description != null || edit.TrayPath != null ||
                    edit.TrayExpectedSha256 != null || edit.TrayMemberEdits != null)))
                throw new InvalidDataException("편집할 가구원의 심 ID가 올바르지 않습니다.");
            if (!Enum.IsDefined(typeof(SimRelationEdit), edit.RelationEdit) || SpecialFamilyLinks.IsSpecial(edit.RelationEdit) ||
                (edit.RelationEdit != SimRelationEdit.None) != edit.RelationTargetId.HasValue ||
                edit.RelationTargetId == 0 || (edit.RelationTargetId.HasValue && edit.RelationTargetId == edit.SimId))
                throw new InvalidDataException("가족 관계를 변경할 두 심을 확인할 수 없습니다.");
            if (edit.SkillId.HasValue || edit.SkillXp.HasValue || edit.RemoveSkill)
            {
                float limit;
                if (!edit.SkillId.HasValue || edit.RemoveSkill == edit.SkillXp.HasValue || !TryGetSkillLimit(edit.SkillId.Value, out limit))
                    throw KinshipProblem("레벨 범위를 확인한 기술만 편집할 수 있습니다.", "Only skills with verified levels can be edited.");
                if (edit.SkillXp.HasValue && (Single.IsNaN(edit.SkillXp.Value) || Single.IsInfinity(edit.SkillXp.Value) ||
                    edit.SkillXp.Value < 0 || edit.SkillXp.Value > limit))
                    throw new InvalidDataException("기술 경험치가 해당 기술의 레벨 범위를 벗어났습니다.");
            }
            ValidateText(edit.FirstName, false);
            ValidateText(edit.LastName, true);
        }

        private static EditorSaveChange RemapTrayMemberEdit(EditorSaveChange edit, TrayImport imported)
        {
            ulong simId, relativeId = 0;
            if (!imported.SimIdMap.TryGetValue(edit.SimId.Value, out simId) || (edit.RelationTargetId.HasValue &&
                !imported.SimIdMap.TryGetValue(edit.RelationTargetId.Value, out relativeId)))
                throw new InvalidDataException("Tray 편집에 지정된 심이 선택한 가구에 들어 있지 않습니다.");
            return new EditorSaveChange { HouseholdId = imported.HouseholdId, SimId = simId,
                FirstName = edit.FirstName, LastName = edit.LastName, SkillId = edit.SkillId, SkillXp = edit.SkillXp,
                RemoveSkill = edit.RemoveSkill, RelationEdit = edit.RelationEdit,
                RelationTargetId = relativeId == 0 ? (ulong?)null : relativeId };
        }

        private static void ApplyMemberEdits(SaveRecords records, IEnumerable<EditorSaveChange> changes,
            HashSet<Tuple<string, ulong, ulong>> touched)
        {
            foreach (var edit in changes)
            {
                ulong simId = edit.SimId.Value;
                EditorSaveMessage sim = Find(records.Sims, simId, "심");
                if (sim.Number(4, 1) != edit.HouseholdId)
                    throw new InvalidDataException("선택한 심이 지정한 가구에 속하지 않습니다.");
                if (edit.FirstName != null || edit.LastName != null)
                    EditSimName(records, sim, edit, touched);
                if (edit.SkillId.HasValue)
                {
                    Reserve(touched, "기술", simId, edit.SkillId.Value);
                    var attributes = sim.Message(30);
                    var tracker = OptionalChild(attributes, 13);
                    var skill = SkillsWithId(tracker, edit.SkillId.Value).SingleOrDefault();
                    if (skill == null)
                    {
                        if (edit.RemoveSkill)
                            throw KinshipProblem("해제할 기술 기록이 없습니다.", "There is no saved skill to remove.");
                        AddMemberSkill(sim, attributes, edit);
                        continue;
                    }
                    float current = skill.Float(2);
                    if (Single.IsNaN(current) || Single.IsInfinity(current) || current < 0)
                        throw new InvalidDataException("기존 기술 경험치 값이 올바르지 않습니다.");
                    if (edit.RemoveSkill) tracker.RemoveMessage(1, skill);
                    else
                    {
                        skill.SetFloat(2, edit.SkillXp.Value);
                        float levelOne;
                        if (SkillCatalog.TryGetLevelStart(edit.SkillId.Value, 1, out levelOne) && (current >= levelOne) != (edit.SkillXp.Value >= levelOne))
                            skill.SetNumber(3, 0, edit.SkillXp.Value >= levelOne ? 1UL : 0UL);
                    }
                }
            }
            var relations = changes.Where(edit => edit.RelationEdit != SimRelationEdit.None).ToList();
            if (relations.Count != 0) ApplyRelationships(records, relations, touched);
        }

        private static void AddMemberSkill(EditorSaveMessage sim, EditorSaveMessage attributes, EditorSaveChange edit)
        {
            var death = OptionalChild(attributes, 7);
            int level, maximum;
            if (sim.Number(60, 0) > 1 || (death != null && death.Number(1, 0) != 0) ||
                !SkillCatalog.CanLearn(edit.SkillId.Value, sim.Number(8, 0)) ||
                !SkillCatalog.TryGetLevel(edit.SkillId.Value, edit.SkillXp.Value, out level, out maximum) || level == 0)
                throw KinshipProblem("이 심의 나이, 종족 또는 설치된 팩에서는 해당 기술을 새로 추가할 수 없습니다.",
                    "This skill cannot be added for this Sim’s age, species or installed packs.");
            var tracker = EnsureChild(EnsureChild(sim, 30), 13);
            var skill = EditorSaveMessage.Parse(new byte[0]);
            skill.SetNumber(1, 0, edit.SkillId.Value);
            skill.SetFloat(2, edit.SkillXp.Value);
            tracker.AppendMessage(1, skill);
        }

        private static List<EditorSaveMessage> SkillsWithId(EditorSaveMessage tracker, ulong skillId)
        {
            var matches = tracker == null ? new List<EditorSaveMessage>() :
                tracker.Messages(1).Where(row => row.Number(1, 0, true) == skillId).ToList();
            if (matches.Count > 1) throw new InvalidDataException("가구원에게 중복 기술 기록이 있습니다.");
            return matches;
        }

        private static EditorSaveMessage OptionalChild(EditorSaveMessage row, int field)
        {
            return row == null ? null : row.Message(field);
        }

        private static EditorSaveMessage EnsureChild(EditorSaveMessage row, int field)
        {
            if (row.Message(field) == null) row.SetMessage(field, EditorSaveMessage.Parse(new byte[0]));
            return row.Message(field, true);
        }

        private static EditorSaveMessage SlotGameplay(SaveRecords records)
        {
            return records.Root.Message(2, true).Message(8);
        }

        private static EditorSaveMessage FamilyTree(SaveRecords records)
        {
            return OptionalChild(OptionalChild(SlotGameplay(records), 62), 1);
        }

        private sealed class NameMirror
        {
            public EditorSaveMessage Row;
            public int First, Last;
        }

        private static List<NameMirror> NameMirrors(SaveRecords records, ulong simId)
        {
            var matches = new List<NameMirror>();
            var tree = FamilyTree(records);
            if (tree != null) matches.AddRange(tree.Messages(1).Where(row => row.Number(1, 0) == simId)
                .Select(row => new NameMirror { Row = row, First = 2, Last = 3 }));
            var legacy = records.Root.Message(16);
            if (legacy != null) matches.AddRange(legacy.Messages(1).Where(row => row.Number(2, 0) == simId)
                .Select(row => new NameMirror { Row = row, First = 4, Last = 5 }));
            return matches;
        }

        private static bool CanRenameSim(SaveRecords records, EditorSaveMessage sim, ulong simId)
        {
            string first = sim.Text(5), last = sim.Text(6) ?? String.Empty;
            if (String.IsNullOrWhiteSpace(first) || (sim.Text(6) == null && (sim.Number(49, 0) != 0 || sim.Number(56, 0) != 0)))
                return false;
            var mirrors = NameMirrors(records, simId);
            return mirrors.GroupBy(mirror => mirror.First).All(group => group.Count() == 1) && mirrors.All(mirror =>
                (mirror.First != 2 || (mirror.Row.Message(5) == null && mirror.Row.Number(9, 0) == 0)) &&
                (mirror.Row.Text(mirror.First) == null || mirror.Row.Text(mirror.First) == first) &&
                (mirror.Row.Text(mirror.Last) == null || mirror.Row.Text(mirror.Last) == last));
        }

        private static void EditSimName(SaveRecords records, EditorSaveMessage sim, EditorSaveChange edit,
            HashSet<Tuple<string, ulong, ulong>> touched)
        {
            ulong simId = edit.SimId.Value;
            if (!CanRenameSim(records, sim, simId))
                throw new InvalidDataException("이 심의 이름과 가계도에 저장된 별도 표시명을 함께 바꿀 수 없습니다.");
            var mirrors = NameMirrors(records, simId);
            sim.RemoveNumber(49, 0); // Writing a literal name replaces the whole-name translation override.
            if (edit.FirstName != null)
            {
                Reserve(touched, "이름", simId);
                sim.SetText(5, edit.FirstName);
                sim.RemoveNumber(55, 0);
                foreach (var mirror in mirrors) mirror.Row.SetText(mirror.First, edit.FirstName);
            }
            if (edit.LastName != null)
            {
                Reserve(touched, "성", simId);
                sim.SetText(6, edit.LastName);
                sim.RemoveNumber(56, 0);
                foreach (var mirror in mirrors) mirror.Row.SetText(mirror.Last, edit.LastName);
            }
        }

        private static void VerifyMemberEdits(SaveRecords records, IEnumerable<EditorSaveChange> edits)
        {
            foreach (var edit in edits)
            {
                ulong simId = edit.SimId.Value;
                var sim = records.Sims[simId];
                if (sim.Number(4, 1) != edit.HouseholdId)
                    throw new InvalidDataException("편집한 심의 소속 가구를 다시 확인할 수 없습니다.");
                if (edit.FirstName != null || edit.LastName != null)
                {
                    var mirrors = NameMirrors(records, simId);
                    if (sim.Number(49, 0) != 0 ||
                        (edit.FirstName != null && (sim.Text(5) != edit.FirstName || sim.Number(55, 0) != 0 ||
                            mirrors.Any(row => row.Row.Text(row.First) != edit.FirstName))) ||
                        (edit.LastName != null && (sim.Text(6) != edit.LastName || sim.Number(56, 0) != 0 ||
                            mirrors.Any(row => row.Row.Text(row.Last) != edit.LastName))))
                        throw new InvalidDataException("심 이름을 다시 읽은 결과가 변경한 값과 일치하지 않습니다.");
                }
                if (edit.SkillId.HasValue)
                {
                    var skills = SkillsWithId(OptionalChild(OptionalChild(sim, 30), 13), edit.SkillId.Value);
                    if (edit.RemoveSkill ? skills.Count != 0 : skills.Count != 1 || skills[0].Float(2) != edit.SkillXp.Value)
                        throw new InvalidDataException("기술 변경이 결과 세이브에 기록되지 않았습니다.");
                }
                if (edit.RelationEdit != SimRelationEdit.None) VerifyRelationship(records, edit);
            }
        }
    }
}
