using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SimsTrayPlanner
{
    internal sealed class SavedMemberRemoval
    {
        public ulong HouseholdId, SimId;
    }

    internal static partial class EditorSaveWriter
    {
        private sealed class SavedMemberSplit
        {
            public ulong OldHousehold, NewHousehold, SimId, OldZone;
            public byte[] Household, Sim, Genealogy;
        }

        private static InvalidDataException SplitError(string korean, string english)
        {
            return new InvalidDataException(EditorLocale.Text(korean, english));
        }

        private static void ValidateMemberRemoval(EditorSaveChange change)
        {
            if (change.MemberRemoval.HouseholdId == 0 || change.MemberRemoval.SimId == 0 ||
                change.HouseholdId != 0 || change.SimId.HasValue || change.Funds.HasValue || change.ZoneId.HasValue ||
                change.EvictZoneId.HasValue || HasMemberChange(change) || change.HouseholdName != null || change.Description != null ||
                change.TrayPath != null || change.TrayExpectedSha256 != null || change.TrayMemberEdits != null ||
                change.TrayMember != null || change.Social != null || change.FamilyRelation != null)
                throw SplitError("가구원 분리에는 원래 가구와 분리할 심을 지정해 주세요.",
                    "Select the source household and the Sim to move out in a separate change.");
        }

        private static bool CanLiveAlone(EditorSaveMessage sim)
        {
            ulong age = sim.Number(8, 0), species = sim.Number(60, 0);
            return (species == 0 || species == 1) && (age == 8 || age == 16 || age == 32 || age == 64);
        }

        private static List<SavedMemberSplit> SplitSavedMembers(SaveRecords records, byte[] save, HashSet<ulong> reserved,
            IEnumerable<SavedMemberRemoval> changes, IEnumerable<EvictionRecord> evictions, IEnumerable<MoveRecord> moves)
        {
            var result = new List<SavedMemberSplit>();
            using (var random = RandomNumberGenerator.Create())
            foreach (var batch in changes.GroupBy(change => change.HouseholdId))
            {
                ulong oldId = batch.Key;
                var source = Find(records.Families, oldId, "가구원 분리 대상 가구");
                ulong zoneId = source.Number(4, 1);
                if (zoneId == 0 || evictions.Any(eviction => eviction.Household == oldId))
                    throw SplitError("저장된 주거 부지에 거주하는 가구의 심만 개별 분리할 수 있습니다.",
                        "Only Sims from a household with a verified residential lot can move out individually.");
                EvictionPlan plan = PlanEviction(records, oldId, zoneId);
                var removalIds = batch.Select(change => change.SimId).ToArray();
                var remaining = plan.Members.Except(removalIds).ToList();
                if (removalIds.Distinct().Count() != removalIds.Length || removalIds.Any(id => !plan.Members.Contains(id)))
                    throw SplitError("분리할 심이 해당 가구의 명단에 없거나 중복되었습니다.",
                        "A Sim selected to move out is missing or duplicated in the source household.");
                if (!remaining.Any(id => CanLiveAlone(records.Sims[id])))
                    throw SplitError("기존 가구에 청소년 이상의 사람 심을 한 명 이상 남겨 주세요.",
                        "Leave at least one human Sim who is a teen or older in the source household.");

                source.Message(11, true).SetFixedIds(1, remaining);
                if (removalIds.Contains(source.Number(9, 1))) source.SetNumber(9, 1, remaining.First(id => CanLiveAlone(records.Sims[id])));
                foreach (ulong simId in removalIds)
                {
                    var sim = records.Sims[simId];
                    var gameplay = sim.Message(47, true);
                    ulong currentZone = sim.Number(2, 1), revision = sim.Number(31, 0);
                    if (!CanLiveAlone(sim) || (currentZone != 0 && !plan.AtFormerHome.Contains(simId)) ||
                        (currentZone == 0 && sim.Number(3, 0) != 0) || revision >= UInt32.MaxValue ||
                        !IsEmptyRecord(sim.Message(37)) || !IsEmptyRecord(gameplay.Message(6)) ||
                        gameplay.Number(33, 1) != 0 || gameplay.Number(34, 0) != 0 ||
                        (gameplay.Number(19, 1) != 0 && gameplay.Number(19, 1) != oldId))
                        throw SplitError("진행 중인 외출·활동이 없고 단독으로 살 수 있는 청소년 이상 심만 미입주 가구로 분리할 수 있습니다.",
                            "Only Sims who can live alone and are not visiting another lot or in an active situation can move out individually.");

                    ulong newId = TrayImport.ReserveId(random, zoneId & 0xffff000000000000UL, save, new byte[0], reserved);
                    string name = String.IsNullOrWhiteSpace(source.Text(3)) ? sim.Text(5) : source.Text(3);
                    if (String.IsNullOrWhiteSpace(name)) name = EditorLocale.Text("새 가구", "New household");
                    name += EditorLocale.Text(" (분리)", " (moved out)");
                    var newHousehold = EditorSaveMessage.Parse(new byte[0]);
                    newHousehold.SetNumber(1, 1, source.Number(1, 1, true));
                    newHousehold.SetNumber(2, 1, newId);
                    newHousehold.SetText(3, name);
                    newHousehold.SetNumber(4, 1, 0);
                    newHousehold.SetNumber(5, 0, 0);
                    newHousehold.SetBytes(6, new byte[0]);
                    var roster = EditorSaveMessage.Parse(new byte[0]);
                    roster.SetFixedIds(1, new[] { simId });
                    newHousehold.SetMessage(11, roster);
                    newHousehold.SetNumber(14, 0, 1);
                    newHousehold.SetBytes(16, new byte[0]);
                    newHousehold.SetText(18, "");
                    newHousehold.SetNumber(26, 0, 0);
                    newHousehold.SetNumber(28, 0, 1);
                    newHousehold.SetNumber(31, 0, 1);
                    records.Root.AppendMessage(5, newHousehold);
                    records.Families.Add(newId, newHousehold);

                    sim.SetNumber(2, 1, 0);
                    sim.SetNumber(3, 0, 0);
                    sim.SetNumber(4, 1, newId);
                    sim.SetText(22, name);
                    sim.SetNumber(31, 0, revision + 1);
                    sim.RemoveMessage(25);
                    sim.RemoveMessage(32);
                    gameplay.RemoveMessage(1);
                    if (gameplay.Number(8, 1) != 0) gameplay.RemoveNumber(8, 1);
                    gameplay.SetNumber(19, 1, newId);
                    if (gameplay.Number(32, 0) != 0) gameplay.RemoveNumber(32, 0);

                    foreach (var move in moves.Where(move => move.Household == oldId)) move.Members.Remove(simId);
                    result.Add(new SavedMemberSplit { OldHousehold = oldId, NewHousehold = newId, SimId = simId, OldZone = zoneId,
                        Household = newHousehold.Serialize(), Sim = sim.Serialize(), Genealogy = SavedMemberTreeNode(records.Root, simId) });
                }
            }
            return result;
        }

        private static bool IsEmptyRecord(EditorSaveMessage message) { return message == null || message.IsEmpty; }

        private static byte[] SavedMemberTreeNode(EditorSaveMessage root, ulong simId)
        {
            var tree = root.Message(2);
            foreach (int field in new[] { 8, 62, 1 }) tree = tree == null ? null : tree.Message(field);
            if (tree == null) return new byte[0];
            var nodes = tree.Messages(1).Where(row => row.Number(1, 0) == simId).Take(2).ToArray();
            if (nodes.Length > 1) throw new InvalidDataException("가계도에서 분리할 심 ID가 중복됩니다.");
            return nodes.Length == 0 ? new byte[0] : nodes[0].Serialize();
        }

        private static void VerifySavedMemberSplits(SaveRecords records, IEnumerable<SavedMemberSplit> splits)
        {
            foreach (var split in splits)
            {
                var oldFamily = records.Families[split.OldHousehold];
                var newFamily = records.Families[split.NewHousehold];
                if (oldFamily.Number(4, 1) != split.OldZone || records.Zones[split.OldZone].Number(6, 1) != split.OldHousehold ||
                    VerifiedHouseholdMembers(records, oldFamily, split.OldHousehold).Contains(split.SimId) ||
                    !VerifiedHouseholdMembers(records, newFamily, split.NewHousehold).SequenceEqual(new[] { split.SimId }) ||
                    !newFamily.Serialize().SequenceEqual(split.Household) || !records.Sims[split.SimId].Serialize().SequenceEqual(split.Sim) ||
                    !SavedMemberTreeNode(records.Root, split.SimId).SequenceEqual(split.Genealogy))
                    throw SplitError("다시 읽은 세이브의 분리 가구, 원래 가구, 심 기록이 일치하지 않습니다.",
                        "The separated household, original household, and Sim did not match after re-reading the save.");
            }
        }
    }
}
