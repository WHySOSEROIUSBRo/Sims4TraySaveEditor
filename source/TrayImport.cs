using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SimsTrayPlanner
{
    internal sealed class TrayImportPreflight
    {
        internal readonly bool CanImport;
        internal readonly string BlockingReason;
        internal readonly int OmittedExternalParents;
        internal readonly int OmittedExternalRomanticLinks;
        private readonly bool memberTransfer;

        internal string Warning
        {
            get
            {
                if (memberTransfer) return EditorLocale.Text(
                    "출처 가구의 부모·배우자·인간관계는 복사하지 않습니다. 필요한 가족 관계는 족보에서 연결하세요.",
                    "Relationships from the source household are left behind. Use the family tree to add the family links you need.");
                var warnings = new List<string>();
                if (OmittedExternalParents != 0) warnings.Add(EditorLocale.Format(
                    "새 세이브에서 다른 가구의 부모 연결 {0}건을 생략합니다. 해당 심의 신원을 확인할 수 없습니다.",
                    "The new save will omit {0} parent links outside this household because the Sims could not be identified.", OmittedExternalParents));
                if (OmittedExternalRomanticLinks != 0) warnings.Add(EditorLocale.Format(
                    "다른 가구의 약혼 또는 연인 연결 {0}건을 생략합니다. 해당 심의 신원을 확인할 수 없습니다.",
                    "The new save will omit {0} fiancé or dating links outside this household because the Sims could not be identified.", OmittedExternalRomanticLinks));
                return warnings.Count == 0 ? null : String.Join(Environment.NewLine, warnings);
            }
        }

        internal TrayImportPreflight(string blockingReason, int omittedExternalParents, bool memberTransfer = false,
            int omittedExternalRomanticLinks = 0)
        {
            CanImport = blockingReason == null;
            BlockingReason = blockingReason;
            OmittedExternalParents = omittedExternalParents;
            OmittedExternalRomanticLinks = omittedExternalRomanticLinks;
            this.memberTransfer = memberTransfer;
        }
    }

    internal sealed class TrayImport
    {
        private sealed class Relation
        {
            internal ulong Target, Type;
        }

        private sealed class Member
        {
            internal ulong OriginalId, NewId, Partner, Fiance;
            internal EditorSaveMessage Source, Attributes, Native;
            internal bool HasOccultState;
            internal readonly List<Relation> Parents = new List<Relation>();
            internal readonly List<ulong> Steadies = new List<ulong>();
            internal readonly Dictionary<ulong, ulong> TreeEdges = new Dictionary<ulong, ulong>();
        }

        private sealed class Candidate
        {
            internal byte[] Input;
            internal EditorSaveMessage FamilyData, Household;
            internal List<Member> Members;
            internal Dictionary<ulong, Member> OriginalMembers;
            internal int OmittedExternalParents, OmittedExternalRomanticLinks;
        }

        internal ulong HouseholdId;
        internal EditorSaveMessage Household;
        internal SingleMember RosterAnchor;
        internal Guid RosterAnchorRequest;
        internal readonly Dictionary<ulong, EditorSaveMessage> Sims = new Dictionary<ulong, EditorSaveMessage>();
        internal readonly Dictionary<ulong, ulong> SimIdMap = new Dictionary<ulong, ulong>();
        private readonly Dictionary<ulong, EditorSaveMessage> tree = new Dictionary<ulong, EditorSaveMessage>();

        internal sealed class SingleMember
        {
            internal readonly ulong Id;
            private EditorSaveMessage sim, node;

            internal SingleMember(ulong id, EditorSaveMessage sim, EditorSaveMessage node)
            {
                Id = id;
                this.sim = sim;
                this.node = node;
            }

            internal EditorSaveMessage Append(EditorSaveMessage root, ulong zone, ulong world)
            {
                sim.SetNumber(2, 1, zone);
                sim.SetNumber(3, 0, world);
                sim.SetNumber(31, 0, 2);
                root.AppendMessage(6, sim);
                AppendTree(Tree(root, true));
                return root.Messages(6).Last();
            }

            internal void AppendTree(EditorSaveMessage graph) { graph.AppendMessage(1, node); }

            internal void CaptureNameAndSkillEdits(EditorSaveMessage root, EditorSaveMessage written)
            {
                var updatedNode = Tree(root, false).Messages(1).Single(row => row.Number(1, 0) == Id);
                if (!SameExcept(sim, written, 5, 6, 30, 49, 55, 56) ||
                    !SameExcept(sim.Message(30, true), written.Message(30, true), 13) ||
                    !SameExcept(node, updatedNode, 2, 3))
                    throw new InvalidDataException("추가한 심의 이름·기술 외 데이터가 변경되었습니다.");
                sim = EditorSaveMessage.Parse(written.Serialize());
                node = EditorSaveMessage.Parse(updatedNode.Serialize());
            }

            internal void CaptureAppliedState(EditorSaveMessage written, SimStateChange change)
            {
                sim = CaptureStateEdit(sim, written, change);
            }

            internal void Verify(EditorSaveMessage root, EditorSaveMessage written, bool familyEdited, bool datingEdited)
            {
                var nodes = Tree(root, false).Messages(1).Where(row => row.Number(1, 0) == Id).Take(2).ToList();
                var allowed = new List<int>();
                if (familyEdited) allowed.AddRange(new[] { 15, 30 });
                if (datingEdited) allowed.Add(72);
                if (nodes.Count != 1 || (familyEdited
                        ? !SameExcept(sim.Message(30, true), written.Message(30, true), 14) ||
                            !SameExcept(node, nodes[0], 4, 5)
                        : datingEdited ? !SameExcept(node, nodes[0], 4)
                        : !node.Serialize().SequenceEqual(nodes[0].Serialize())) ||
                    !SameExcept(sim, written, allowed.ToArray()))
                    throw new InvalidDataException("추가한 심의 외형·의상·특성·기술 또는 족보를 다시 확인할 수 없습니다.");
            }
        }

        internal static TrayImportPreflight Preflight(string path, string expectedSha256)
        {
            return Preflight(path, expectedSha256, null);
        }

        internal static TrayImportPreflight Preflight(string path, string expectedSha256, IEnumerable<ulong> excludedSimIds)
        {
            try
            {
                Candidate candidate = ReadCandidate(path, expectedSha256, excludedSimIds);
                ValidateFamilyName(candidate.Household.Text(3));
                return new TrayImportPreflight(null, candidate.OmittedExternalParents, false, candidate.OmittedExternalRomanticLinks);
            }
            catch (InvalidDataException error) { return new TrayImportPreflight(error.Message, 0); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is NotSupportedException || error is System.Security.SecurityException)) throw;
                return new TrayImportPreflight(EditorLocale.Text("Tray 가족 파일을 읽을 수 없습니다. ",
                    "Could not read the Tray household file. ") + error.Message, 0);
            }
        }

        internal static TrayImportPreflight PreflightMember(string path, string expectedSha256, ulong simId)
        {
            try
            {
                byte[] input;
                ReadDonor(path, expectedSha256, simId, out input);
                return new TrayImportPreflight(null, 0, true);
            }
            catch (InvalidDataException error) { return new TrayImportPreflight(error.Message, 0); }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
                    error is NotSupportedException || error is System.Security.SecurityException)) throw;
                return new TrayImportPreflight(EditorLocale.Text("선택한 심의 Tray 파일을 읽을 수 없습니다. ",
                    "Could not read the selected Sim’s Tray file. ") + error.Message, 0);
            }
        }

        internal static SingleMember CreateSingle(TrayMemberAddition addition, byte[] existingSave, ulong household, ulong zone,
            HashSet<ulong> reserved)
        {
            byte[] input;
            Member member = ReadDonor(addition.DonorPath, addition.DonorSha256, addition.DonorSimId, out input);
            using (var random = RandomNumberGenerator.Create())
                member.NewId = ReserveId(random, zone & 0xffff000000000000UL, existingSave, input, reserved);
            member.Native = MakeSim(member, new Dictionary<ulong, Member>(), household);
            return new SingleMember(member.NewId, member.Native, MakeTreeNode(member));
        }

        private static Member ReadDonor(string path, string expectedSha256, ulong simId, out byte[] input)
        {
            input = ReadTray(path, expectedSha256);
            var household = EditorSaveMessage.Parse(input).Message(1, true);
            if (household.Number(2, 0, true) == 0 || household.Number(20, 0) != 0)
                throw new InvalidDataException("Tray 가구 ID 또는 숨김 상태를 지원할 수 없습니다.");
            var rows = household.Messages(6).Where(row => row.Number(1, 1) == simId).Take(2).ToList();
            if (simId == 0 || rows.Count != 1)
                throw new InvalidDataException(EditorLocale.Text("Tray에서 선택한 심 ID를 하나로 확인할 수 없습니다.",
                    "The selected Sim ID could not be matched to exactly one Sim in the Tray file."));
            return ReadMember(rows[0], false);
        }

        internal static TrayImport Create(EditorSaveChange edit, byte[] existingSave, ulong account, HashSet<ulong> reserved,
            IEnumerable<TrayMemberAddition> additions = null)
        {
            if (account == 0) throw new InvalidDataException("대상 세이브의 계정 ID를 확인할 수 없습니다.");
            Candidate candidate = ReadCandidate(edit.TrayPath, edit.TrayExpectedSha256, edit.TrayExcludedSimIds, additions != null);
            var tray = candidate.Household;
            var members = candidate.Members;
            var originalMembers = candidate.OriginalMembers;
            string familyName = edit.HouseholdName ?? tray.Text(3);
            ValidateFamilyName(familyName);
            var result = new TrayImport();
            Member rosterAnchor = null;
            byte[] anchorInput = null;
            if (!members.Any(CanLeadHousehold))
            {
                foreach (var addition in additions ?? Enumerable.Empty<TrayMemberAddition>())
                {
                    byte[] input;
                    Member donor = ReadDonor(addition.DonorPath, addition.DonorSha256, addition.DonorSimId, out input);
                    if (!CanLeadHousehold(donor)) continue;
                    rosterAnchor = donor;
                    anchorInput = input;
                    result.RosterAnchorRequest = addition.WorkId;
                    break;
                }
                if (rosterAnchor == null) RequireHouseholdGuardian(members);
                members.Add(rosterAnchor);
            }
            ulong namespacePrefix = edit.ZoneId.Value & 0xffff000000000000UL;
            using (var random = RandomNumberGenerator.Create())
            {
                result.HouseholdId = ReserveId(random, namespacePrefix, existingSave, candidate.Input, reserved);
                foreach (Member member in members)
                    member.NewId = ReserveId(random, namespacePrefix, existingSave, member == rosterAnchor ? anchorInput : candidate.Input, reserved);
            }

            ulong lastOriginal = candidate.FamilyData.Number(3, 0);
            Member last;
            ulong active = rosterAnchor != null ? rosterAnchor.NewId :
                originalMembers.TryGetValue(lastOriginal, out last) && last.Source.Number(60, 0) <= 1 ? last.NewId :
                members.First(CanLeadHousehold).NewId;
            result.Household = Empty();
            result.Household.SetNumber(1, 1, account);
            result.Household.SetNumber(2, 1, result.HouseholdId);
            result.Household.SetText(3, familyName);
            result.Household.SetNumber(4, 1, 0);
            result.Household.SetNumber(5, 0, edit.Funds ?? tray.Number(4, 0, true));
            result.Household.SetBytes(6, new byte[0]);
            result.Household.SetNumber(9, 1, active);
            var roster = Empty();
            roster.SetBytes(1, members.SelectMany(member => BitConverter.GetBytes(member.NewId)).ToArray());
            result.Household.SetMessage(11, roster);
            result.Household.SetNumber(14, 0, 0);
            result.Household.SetBytes(16, new byte[0]);
            result.Household.SetText(18, edit.Description ?? tray.Text(11) ?? "");
            ulong creator = tray.Number(14, 0);
            if (creator != 0) result.Household.SetNumber(20, 1, creator);
            string creatorName = tray.Text(15);
            if (!String.IsNullOrEmpty(creatorName)) result.Household.SetText(21, creatorName);
            byte[] creatorUuid = tray.Bytes(16);
            if (creatorUuid != null && creatorUuid.Length != 0) result.Household.SetBytes(22, creatorUuid);
            result.Household.SetNumber(26, 0, 0);
            result.Household.SetNumber(31, 0, 1);

            foreach (Member member in members)
            {
                if (member == rosterAnchor)
                {
                    member.Native = MakeSim(member, new Dictionary<ulong, Member>(), result.HouseholdId);
                    result.RosterAnchor = new SingleMember(member.NewId, member.Native, MakeTreeNode(member));
                    result.Sims.Add(member.NewId, member.Native);
                    continue;
                }
                RemapRelations(member, originalMembers);
                member.Native = MakeSim(member, originalMembers, result.HouseholdId);
                result.Sims.Add(member.NewId, member.Native);
                result.SimIdMap.Add(member.OriginalId, member.NewId);
            }
            foreach (Member member in originalMembers.Values) result.tree.Add(member.NewId, MakeTreeNode(member));
            return result;
        }

        private static Candidate ReadCandidate(string path, string expectedSha256, IEnumerable<ulong> excludedSimIds,
            bool allowGuardianFromAdditions = false)
        {
            byte[] input = ReadTray(path, expectedSha256);
            var data = EditorSaveMessage.Parse(input);
            var household = data.Message(1, true);
            if (household.Number(2, 0, true) == 0 || household.Number(20, 0) != 0)
                throw new InvalidDataException("Tray 가구 ID 또는 숨김 상태를 지원할 수 없습니다.");

            var rows = household.Messages(6).Take(9).ToList();
            if (rows.Count < 1 || rows.Count > 8)
                throw new InvalidDataException("지원하는 Tray 가족은 심 1~8명으로 구성되어야 합니다.");
            var identifiers = rows.Select(row => row.Number(1, 1, true)).ToList();
            if (identifiers.Any(id => id == 0) || identifiers.Distinct().Count() != rows.Count)
                throw new InvalidDataException("Tray 가족 안에 중복된 심 ID가 있습니다.");
            var excluded = new HashSet<ulong>(excludedSimIds ?? Enumerable.Empty<ulong>());
            if (!excluded.IsSubsetOf(identifiers))
                throw new InvalidDataException(EditorLocale.Text("제외할 심이 Tray 원본 가구에 없습니다.",
                    "The selected Sim could not be located in the original Tray household."));
            var members = rows.Where(row => !excluded.Contains(row.Number(1, 1, true))).Select(row => ReadMember(row, true)).ToList();
            if (!allowGuardianFromAdditions) RequireHouseholdGuardian(members);

            var originals = members.ToDictionary(member => member.OriginalId);
            int omitted = 0, outsideRomance = 0;
            foreach (Member member in members)
            {
                member.Parents.RemoveAll(relation => excluded.Contains(relation.Target));
                if (excluded.Contains(member.Partner)) member.Partner = 0;
                if (excluded.Contains(member.Fiance)) member.Fiance = 0;
                member.Steadies.RemoveAll(excluded.Contains);
                if (member.Fiance != 0 && !originals.ContainsKey(member.Fiance)) { member.Fiance = 0; outsideRomance++; }
                outsideRomance += member.Steadies.RemoveAll(id => !originals.ContainsKey(id));
                // The Tray gives only a source ID for these external people. There is
                // no appearance or identity record that can be verified against this save.
                omitted += member.Parents.RemoveAll(relation => !originals.ContainsKey(relation.Target));
                VerifyPartner(member, originals);
            }
            foreach (Member member in members) VerifyRomanticPartners(member, originals);
            foreach (Member member in members)
                VerifyAncestors(member, originals, new HashSet<ulong>());

            household.Number(4, 0, true);
            household.Text(11);
            household.Number(14, 0);
            household.Text(15);
            household.Bytes(16);
            data.Number(3, 0);
            return new Candidate { Input = input, FamilyData = data, Household = household,
                Members = members, OriginalMembers = originals, OmittedExternalParents = omitted,
                OmittedExternalRomanticLinks = outsideRomance };
        }

        private static void RequireHouseholdGuardian(List<Member> members)
        {
            if (members.Count == 0)
                throw new InvalidDataException(EditorLocale.Text("입주 명단에는 심이 한 명 이상 있어야 합니다.",
                    "At least one Sim needs to remain in the move-in household."));
            if (!members.Any(CanLeadHousehold))
                throw new InvalidDataException(EditorLocale.Text(
                    "어린이나 반려동물이 입주하려면 같은 가구에 청소년 이상의 사람 심이 있어야 합니다.",
                    "A household with children or pets needs at least one human Sim who is a teen or older."));
        }

        private static bool CanLeadHousehold(Member member)
        {
            return member.Source.Number(60, 0) <= 1 && member.Source.Number(8, 0) >= 8;
        }

        private static void ValidateFamilyName(string name)
        {
            if (String.IsNullOrWhiteSpace(name))
                throw new InvalidDataException("Tray에 가구 이름이 없습니다. 저장할 가구 이름을 지정해 주세요.");
        }

        private static byte[] ReadTray(string file, string fingerprint)
        {
            if (!String.Equals(Path.GetExtension(file), ".householdbinary", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("가족 등록 입력은 .householdbinary 파일이어야 합니다.");
            byte[] data;
            using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length < 8 || input.Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("Tray 가족 파일 길이가 지원 범위를 벗어났습니다.");
                using (var reader = new BinaryReader(input)) data = reader.ReadBytes((int)input.Length);
            }
            using (SHA256 sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                if (!String.Equals(actual, fingerprint, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Tray 가족 파일이 선택 이후 변경됐습니다. 다시 선택해 주세요.");
            }
            uint version = BitConverter.ToUInt32(data, 0);
            if (version != 1 && version != 2)
                throw new InvalidDataException("지원하지 않는 Tray 가족 파일 버전입니다.");
            int header = version == 1 ? 8 : 16;
            if (data.Length < header) throw new InvalidDataException("Tray 가족 파일 헤더가 끝까지 들어 있지 않습니다.");
            uint length = BitConverter.ToUInt32(data, header - 4);
            if (length == 0 || length > data.Length - header)
                throw new InvalidDataException("Tray 가족 데이터의 길이가 올바르지 않습니다.");
            var payload = new byte[(int)length];
            Buffer.BlockCopy(data, header, payload, 0, payload.Length);
            return payload;
        }

        private static Member ReadMember(EditorSaveMessage source, bool keepRelationships)
        {
            var member = new Member {
                Source = source, Attributes = source.Message(30), OriginalId = source.Number(1, 1, true),
                Partner = keepRelationships ? source.Number(15, 1) : 0,
                Fiance = keepRelationships ? source.Number(68, 1) : 0
            };
            ulong species = source.Number(60, 0), age = source.Number(8, 0, true), gender = source.Number(7, 0, true);
            if (member.OriginalId == 0 || (gender != 4096 && gender != 8192))
                throw new InvalidDataException(EditorLocale.Text("심 ID 또는 외형의 성별 데이터를 확인할 수 없습니다.",
                    "The Sim ID or CAS gender data could not be verified."));
            // Dogs, cats and small dogs use Child for the puppy or kitten stage.
            bool supportedAge = age == 4 || age == 32 || age == 64 || (species <= 1 && (age == 8 || age == 16));
            if (species > 4 || !supportedAge)
                throw new InvalidDataException(EditorLocale.Text("어린이 이상의 사람 심과 개·고양이를 가져올 수 있습니다.",
                    "Import supports human Sims from child through elder, dogs and cats."));
            string firstName = source.Text(5), lastName = source.Text(6);
            ulong nameKey = source.Number(49, 0), firstNameKey = source.Number(55, 0), lastNameKey = source.Number(56, 0);
            if (String.IsNullOrWhiteSpace(firstName))
                throw new InvalidDataException(nameKey != 0 || firstNameKey != 0
                    ? EditorLocale.Text("이 심의 번역용 이름 키는 있지만 족보에 사용할 원문 이름이 없습니다.",
                        "This Sim has a localized name key but no literal first name for the family tree.")
                    : EditorLocale.Text("Tray에 심의 이름이 없습니다.", "The Tray Sim has no first name."));
            if ((nameKey != 0 || lastNameKey != 0) && String.IsNullOrWhiteSpace(lastName))
                throw new InvalidDataException(EditorLocale.Text("이 심의 번역용 이름 키는 있지만 족보에 사용할 원문 성이 없습니다.",
                    "This Sim has a localized name key but no literal surname for the family tree."));
            if (keepRelationships && source.Message(72) != null)
            {
                var steadies = source.Message(72);
                if (!steadies.WithoutFields(1).IsEmpty)
                    throw new InvalidDataException(EditorLocale.Text("연인 명단에 알 수 없는 기록이 있습니다.", "The Tray dating list contains an unknown field."));
                var ids = steadies.FixedIds(1);
                if (ids.Any(id => id == 0) || ids.Distinct().Count() != ids.Count)
                    throw new InvalidDataException(EditorLocale.Text("연인 명단에 잘못된 심 ID가 있습니다.", "The Tray dating list contains an invalid Sim ID."));
                member.Steadies.AddRange(ids);
            }
            if (source.Number(62, 0) != 0 || source.Messages(75).Any())
                throw new InvalidDataException("원본 세이브 전용 외형 텍스처가 필요한 Tray입니다.");
            if (source.Bytes(18, true).Length == 0 || source.Bytes(28, true).Length == 0 || !source.Message(21, true).Messages(1).Any())
                throw new InvalidDataException("심의 얼굴, 유전 또는 복장 데이터가 완전하지 않습니다.");

            if (keepRelationships && member.Attributes == null) return member;
            EditorSaveMessage pregnancy = member.Attributes == null ? null : member.Attributes.Message(8);
            if ((pregnancy != null && (pregnancy.FixedIds(2).Any(id => id != 0) || pregnancy.Number(4, 0) != 0 || pregnancy.Number(6, 1) != 0)) ||
                HasNonzeroFloat(source, 48))
                throw new InvalidDataException("임신 중인 심은 초기 상태를 재구성할 수 없어 등록할 수 없습니다.");
            if (member.Attributes == null) return member;
            EditorSaveMessage death = member.Attributes.Message(7);
            if (death != null && death.Number(1, 0) != 0)
                throw new InvalidDataException("사망한 심의 상태는 이 등록 경로에서 지원하지 않습니다.");
            member.HasOccultState = ValidateOccult(member, (firstName + " " + lastName).Trim());
            if (!keepRelationships) return member;
            EditorSaveMessage genealogy = member.Attributes.Message(14);
            if (genealogy != null)
            {
                if (genealogy.Messages(2).Any() || genealogy.Messages(3).Any() || genealogy.Messages(4).Any())
                    throw new InvalidDataException("보관된 관계나 특수 가족 관계가 포함되어 있습니다.");
                var parentIds = new HashSet<ulong>();
                foreach (EditorSaveMessage row in genealogy.Messages(1))
                {
                    ulong type = row.Number(1, 0, true);
                    if (type != 0 && type != 1 && type != 7)
                        throw new InvalidDataException("확인된 직접 부모 관계만 가져올 수 있습니다.");
                    ulong target = row.Number(2, 0, true);
                    if (target == 0 || !parentIds.Add(target))
                        throw new InvalidDataException("가계도에 올바르지 않거나 중복된 부모 ID가 있습니다.");
                    member.Parents.Add(new Relation { Type = type, Target = target });
                }
            }
            return member;
        }

        private static bool HasNonzeroFloat(EditorSaveMessage message, int field)
        {
            var retained = message.SelectFields(field);
            return !retained.IsEmpty && retained.Float(field) != 0;
        }

        private static bool EmptyMessage(EditorSaveMessage message) { return message == null || message.IsEmpty; }

        private static bool ValidateOccult(Member member, string name)
        {
            var tracker = member.Attributes.Message(17);
            if (EmptyMessage(tracker)) return false;
            // Native saves use separate masks for forms gained, active and pending. In particular,
            // human form may be active even when the gained mask contains only an occult bit.
            ulong types = tracker.Number(1, 0), active = tracker.Number(2, 0), pending = tracker.Number(4, 0);
            if (types > UInt32.MaxValue || active > UInt32.MaxValue || pending > UInt32.MaxValue ||
                tracker.Number(5, 0) > 1 || !tracker.WithoutFields(1, 2, 3, 4, 5).IsEmpty)
                throw new InvalidDataException(EditorLocale.Format("{0}의 오컬트 기록 형식을 확인할 수 없습니다.",
                    "The format of {0}’s occult tracker could not be verified.", name));

            bool occult = types > 1 || active > 1 || pending > 1;
            var formTypes = new HashSet<ulong>();
            foreach (var form in tracker.Messages(3).Where(item => !item.IsEmpty))
            {
                ulong type = form.Number(1, 0, true);
                if (type == 0 || type > UInt32.MaxValue || (type & (type - 1)) != 0 || !formTypes.Add(type) ||
                    !form.WithoutFields(1, 11, 12, 13, 14, 15, 16, 17, 18, 21, 22, 23, 24).IsEmpty)
                    throw new InvalidDataException(EditorLocale.Format("{0}의 변신 외형 기록 형식을 확인할 수 없습니다.",
                        "The format of {0}’s alternate appearance could not be verified.", name));
                var outfits = form.Message(21);
                var genetics = form.Message(17);
                if ((outfits != null && outfits.Messages(1).SelectMany(outfit => outfit.Messages(14))
                        .Any(ids => ids.VarintList(1).Any(id => id != 0))) ||
                    (genetics != null && genetics.Messages(5).Concat(genetics.Messages(6)).SelectMany(parts => parts.Messages(1))
                        .Any(part => part.Number(4, 0) != 0)) ||
                    form.Messages(23).Any(tattoo => tattoo.Number(2, 0, true) != 0))
                    throw new InvalidDataException(EditorLocale.Format("{0}의 변신 외형에 원본 세이브 전용 오브젝트나 문신 텍스처가 연결되어 있습니다.",
                        "{0}’s alternate appearance refers to an object or tattoo texture from the source save.", name));
                occult |= type > 1;
            }
            if (occult)
            {
                var familiars = member.Attributes.Message(28);
                if (familiars != null && (!familiars.WithoutFields(1, 2).IsEmpty || familiars.Messages(2).Any(familiar =>
                    familiar.Number(4, 0) != 0 || !familiar.WithoutFields(1, 2, 3, 4).IsEmpty)))
                    throw new InvalidDataException(EditorLocale.Format("{0}의 사역마 기록에 다른 심이나 확인되지 않은 연결이 있습니다.",
                        "{0}’s familiar record refers to another Sim or has a connection that could not be verified.", name));
            }
            return occult;
        }

        private static void VerifyPartner(Member member, Dictionary<ulong, Member> originals)
        {
            if (member.Partner == 0) return;
            Member partner;
            if (member.Partner == member.OriginalId || !originals.TryGetValue(member.Partner, out partner) || partner.Partner != member.OriginalId)
                throw new InvalidDataException("배우자 참조가 같은 Tray 내에서 서로 연결되지 않습니다.");
            if (member.Parents.Any(relation => relation.Target == partner.OriginalId))
                throw new InvalidDataException("같은 심을 부모와 배우자로 연결할 수 없습니다.");
        }

        private static void VerifyRomanticPartners(Member member, Dictionary<ulong, Member> originals)
        {
            var partnerIds = member.Steadies.Concat(member.Fiance == 0 ? Enumerable.Empty<ulong>() : new[] { member.Fiance }).Distinct();
            foreach (ulong partnerId in partnerIds)
            {
                Member other;
                if (partnerId == member.OriginalId || !originals.TryGetValue(partnerId, out other) ||
                    (member.Fiance == partnerId && other.Fiance != member.OriginalId) ||
                    (member.Steadies.Contains(partnerId) && !other.Steadies.Contains(member.OriginalId)) ||
                    member.Parents.Any(relation => relation.Target == partnerId) ||
                    other.Parents.Any(relation => relation.Target == member.OriginalId))
                    throw new InvalidDataException(EditorLocale.Text("가구 내 약혼 또는 연인 관계의 상대가 서로 연결되어 있지 않거나 가족 관계와 충돌합니다.",
                        "A fiancé or dating link within the Tray household is not reciprocal or conflicts with a parent link."));
            }
        }

        private static void RemapRelations(Member member, Dictionary<ulong, Member> originals)
        {
            if (member.Partner != 0) member.TreeEdges.Add(originals[member.Partner].NewId, 4);
            if (member.Fiance != 0) AddRomanticTreeEdge(member, originals[member.Fiance].NewId, 8);
            foreach (ulong id in member.Steadies) AddRomanticTreeEdge(member, originals[id].NewId, 16);
            foreach (Relation relation in member.Parents)
            {
                Member parent = originals[relation.Target];
                member.TreeEdges.Add(parent.NewId, 2);
                parent.TreeEdges.Add(member.NewId, 1);
            }
        }

        private static void AddRomanticTreeEdge(Member member, ulong id, ulong flag)
        {
            ulong existing;
            member.TreeEdges.TryGetValue(id, out existing);
            member.TreeEdges[id] = existing | flag;
        }

        private static void VerifyAncestors(Member member, Dictionary<ulong, Member> originals, HashSet<ulong> branch)
        {
            if (!branch.Add(member.OriginalId)) throw new InvalidDataException("Tray 부모 관계에 순환 연결이 있습니다.");
            foreach (Relation relation in member.Parents)
                VerifyAncestors(originals[relation.Target], originals, branch);
            branch.Remove(member.OriginalId);
        }

        private static EditorSaveMessage MakeSim(Member member, Dictionary<ulong, Member> originals, ulong family)
        {
            // CAS appearance, outfits, traits and raw skill XP have no resident/zone identity fields.
            // The Sim keeps the game's localized name keys. The tree mirrors the literal names.
            // Coat layers and breed names use CAS tuning IDs and literal text, with no Sim or lot references.
            var sim = member.Source.SelectFields(5, 6, 7, 8, 9, 10, 11, 12, 13, 18, 21, 28, 29, 34,
                38, 39, 49, 53, 54, 55, 56, 57, 60, 63, 64, 65, 67, 69, 76);
            sim.SetNumber(1, 1, member.NewId);
            sim.SetNumber(4, 1, family);
            sim.SetNumber(15, 1, member.Partner == 0 ? 0 : originals[member.Partner].NewId);
            if (member.Fiance != 0) sim.SetNumber(68, 1, originals[member.Fiance].NewId);
            if (member.Steadies.Count != 0)
            {
                var steadies = Empty();
                steadies.SetFixedIds(1, member.Steadies.Select(id => originals[id].NewId));
                sim.SetMessage(72, steadies);
            }
            sim.SetBytes(20, new byte[0]); // Never carry physical inventory object identities from the source save.
            // Keep all form bytes and tuning IDs as authored, including unrecognized skill/trait IDs.
            // Occult rank, learned powers and non-pet familiars have no source Sim or lot ties.
            var attributes = member.Attributes == null ? Empty() : member.Attributes.SelectFields(member.HasOccultState
                ? new[] { 10, 13, 15, 17, 19, 21, 28 } : new[] { 10, 13, 17, 19 });
            var genealogy = Empty();
            foreach (Relation relation in member.Parents)
            {
                var row = Empty();
                row.SetNumber(1, 0, relation.Type);
                row.SetNumber(2, 0, originals[relation.Target].NewId);
                genealogy.AppendMessage(1, row);
            }
            attributes.SetMessage(14, genealogy);
            sim.SetMessage(30, attributes);
            sim.SetNumber(31, 0, 1);
            var sourceGameplay = member.HasOccultState ? member.Source.Message(47) : null;
            // Bucks/perks and the restore-wings flag are portable. Runtime location, interactions
            // and foreign household fields are rebuilt for the destination, as for ordinary Sims.
            var gameplay = sourceGameplay == null ? Empty() : sourceGameplay.SelectFields(22, 31);
            gameplay.SetNumber(15, 0, 0);
            gameplay.SetNumber(19, 1, family);
            gameplay.SetNumber(20, 1, 0);
            sim.SetMessage(47, gameplay);
            sim.SetNumber(52, 0, 1);
            sim.SetNumber(71, 0, 1);
            return sim;
        }

        private static EditorSaveMessage MakeTreeNode(Member member)
        {
            var node = Empty();
            node.SetNumber(1, 0, member.NewId);
            node.SetText(2, member.Native.Text(5));
            node.SetText(3, member.Native.Text(6) ?? "");
            foreach (var edge in member.TreeEdges.OrderBy(entry => entry.Key))
            {
                var row = Empty();
                row.SetNumber(1, 0, member.NewId);
                row.SetNumber(2, 0, edge.Key);
                row.SetNumber(3, 0, edge.Value);
                node.AppendMessage(4, row);
            }
            node.SetNumber(8, 0, member.Native.Number(7, 0));
            node.SetNumber(9, 0, 0);
            return node;
        }

        internal void Append(EditorSaveMessage root)
        {
            root.AppendMessage(5, Household);
            foreach (var sim in Sims.OrderBy(pair => pair.Key)) root.AppendMessage(6, sim.Value);
            var graph = Tree(root, true);
            foreach (var node in tree.OrderBy(pair => pair.Key)) graph.AppendMessage(1, node.Value);
            if (RosterAnchor != null) RosterAnchor.AppendTree(graph);
            EditorSaveWriter.AppendImportedRomance(root, Sims);
        }

        internal void CaptureAppliedEdits(EditorSaveMessage root, Dictionary<ulong, EditorSaveMessage> sims,
            ISet<ulong> changedSimIds)
        {
            var nodes = Tree(root, false).Messages(1).Where(row => changedSimIds.Contains(row.Number(1, 0)))
                .ToDictionary(row => row.Number(1, 0));
            foreach (ulong simId in changedSimIds)
            {
                EditorSaveMessage original, edited, oldNode, newNode;
                if (!Sims.TryGetValue(simId, out original) || !sims.TryGetValue(simId, out edited) ||
                    !tree.TryGetValue(simId, out oldNode) || !nodes.TryGetValue(simId, out newNode) ||
                    !SameExcept(original, edited, 5, 6, 15, 30, 49, 55, 56) ||
                    !SameExcept(original.Message(30, true), edited.Message(30, true), 13, 14) ||
                    !SameExcept(oldNode, newNode, 2, 3, 4, 5))
                    throw new InvalidDataException(EditorLocale.Text("Tray 편집 중 외형이나 변경 대상이 아닌 기록이 달라졌습니다.",
                        "The Tray edit changed CAS or a record outside its permitted fields."));
                Sims[simId] = EditorSaveMessage.Parse(edited.Serialize());
                tree[simId] = EditorSaveMessage.Parse(newNode.Serialize());
            }
        }

        internal void CaptureAppliedStates(Dictionary<ulong, EditorSaveMessage> sims, IDictionary<ulong, SimStateChange> changes)
        {
            foreach (var pair in changes)
                if (Sims.ContainsKey(pair.Key) && (RosterAnchor == null || RosterAnchor.Id != pair.Key))
                    Sims[pair.Key] = CaptureStateEdit(Sims[pair.Key], sims[pair.Key], pair.Value);
        }

        internal void CaptureAppliedSocialTree(EditorSaveMessage root, ulong id)
        {
            var node = Tree(root, false).Messages(1).Single(row => row.Number(1, 0) == id);
            if (!SameExcept(tree[id], node, 4))
                throw new InvalidDataException("사교 관계 편집 중 가계도 심 정보가 변경되었습니다.");
            tree[id] = EditorSaveMessage.Parse(node.Serialize());
        }

        private static EditorSaveMessage CaptureStateEdit(EditorSaveMessage original, EditorSaveMessage edited, SimStateChange change)
        {
            var allowed = new List<int>();
            bool ageEdited = change.AgeStage.HasValue;
            bool occultEdited = change.OccultType.HasValue;
            bool ghostEdited = occultEdited && SimOccultCatalog.IsGhost(change.OccultType.Value);
            if (ageEdited) allowed.Add(8);
            if (change.ElapsedDays.HasValue || ageEdited) allowed.AddRange(new[] { 13, 71 });
            bool commodityEdited = (change.Motives != null && change.Motives.Length != 0) || change.MoodPresetId.HasValue;
            bool traitsEdited = ghostEdited || ageEdited || change.SchoolDroppedOut.HasValue || (change.Traits != null && change.Traits.Length != 0);
            var attributes = new List<int>();
            if (commodityEdited) attributes.Add(2);
            if (traitsEdited) attributes.Add(10);
            if (change.SchoolDroppedOut.HasValue || change.SchoolGrade.HasValue || (change.Careers != null && change.Careers.Length != 0) ||
                (ageEdited && (original.Number(8, 0) == SimLifeStageCatalog.Teen || change.AgeStage == SimLifeStageCatalog.Teen)))
                attributes.Add(12);
            if (occultEdited) attributes.Add(17);
            if (ghostEdited) attributes.Add(7);
            if (attributes.Count != 0) allowed.Add(30);
            if (!SameExcept(original, edited, allowed.ToArray()) ||
                (attributes.Count != 0 && !SameExcept(original.Message(30, true), edited.Message(30, true), attributes.ToArray())) ||
                (traitsEdited && !SameExcept(original.Message(30, true).Message(10) ?? Empty(), edited.Message(30, true).Message(10) ?? Empty(), 1)) ||
                (ghostEdited && !SameExcept(original.Message(30, true).Message(7) ?? Empty(), edited.Message(30, true).Message(7) ?? Empty(), 1, 2)) ||
                (occultEdited && !VerifiedOccultChange(original, edited, change.OccultType.Value)))
                throw new InvalidDataException("추가한 심의 상태 편집 범위를 벗어난 데이터 변경이 감지되었습니다.");
            return EditorSaveMessage.Parse(edited.Serialize());
        }

        private static bool VerifiedOccultChange(EditorSaveMessage original, EditorSaveMessage edited, ulong type)
        {
            var before = original.Message(30, true).Message(17) ?? Empty();
            var after = edited.Message(30, true).Message(17) ?? Empty();
            if (SameExcept(before, after, 4)) return true;
            if (!SameExcept(before, after, 3, 4)) return false;

            var former = before.Messages(3).ToArray();
            var current = after.Messages(3).ToArray();
            return (type == SimOccultCatalog.Alien && former.Length == 0 && current.Length == 1 &&
                EditorSaveWriter.MatchesCapturedHumanForm(edited, current[0])) ||
                (before.Number(4, 0) == SimOccultCatalog.Alien && former.Length == 1 && current.Length == 0 &&
                EditorSaveWriter.MatchesCapturedHumanForm(original, former[0]));
        }

        private static bool SameExcept(EditorSaveMessage before, EditorSaveMessage after, params int[] permitted)
        {
            return before.WithoutFields(permitted).Serialize().SequenceEqual(after.WithoutFields(permitted).Serialize());
        }

        internal void Verify(EditorSaveMessage root, Dictionary<ulong, EditorSaveMessage> families, Dictionary<ulong, EditorSaveMessage> sims)
        {
            if (!families[HouseholdId].Serialize().SequenceEqual(Household.Serialize()))
                throw new InvalidDataException("등록된 가구의 명단 또는 설정을 다시 확인할 수 없습니다.");
            foreach (var expected in Sims.Where(entry => RosterAnchor == null || entry.Key != RosterAnchor.Id))
                if (!sims[expected.Key].Serialize().SequenceEqual(expected.Value.Serialize()))
                    throw new InvalidDataException("등록된 심의 외형·복장 또는 저장된 관계가 일치하지 않습니다.");
            var nodes = Tree(root, false).Messages(1).Where(row => tree.ContainsKey(row.Number(1, 0))).ToList();
            if (nodes.Count != tree.Count || nodes.Select(row => row.Number(1, 0)).Distinct().Count() != tree.Count ||
                nodes.Any(row => !row.Serialize().SequenceEqual(tree[row.Number(1, 0)].Serialize())))
                throw new InvalidDataException("새 가족의 가계도 ID 또는 링크를 다시 확인할 수 없습니다.");
            EditorSaveWriter.VerifyImportedRomance(root, Sims, sims);
        }

        private static EditorSaveMessage Tree(EditorSaveMessage root, bool create)
        {
            var current = root.Message(2, true);
            foreach (int field in new[] { 8, 62, 1 })
            {
                if (create && current.Message(field) == null) current.SetMessage(field, Empty());
                current = current.Message(field, true);
            }
            return current;
        }

        internal static ulong ReserveId(RandomNumberGenerator random, ulong prefix, byte[] save, byte[] tray, HashSet<ulong> reserved)
        {
            if (prefix == 0) throw new InvalidDataException("대상 세이브의 부지 ID 영역을 확인할 수 없습니다.");
            byte[] buffer = new byte[8];
            for (int attempt = 0; attempt < 128; attempt++)
            {
                random.GetBytes(buffer);
                ulong id = prefix | (BitConverter.ToUInt64(buffer, 0) & 0x0000ffffffffffffUL);
                byte[] littleEndian = BitConverter.GetBytes(id), variableLength = Varint(id);
                if (reserved.Contains(id) || ContainsBytes(save, littleEndian) || ContainsBytes(save, variableLength) ||
                    ContainsBytes(tray, littleEndian) || ContainsBytes(tray, variableLength)) continue;
                reserved.Add(id);
                return id;
            }
            throw new InvalidDataException("기존 세이브에서 충돌하지 않는 신규 심·가구 ID를 배정하지 못했습니다.");
        }

        private static byte[] Varint(ulong value)
        {
            var result = new List<byte>(10);
            while (value >= 128)
            {
                result.Add((byte)((value & 127) | 128));
                value >>= 7;
            }
            result.Add((byte)value);
            return result.ToArray();
        }

        private static bool ContainsBytes(byte[] data, byte[] pattern)
        {
            for (int i = Array.IndexOf(data, pattern[0]); i >= 0 && i <= data.Length - pattern.Length;
                i = Array.IndexOf(data, pattern[0], i + 1))
            {
                int next = 1;
                while (next < pattern.Length && data[i + next] == pattern[next]) next++;
                if (next == pattern.Length) return true;
            }
            return false;
        }

        private static EditorSaveMessage Empty() { return EditorSaveMessage.Parse(new byte[0]); }
    }
}
