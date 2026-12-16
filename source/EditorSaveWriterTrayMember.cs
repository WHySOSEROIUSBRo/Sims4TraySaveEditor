using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class TrayMemberAddition
    {
        public Guid WorkId;
        public ulong RecipientHouseholdId, DonorSimId;
        public string RecipientTrayFile, RecipientTraySha256, DonorPath, DonorSha256;
        internal EditorSaveChange[] MemberEdits;

        internal SocialSimReference NewReference() { return new SocialSimReference { DraftMemberId = WorkId }; }

        internal void Validate()
        {
            bool saved = RecipientHouseholdId != 0;
            if (WorkId == Guid.Empty || DonorSimId == 0 || !DraftRecoveryState.IsSha256(DonorSha256) ||
                !DraftRecoveryState.IsAbsolutePath(DonorPath) || !IsTrayFileName(Path.GetFileName(DonorPath)) ||
                (saved ? RecipientTrayFile != null || RecipientTraySha256 != null :
                    !IsTrayFileName(RecipientTrayFile) || !DraftRecoveryState.IsSha256(RecipientTraySha256)))
                throw new InvalidDataException(EditorLocale.Text("추가할 심의 Tray 출처 또는 대상 가구가 올바르지 않습니다.",
                    "The Tray source or receiving household for this Sim is invalid."));
        }

        internal static bool IsTrayFileName(string name)
        {
            return !String.IsNullOrEmpty(name) && name.Length <= 255 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                Path.GetFileName(name) == name && String.Equals(Path.GetExtension(name), ".householdbinary", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static partial class EditorSaveWriter
    {
        private static void ValidateTrayMemberAddition(EditorSaveChange change)
        {
            if (change.HouseholdId != 0 || change.Funds.HasValue || change.ZoneId.HasValue || change.EvictZoneId.HasValue ||
                change.SimId.HasValue || HasMemberChange(change) || change.HouseholdName != null || change.Description != null ||
                change.TrayPath != null || change.TrayExpectedSha256 != null || change.TrayMemberEdits != null ||
                change.Social != null || change.FamilyRelation != null)
                throw new InvalidDataException("새 구성원 추가는 별도의 변경 기록으로 지정해 주세요.");
            change.TrayMember.Validate();
            var edits = change.TrayMember.MemberEdits;
            if (edits == null) return;
            if (edits.Length > 2048) throw new InvalidDataException("추가할 심의 편집 항목이 너무 많습니다.");
            foreach (var edit in edits) {
                ValidateMemberRequest(edit, true);
                if (edit.SimId != change.TrayMember.DonorSimId || edit.RelationEdit != SimRelationEdit.None)
                    throw new InvalidDataException("추가할 심의 원본 ID와 이름·기술 변경을 확인할 수 없습니다.");
            }
        }

        private sealed class TrayMemberRecipient
        {
            public TrayImport Import;
            public string Fingerprint;
        }

        private sealed class AddedMemberVerification
        {
            public ulong HouseholdId;
            public byte[] Household;
            public List<TrayImport.SingleMember> Members = new List<TrayImport.SingleMember>();
        }

        private static List<AddedMemberVerification> AddTrayMembers(SaveRecords records, byte[] originalSave,
            IEnumerable<TrayMemberAddition> requested, Dictionary<string, TrayMemberRecipient> stagedTrays,
            HashSet<ulong> reserved, Dictionary<Guid, ulong> ids)
        {
            var verified = new List<AddedMemberVerification>();
            if (!requested.Any()) return verified;
            var resolved = requested.Select(edit => {
                TrayMemberRecipient tray = null;
                if (edit.RecipientTrayFile != null && (!stagedTrays.TryGetValue(edit.RecipientTrayFile, out tray) ||
                    !String.Equals(tray.Fingerprint, edit.RecipientTraySha256, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException(EditorLocale.Text("구성원 추가 대상 Tray 가구의 입주와 원본 지문을 확인할 수 없습니다.",
                        "The receiving Tray household’s placement or source fingerprint could not be verified."));
                return new { Edit = edit, Id = tray == null ? edit.RecipientHouseholdId : tray.Import.HouseholdId,
                    Imported = tray == null ? null : tray.Import };
            }).ToArray();
            if (resolved.Select(row => row.Edit.WorkId).Distinct().Count() != resolved.Length)
                throw new InvalidDataException("새 구성원 작업 ID가 중복됩니다.");

            var writtenFamilies = records.Root.Messages(5).ToDictionary(family => family.Number(2, 1, true));
            foreach (var batch in resolved.GroupBy(row => row.Id))
            {
                ulong householdId = batch.Key;
                var originalImport = batch.First().Imported;
                var anchor = originalImport == null ? null : originalImport.RosterAnchor;
                var family = Find(writtenFamilies, householdId, "구성원 추가 대상 가구");
                var members = VerifiedHouseholdMembers(records, family, householdId);
                ulong zoneId = family.Number(4, 1);
                EditorSaveMessage zone;
                if (family.Number(26, 0) != 0 || family.Number(35, 0) != 0 || !records.Zones.TryGetValue(zoneId, out zone) ||
                    zone.Number(6, 1) != householdId || records.Families.Values.Count(row => row.Number(4, 1) == zoneId) != 1 ||
                    records.HasTravelConflict(householdId, zoneId, members))
                    throw new InvalidDataException(EditorLocale.Text("현재 주거 부지와 명단이 확인된 가구에만 새 심을 추가할 수 있습니다.",
                        "A Sim can be added to a household whose home lot and roster can be verified."));
                ulong world = zone.Number(3, 0, true);
                if (world == 0 || world > UInt32.MaxValue)
                    throw new InvalidDataException("구성원 추가 대상 가구의 월드 ID를 확인할 수 없습니다.");
                if (members.Count + batch.Count() - (anchor == null ? 0 : 1) > 8)
                    throw new InvalidDataException(EditorLocale.Text("한 가구에는 심을 8명까지 둘 수 있습니다.",
                        "A household can contain up to eight Sims."));

                var originalDonors = new HashSet<Tuple<string, ulong>>();
                var verification = new AddedMemberVerification { HouseholdId = householdId };
                foreach (var row in batch)
                {
                    var addition = row.Edit;
                    if (!originalDonors.Add(Tuple.Create(addition.DonorSha256.ToLowerInvariant(), addition.DonorSimId)))
                        throw new InvalidDataException("같은 Tray 심을 동일한 가구에 두 번 추가할 수 없습니다.");
                    if (anchor != null && addition.WorkId == originalImport.RosterAnchorRequest)
                    {
                        ids.Add(addition.WorkId, anchor.Id);
                        verification.Members.Add(anchor);
                        continue;
                    }
                    var imported = TrayImport.CreateSingle(addition, originalSave, householdId, zoneId, reserved);
                    members.Add(imported.Id);
                    records.Sims.Add(imported.Id, imported.Append(records.Root, zoneId, world));
                    ids.Add(addition.WorkId, imported.Id);
                    verification.Members.Add(imported);
                }
                family.Message(11, true).SetFixedIds(1, members);
                if (originalImport != null)
                {
                    originalImport.Household.Message(11, true).SetFixedIds(1, members);
                    records.Families[householdId] = family;
                }
                verification.Household = family.Serialize();
                verified.Add(verification);
            }
            return verified;
        }

        private static void VerifyTrayMembers(SaveRecords records, IEnumerable<AddedMemberVerification> additions,
            IEnumerable<FamilyRelationshipSnapshot> relationships, IEnumerable<AppliedSocialRelationship> social)
        {
            var changed = new HashSet<ulong>(relationships.SelectMany(row => new[] { row.FirstId, row.SecondId }));
            var dating = new HashSet<ulong>(social.Where(row => row.Requested.Dating.HasValue)
                .SelectMany(row => new[] { row.FirstId, row.SecondId }));
            foreach (var group in additions)
            {
                var family = Find(records.Families, group.HouseholdId, "구성원 추가 대상 가구");
                if (!family.Serialize().SequenceEqual(group.Household))
                    throw new InvalidDataException("새 구성원 추가 후 대상 가구 명단 또는 가구 정보가 일치하지 않습니다.");
                VerifiedHouseholdMembers(records, family, group.HouseholdId);
                foreach (var member in group.Members)
                    member.Verify(records.Root, records.Sims[member.Id], changed.Contains(member.Id), dating.Contains(member.Id));
            }
        }
    }
}
