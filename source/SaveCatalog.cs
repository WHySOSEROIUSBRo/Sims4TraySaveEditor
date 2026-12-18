using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SimsTrayPlanner
{
    internal sealed class SaveSnapshot
    {
        public string Path, Build, Label, Fingerprint;
        public ulong SlotId, ActiveHouseholdId, AccountId;
        public List<LotEntry> Lots = new List<LotEntry>();
        public List<ExistingFamily> Families = new List<ExistingFamily>();
        internal readonly Dictionary<ulong, SavedSim> SimsById = new Dictionary<ulong, SavedSim>();

        public ExistingFamily FindFamily(ulong id)
        {
            return id == 0 ? null : Families.Find(family => family.Id == id);
        }

        public SavedSim FindSim(ulong id)
        {
            SavedSim sim;
            return SimsById.TryGetValue(id, out sim) ? sim : null;
        }

        public ExistingFamily FindResident(LotEntry lot)
        {
            if (lot == null || !Lots.Contains(lot) || lot.Status != "occupied") return null;
            ExistingFamily family = FindFamily(lot.OccupantId);
            return family != null && family.HomeZone == lot.ZoneId ? family : null;
        }

        public ExistingFamily FindResident(ulong zoneId)
        {
            return FindResident(Lots.Find(lot => lot.ZoneId == zoneId));
        }
    }

    internal sealed class LotEntry
    {
        public ulong ZoneId, NeighborhoodId, VenueId, OccupantId, ActivePlexId, MasterZoneObjectDataId, LotDescriptionId;
        public uint WorldId, LotId;
        public string Name, WorldName, Status, VenueLabel;
        public LotDetails Details;
        public bool IsOrdinaryResidential;
        public bool IsResidentialPlex;
        internal bool SharedPhysicalLot, HasNeighborhoodLink;
        public bool IsPlex { get { return ActivePlexId != 0 || MasterZoneObjectDataId != 0 || SharedPhysicalLot; } }
        public bool IsSupportedResidential { get { return IsOrdinaryResidential || IsResidentialPlex; } }
    }

    internal sealed class ExistingFamily
    {
        public ulong Id, HomeZone, LastPlayedSimId;
        public string Name, Description;
        public ulong? Funds;
        public int Members;
        public bool RosterVerified;
        public readonly List<SavedSim> Roster = new List<SavedSim>();
    }

    internal sealed class SavedSim
    {
        public ulong Id, HouseholdId, SignificantOtherId, FianceId, SkinToneId;
        public ulong OccultTypes, ActiveOccultType = 1, PendingOccultType, DeathType;
        public bool OccultFormAvailable = true, HasOccultAppearance, HasBaseAppearance, HasPregnancy;
        public bool HasPendingAlienSeed, HasUncopyableAlienAppearance;
        public readonly HashSet<ulong> OccultForms = new HashSet<ulong>();
        public ulong? AgeFlags, GenderFlags, SpeciesCode;
        public string FirstName, LastName, Name, FaceHash, GeneticsHash, OutfitHash;
        public float? TrayElapsedDays;
        public bool HasLocalizedName, IsDeceased;
        public readonly List<ulong> Traits = new List<ulong>();
        public readonly List<ulong> CasParts = new List<ulong>();
        public readonly List<SavedSkill> Skills = new List<SavedSkill>();
        public readonly List<SavedFamilyRelation> FamilyRelations = new List<SavedFamilyRelation>();
    }

    internal sealed class SavedSkill
    {
        public ulong TuningId;
        public float? RawValue;
    }

    internal sealed class SavedFamilyRelation
    {
        public ulong TypeCode, TargetSimId;
    }

    internal static class SaveCatalog
    {
        private const int MaximumPayload = 128 * 1024 * 1024;
        private const int HeaderLength = 96;

        private sealed class LotRecord
        {
            public ulong NeighborhoodId, VenueId, LotDescriptionId;
            public string Name, NeighborhoodName;
            public List<ulong> Owners;
        }

        public static SaveSnapshot Load(string file)
        {
            return Load(file, WorldMapData.FindInstallation());
        }

        public static SaveSnapshot Load(string file, string installationPath)
        {
            string fullPath = Path.GetFullPath(file);
            byte[] container = File.ReadAllBytes(fullPath);
            Message root = Message.Parse(Data(container));
            Message slot = root.Child(2), account = root.Child(3);
            var snapshot = new SaveSnapshot {
                Path = fullPath,
                Build = account.Text(10), AccountId = account.Number(1),
                Label = NameOr(slot.Text(9), Path.GetFileName(fullPath)),
                Fingerprint = Sha256(container),
                SlotId = slot.Number(1), ActiveHouseholdId = slot.Number(11)
            };

            Dictionary<ulong, List<ulong>> liveRoster = LoadSims(root, snapshot);
            var homes = new Dictionary<ulong, List<ulong>>();
            var knownFamilies = new HashSet<ulong>();
            foreach (Message record in root.Children(5)) {
                ulong familyId = record.Number(2);
                if (familyId == 0 || !knownFamilies.Add(familyId))
                    throw new InvalidDataException("기준 세이브에 비어 있거나 중복된 가족 ID가 있습니다.");
                ulong homeZone = record.Number(4);
                List<ulong> candidates;
                liveRoster.TryGetValue(familyId, out candidates);
                snapshot.Families.Add(ReadFamily(record, familyId, homeZone, candidates, snapshot));
                if (homeZone != 0) Add(homes, homeZone, familyId);
            }

            var lotLinks = new Dictionary<ulong, List<LotRecord>>();
            var districtNames = new Dictionary<ulong, string>();
            foreach (Message district in root.Children(4)) {
                ulong neighborhoodId = district.Number(1);
                string districtName = district.Text(3);
                if (neighborhoodId != 0 && !districtNames.ContainsKey(neighborhoodId))
                    districtNames.Add(neighborhoodId, districtName);

                foreach (Message lot in district.Children(5)) {
                    ulong zoneId = lot.Number(2);
                    if (zoneId == 0) continue;
                    var owners = new List<ulong>();
                    foreach (Message owner in lot.Children(4)) {
                        ulong ownerId = owner.Number(3);
                        if (ownerId != 0) owners.Add(ownerId);
                    }
                    Add(lotLinks, zoneId, new LotRecord {
                        NeighborhoodId = neighborhoodId, NeighborhoodName = districtName, Owners = owners,
                        VenueId = lot.Number(7), Name = lot.Text(3), LotDescriptionId = lot.Number(1)
                    });
                }
            }

            var knownZones = new HashSet<ulong>();
            foreach (Message zone in root.Children(7)) {
                ulong zoneId = zone.Number(1);
                if (zoneId == 0) continue;
                if (!knownZones.Add(zoneId))
                    throw new InvalidDataException("기준 세이브에 중복된 부지 ID가 있습니다.");
                ulong neighborhoodId = zone.Number(10);
                ulong rawWorldId = zone.Number(3);
                if (rawWorldId > UInt32.MaxValue) throw new InvalidDataException("월드 ID가 범위를 벗어났습니다.");
                ulong rawLotId = zone.Number(4);
                ulong occupant = zone.Number(6);
                List<LotRecord> candidates;
                lotLinks.TryGetValue(zoneId, out candidates);
                LotRecord lot = candidates != null && candidates.Count == 1 ? candidates[0] : null;
                bool linked = lot != null && neighborhoodId != 0 && lot.NeighborhoodId == neighborhoodId;
                List<ulong> reverse;
                homes.TryGetValue(zoneId, out reverse);
                string districtName;
                districtNames.TryGetValue(neighborhoodId, out districtName);
                ulong lotDescriptionId = zone.Number(12);

                snapshot.Lots.Add(new LotEntry {
                    ZoneId = zoneId, NeighborhoodId = neighborhoodId, WorldId = (uint)rawWorldId,
                    LotId = rawLotId <= UInt32.MaxValue ? (uint)rawLotId : 0,
                    VenueId = linked ? lot.VenueId : 0,
                    OccupantId = occupant,
                    ActivePlexId = zone.Number(18),
                    MasterZoneObjectDataId = zone.Number(19),
                    LotDescriptionId = lotDescriptionId,
                    HasNeighborhoodLink = linked && lot.LotDescriptionId != 0 && lot.LotDescriptionId == lotDescriptionId,
                    Name = NameOr(zone.Text(2), NameOr(linked ? lot.Name : null, "부지 " + zoneId.ToString("X16", CultureInfo.InvariantCulture))),
                    WorldName = NameOr(linked ? lot.NeighborhoodName : districtName, "월드 " + rawWorldId.ToString("X8", CultureInfo.InvariantCulture)),
                    Status = Occupancy(linked, occupant, linked ? lot.Owners : null, reverse, knownFamilies),
                    VenueLabel = LotDetailsData.VenueLabel(linked ? lot.VenueId : 0)
                });
            }
            if (snapshot.Lots.Count == 0 || snapshot.Families.Count == 0)
                throw new InvalidDataException("세이브에 표시할 부지 또는 가족 데이터가 없습니다.");
            LoadLotDetails(snapshot, installationPath);
            return snapshot;
        }

        private static void LoadLotDetails(SaveSnapshot snapshot, string installationPath)
        {
            var details = LotDetailsData.Load(installationPath);
            foreach (var site in snapshot.Lots.GroupBy(lot => Tuple.Create(lot.WorldId, lot.LotId))) {
                LotEntry[] units = site.ToArray();
                bool shared = site.Key.Item1 != 0 && site.Key.Item2 != 0 && units.Length > 1;
                foreach (LotEntry lot in units) {
                    lot.SharedPhysicalLot = shared;
                    LotDetails info;
                    if (lot.HasNeighborhoodLink && details.TryGetValue(lot.LotDescriptionId, out info) &&
                        info != null && info.LotId == lot.LotId)
                        lot.Details = info;
                    lot.IsOrdinaryResidential = lot.VenueId == 28614 && lot.Details != null && lot.WorldId != 0 && !lot.IsPlex;
                }
                LotEntry first = units[0];
                // Classic apartments and penthouses are separate home zones sharing one building.
                // Every unit must have its own nonzero plex number and the same building description and master object.
                bool residentialPlex = first.WorldId != 0 && first.LotId != 0 &&
                    first.MasterZoneObjectDataId != 0 && units.All(lot =>
                        lot.VenueId == 28614 && lot.Details != null && lot.ActivePlexId != 0 &&
                        lot.MasterZoneObjectDataId == first.MasterZoneObjectDataId &&
                        lot.LotDescriptionId == first.LotDescriptionId && lot.NeighborhoodId == first.NeighborhoodId) &&
                    units.Select(lot => lot.ActivePlexId).Distinct().Count() == units.Length;
                if (residentialPlex)
                    foreach (LotEntry unit in units)
                    {
                        unit.IsResidentialPlex = true;
                        unit.VenueLabel = "아파트·펜트하우스";
                    }
            }
        }

        private static Dictionary<ulong, List<ulong>> LoadSims(Message root, SaveSnapshot snapshot)
        {
            var byFamily = new Dictionary<ulong, List<ulong>>();
            var ambiguous = new HashSet<ulong>();
            using (SHA256 sha = SHA256.Create()) {
                foreach (Message record in root.Children(6)) {
                    ulong id = record.Number(1);
                    ulong householdId = record.Number(4);
                    if (householdId != 0) Add(byFamily, householdId, id);
                    if (id == 0 || ambiguous.Contains(id)) continue;
                    if (snapshot.SimsById.ContainsKey(id)) {
                        snapshot.SimsById.Remove(id);
                        ambiguous.Add(id);
                        continue;
                    }
                    var sim = new SavedSim {
                        Id = id,
                        HouseholdId = householdId,
                        FirstName = record.Text(5), LastName = record.Text(6),
                        GenderFlags = record.OptionalNumber(7), AgeFlags = record.OptionalNumber(8),
                        SpeciesCode = record.OptionalNumber(60),
                        SkinToneId = record.Number(10),
                        SignificantOtherId = record.Number(15), FianceId = record.Number(68),
                        HasLocalizedName = record.Number(49) != 0 || record.Number(55) != 0 || record.Number(56) != 0,
                        FaceHash = record.PayloadHash(18, sha), GeneticsHash = record.PayloadHash(28, sha),
                        OutfitHash = record.PayloadHash(21, sha)
                    };
                    sim.Name = NameOr((sim.FirstName + " " + sim.LastName).Trim(), "심 " + id.ToString("X16", CultureInfo.InvariantCulture));
                    ReadSimAttributes(record, sim);
                    try {
                        sim.CasParts.AddRange(record.Child(21).Children(1)
                            .SelectMany(outfit => outfit.Children(5)).SelectMany(parts => parts.CasPartIds())
                            .Where(value => value != 0).Distinct());
                    } catch (InvalidDataException) { sim.CasParts.Clear(); }
                    snapshot.SimsById.Add(id, sim);
                }
            }
            return byFamily;
        }

        internal static SavedSim ReadTraySim(byte[] data, int start, int length, string name)
        {
            Message record = Message.Parse(data, start, length);
            var sim = new SavedSim {
                Name = name, Id = record.Number(1), AgeFlags = record.OptionalNumber(8), SpeciesCode = record.OptionalNumber(60),
                FirstName = record.Text(5), LastName = record.Text(6),
                TrayElapsedDays = record.Float(13),
                SignificantOtherId = record.Number(15), FianceId = record.Number(68)
            };
            ReadSimAttributes(record, sim);
            return sim;
        }

        private static void ReadSimAttributes(Message record, SavedSim sim)
        {
            Message attributes = record.Child(30);
            sim.DeathType = attributes.Child(7).Number(1);
            sim.IsDeceased = sim.DeathType != 0;
            try {
                Message occult = attributes.Child(17);
                sim.OccultTypes = occult.Number(1);
                sim.ActiveOccultType = occult.Number(2);
                if (sim.ActiveOccultType == 0) sim.ActiveOccultType = 1;
                sim.PendingOccultType = occult.Number(4);
                sim.OccultFormAvailable = occult.OptionalNumber(5).GetValueOrDefault(1) == 1;
                foreach (Message form in occult.Children(3)) {
                    sim.HasOccultAppearance = true;
                    if (form.HasPayload(12) && form.Child(21).Children(1).Any())
                        sim.OccultForms.Add(form.Number(1));
                }
                var pregnancy = attributes.Child(8);
                sim.HasPregnancy = pregnancy.RepeatedIds(2, true).Any(id => id != 0) ||
                    pregnancy.Number(4) != 0 || pregnancy.Number(6) != 0 || record.Float(48).GetValueOrDefault() != 0;
                sim.HasBaseAppearance = record.HasPayload(18) && record.HasPayload(28) && record.Child(21).Children(1).Any();
                sim.HasUncopyableAlienAppearance = record.Number(62) != 0 || record.HasField(63) || record.HasField(75) || record.HasField(76);
                sim.HasPendingAlienSeed = sim.PendingOccultType == SimOccultCatalog.Alien && sim.OccultTypes <= 1 && sim.ActiveOccultType == 1 &&
                    sim.OccultForms.SetEquals(new[] { SimOccultCatalog.Human }) && occult.Children(3).Count() == 1;
            }
            catch (InvalidDataException) {
                sim.OccultFormAvailable = false;
            }
            sim.Traits.AddRange(attributes.Child(10).RepeatedIds(1, false).Where(value => value != 0).Distinct());
            SimOccultCatalog.DetectGhostTrait(sim);
            foreach (Message current in attributes.Child(13).Children(1)) {
                ulong tuningId = current.Number(1);
                if (tuningId != 0) sim.Skills.Add(new SavedSkill { TuningId = tuningId, RawValue = current.Float(2) });
            }
            foreach (Message current in attributes.Child(14).Children(1)) {
                ulong? type = current.OptionalNumber(1);
                ulong target = current.Number(2);
                if (type.HasValue && target != 0)
                    sim.FamilyRelations.Add(new SavedFamilyRelation { TypeCode = type.Value, TargetSimId = target });
            }
        }

        private static ExistingFamily ReadFamily(Message record, ulong id, ulong home, List<ulong> candidates, SaveSnapshot snapshot)
        {
            var declared = record.Child(11).RepeatedIds(1, true).ToArray();
            var active = candidates ?? new List<ulong>();
            IEnumerable<ulong> displayed = declared.Length != 0 ? (IEnumerable<ulong>)declared : active;
            var family = new ExistingFamily {
                Id = id, HomeZone = home, LastPlayedSimId = record.Number(9),
                Name = NameOr(record.Text(3), "가족 " + id.ToString("X16", CultureInfo.InvariantCulture)),
                Description = record.Text(18), Funds = record.OptionalNumber(5)
            };
            ulong[] displayIds = displayed.Where(value => value != 0).Distinct().ToArray();
            foreach (ulong simId in displayIds) {
                SavedSim sim = snapshot.FindSim(simId);
                if (sim != null && sim.HouseholdId == id) family.Roster.Add(sim);
            }
            family.Members = displayIds.Length;
            family.RosterVerified = declared.Length != 0 && declared.Length == displayIds.Length &&
                family.Roster.Count == displayIds.Length && active.Count == displayIds.Length &&
                new HashSet<ulong>(active).SetEquals(displayIds);
            return family;
        }

        private static string Occupancy(bool linked, ulong occupant, List<ulong> owners, List<ulong> homes, HashSet<ulong> knownFamilies)
        {
            if (!linked) return "unknown";
            int homeCount = homes == null ? 0 : homes.Count;
            if (occupant == 0 && owners.Count == 0 && homeCount == 0) return "free";
            if (occupant != 0 && knownFamilies.Contains(occupant) && owners.Count == 1 && homeCount == 1 &&
                owners[0] == occupant && homes[0] == occupant) return "occupied";
            return "conflict";
        }

        private static void Add<T>(Dictionary<ulong, List<T>> index, ulong key, T value)
        {
            List<T> values;
            if (!index.TryGetValue(key, out values)) {
                values = new List<T>();
                index.Add(key, values);
            }
            values.Add(value);
        }

        private static string NameOr(string name, string fallback)
        {
            return String.IsNullOrWhiteSpace(name) ? fallback : name;
        }

        private static string Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) {
                byte[] hash = sha.ComputeHash(bytes);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        public static byte[] ReadSaveGameData(string file)
        {
            return Data(File.ReadAllBytes(file));
        }

        private static byte[] Data(byte[] container)
        {
            if (container.Length < HeaderLength || container[0] != 'D' || container[1] != 'B' ||
                container[2] != 'P' || container[3] != 'F')
                throw new InvalidDataException("DBPF 세이브 헤더를 읽을 수 없습니다.");
            uint shortOffset = U32(container, 40);
            ulong indexOffset = shortOffset != 0 ? shortOffset : U64(container, 64);
            ulong indexLength = U32(container, 44);
            if (indexOffset < HeaderLength || indexOffset > (ulong)container.Length ||
                indexLength > (ulong)container.Length - indexOffset)
                throw new InvalidDataException("DBPF 리소스 인덱스의 위치가 파일 범위를 벗어났습니다.");
            uint count = U32(container, 36);
            int indexPosition = (int)indexOffset;
            int indexEnd = (int)(indexOffset + indexLength);
            uint flags = Take32(container, ref indexPosition, indexEnd);
            if (flags > 7 || count == 0) throw new InvalidDataException("지원하지 않는 DBPF 인덱스입니다.");
            uint commonType = (flags & 1) != 0 ? Take32(container, ref indexPosition, indexEnd) : 0;
            if ((flags & 2) != 0) Take32(container, ref indexPosition, indexEnd);
            if ((flags & 4) != 0) Take32(container, ref indexPosition, indexEnd);

            byte[] payload = null;
            for (uint i = 0; i < count; i++) {
                uint type = (flags & 1) != 0 ? commonType : Take32(container, ref indexPosition, indexEnd);
                if ((flags & 2) == 0) Take32(container, ref indexPosition, indexEnd); // Group
                if ((flags & 4) == 0) Take32(container, ref indexPosition, indexEnd); // Instance high
                Take32(container, ref indexPosition, indexEnd); // Instance low
                uint offset = Take32(container, ref indexPosition, indexEnd);
                uint storedField = Take32(container, ref indexPosition, indexEnd);
                uint decodedSize = Take32(container, ref indexPosition, indexEnd);
                uint compression = (storedField & 0x80000000) != 0 ? Take32(container, ref indexPosition, indexEnd) & 0xffff : 0;
                uint storedSize = storedField & 0x7fffffff;
                if (type != 0x0d) continue;
                if (payload != null) throw new InvalidDataException("SaveGameData 리소스가 여러 개입니다.");
                if (offset < HeaderLength || (ulong)offset + storedSize > (ulong)container.Length ||
                    decodedSize == 0 || decodedSize > MaximumPayload)
                    throw new InvalidDataException("SaveGameData 리소스가 지원 범위를 벗어났습니다.");
                payload = DecodeDbpfResource(container, (int)offset, (int)storedSize, compression, (int)decodedSize);
            }
            if (payload == null) throw new InvalidDataException("SaveGameData 리소스가 없습니다.");
            return payload;
        }

        internal static byte[] DecodeDbpfResource(byte[] container, int start, int storedSize, uint compression, int length)
        {
            if (compression == 0xffff || compression == 0xfffe) return RefPack(container, start, start + storedSize, length);
            if (compression == 0x5a42) return Inflate(container, start, storedSize, length);
            if (compression != 0 || storedSize != length) throw new InvalidDataException("지원하지 않는 리소스 압축 방식입니다.");
            byte[] raw = new byte[length];
            Buffer.BlockCopy(container, start, raw, 0, length);
            return raw;
        }

        private static byte[] RefPack(byte[] input, int start, int end, int decodedLength)
        {
            int pos = start;
            int tag = TakeByte(input, ref pos, end);
            if (TakeByte(input, ref pos, end) != 0xfb) throw new InvalidDataException("지원하지 않는 RefPack 헤더입니다.");
            int width = (tag & 0x80) != 0 ? 4 : 3;
            if ((tag & 1) != 0) for (int i = 0; i < width; i++) TakeByte(input, ref pos, end);
            uint claimedLength = 0;
            for (int i = 0; i < width; i++) claimedLength = (claimedLength << 8) | TakeByte(input, ref pos, end);
            if (claimedLength != decodedLength) throw new InvalidDataException("RefPack 데이터 길이가 일치하지 않습니다.");

            byte[] output = new byte[decodedLength];
            int destination = 0;
            bool stopped = false;
            while (!stopped && pos < end) {
                int command = TakeByte(input, ref pos, end);
                int literal, copy = 0, back = 0;
                if (command < 128) {
                    int a = TakeByte(input, ref pos, end);
                    literal = command & 3;
                    copy = ((command & 28) >> 2) + 3;
                    back = ((command & 96) << 3) + a + 1;
                } else if (command < 192) {
                    int a = TakeByte(input, ref pos, end);
                    int b = TakeByte(input, ref pos, end);
                    literal = a >> 6;
                    copy = (command & 63) + 4;
                    back = ((a & 63) << 8) + b + 1;
                } else if (command < 224) {
                    int a = TakeByte(input, ref pos, end);
                    int b = TakeByte(input, ref pos, end);
                    int c = TakeByte(input, ref pos, end);
                    literal = command & 3;
                    copy = ((command & 12) << 6) + c + 5;
                    back = ((command & 16) << 12) + (a << 8) + b + 1;
                } else if (command < 252) {
                    literal = ((command & 31) << 2) + 4;
                } else {
                    literal = command & 3;
                    stopped = true;
                }
                if (literal > end - pos || literal + copy > output.Length - destination || (copy != 0 && back > destination + literal))
                    throw new InvalidDataException("RefPack 명령이 데이터 범위를 벗어났습니다.");
                Buffer.BlockCopy(input, pos, output, destination, literal);
                pos += literal;
                destination += literal;
                for (int i = 0; i < copy; i++) {
                    output[destination] = output[destination - back];
                    destination++;
                }
            }
            if (destination != output.Length) throw new InvalidDataException("RefPack 해제 결과 길이가 일치하지 않습니다.");
            return output;
        }

        private static byte[] Inflate(byte[] source, int start, int storedSize, int length)
        {
            if (storedSize < 6 || (source[start] & 15) != 8 || (source[start] >> 4) > 7 ||
                ((source[start] << 8) | source[start + 1]) % 31 != 0 || (source[start + 1] & 32) != 0)
                throw new InvalidDataException("지원하지 않는 zlib 헤더입니다.");
            byte[] raw = new byte[length];
            using (var compressed = new MemoryStream(source, start + 2, storedSize - 6, false))
            using (var stream = new DeflateStream(compressed, CompressionMode.Decompress)) {
                int position = 0;
                while (position < raw.Length) {
                    int read = stream.Read(raw, position, raw.Length - position);
                    if (read == 0) throw new InvalidDataException("zlib 해제 결과가 짧습니다.");
                    position += read;
                }
                if (stream.ReadByte() != -1) throw new InvalidDataException("zlib 해제 결과가 예상보다 큽니다.");
            }
            uint a = 1, b = 0;
            foreach (byte next in raw) {
                a = (a + next) % 65521;
                b = (b + a) % 65521;
            }
            int checksum = start + storedSize - 4;
            uint expected = ((uint)source[checksum] << 24) | ((uint)source[checksum + 1] << 16) |
                ((uint)source[checksum + 2] << 8) | source[checksum + 3];
            if (((b << 16) | a) != expected) throw new InvalidDataException("zlib 검사값이 일치하지 않습니다.");
            return raw;
        }

        private static byte TakeByte(byte[] data, ref int pos, int end)
        {
            if (pos >= end) throw new InvalidDataException("데이터가 도중에 잘렸습니다.");
            return data[pos++];
        }

        private static uint Take32(byte[] data, ref int pos, int end)
        {
            if (end - pos < 4) throw new InvalidDataException("DBPF 인덱스가 도중에 잘렸습니다.");
            uint value = U32(data, pos);
            pos += 4;
            return value;
        }

        private static uint U32(byte[] data, int at)
        {
            return (uint)data[at] | ((uint)data[at + 1] << 8) | ((uint)data[at + 2] << 16) | ((uint)data[at + 3] << 24);
        }

        private static ulong U64(byte[] data, int at)
        {
            return U32(data, at) | ((ulong)U32(data, at + 4) << 32);
        }

        private static ulong Varint(byte[] data, ref int position, int end)
        {
            ulong value = 0;
            for (int shift = 0; shift <= 63; shift += 7) {
                byte next = TakeByte(data, ref position, end);
                if (shift == 63 && next > 1) throw new InvalidDataException("Protobuf 숫자가 64비트 범위를 벗어났습니다.");
                value |= (ulong)(next & 127) << shift;
                if (next < 128) return value;
            }
            throw new InvalidDataException("잘못된 Protobuf 숫자입니다.");
        }

        private sealed class Message
        {
            private struct Field
            {
                public int Wire, Start, Length;
                public ulong Number;
            }

            private readonly byte[] data;
            private readonly Dictionary<int, List<Field>> fields = new Dictionary<int, List<Field>>();

            private Message(byte[] data, int pos, int end)
            {
                this.data = data;
                while (pos < end) {
                    ulong tag = Varint(data, ref pos, end);
                    int wire = (int)(tag & 7);
                    if (tag < 8 || tag > UInt32.MaxValue) throw new InvalidDataException("잘못된 Protobuf 태그입니다.");
                    var field = new Field { Wire = wire };
                    switch (wire) {
                        case 0:
                            field.Number = Varint(data, ref pos, end);
                            break;
                        case 1:
                            if (end - pos < 8) throw new InvalidDataException("64비트 필드가 도중에 잘렸습니다.");
                            field.Number = U64(data, pos);
                            pos += 8;
                            break;
                        case 2:
                            ulong size = Varint(data, ref pos, end);
                            if (size > (ulong)(end - pos)) throw new InvalidDataException("Protobuf 필드 길이가 범위를 벗어났습니다.");
                            field.Start = pos;
                            field.Length = (int)size;
                            pos += field.Length;
                            break;
                        case 5:
                            field.Start = pos;
                            field.Number = Take32(data, ref pos, end);
                            break;
                        default:
                            throw new InvalidDataException("지원하지 않는 Protobuf 필드 형식입니다.");
                    }
                    int number = (int)(tag >> 3);
                    List<Field> entries;
                    if (!fields.TryGetValue(number, out entries)) {
                        entries = new List<Field>();
                        fields.Add(number, entries);
                    }
                    entries.Add(field);
                }
            }

            public static Message Parse(byte[] data) { return new Message(data, 0, data.Length); }
            public static Message Parse(byte[] data, int start, int length) { return new Message(data, start, start + length); }

            private bool TrySingle(int number, out Field field)
            {
                List<Field> entries;
                if (!fields.TryGetValue(number, out entries)) {
                    field = new Field();
                    return false;
                }
                if (entries.Count != 1) throw new InvalidDataException("단일 Protobuf 필드에 값이 두 개 이상 있습니다.");
                field = entries[0];
                return true;
            }

            public ulong Number(int number)
            {
                Field field;
                if (!TrySingle(number, out field)) return 0;
                if (field.Wire == 2) throw new InvalidDataException("숫자 필드의 형식이 다릅니다.");
                return field.Number;
            }

            public ulong? OptionalNumber(int number)
            {
                Field field;
                if (!TrySingle(number, out field)) return null;
                if (field.Wire != 0 && field.Wire != 1) throw new InvalidDataException("정수 필드의 형식이 다릅니다.");
                return field.Number;
            }

            public float? Float(int number)
            {
                Field field;
                if (!TrySingle(number, out field)) return null;
                if (field.Wire != 5) throw new InvalidDataException("소수 필드의 형식이 다릅니다.");
                float result = BitConverter.ToSingle(data, field.Start);
                return !Single.IsNaN(result) && !Single.IsInfinity(result) ? (float?)result : null;
            }

            public string PayloadHash(int number, SHA256 sha)
            {
                Field field;
                if (!TrySingle(number, out field)) return null;
                if (field.Wire != 2) throw new InvalidDataException("원본 메시지 필드의 형식이 다릅니다.");
                return field.Length == 0 ? null : BitConverter.ToString(sha.ComputeHash(data, field.Start, field.Length)).Replace("-", "").ToLowerInvariant();
            }

            public bool HasPayload(int number)
            {
                Field field;
                return TrySingle(number, out field) && field.Wire == 2 && field.Length != 0;
            }

            public bool HasField(int number) { return fields.ContainsKey(number); }

            public string Text(int number)
            {
                Field field;
                if (!TrySingle(number, out field)) return String.Empty;
                if (field.Wire != 2) throw new InvalidDataException("문자열 필드의 형식이 다릅니다.");
                return Encoding.UTF8.GetString(data, field.Start, field.Length);
            }

            public Message Child(int number)
            {
                Field field;
                if (!TrySingle(number, out field)) return new Message(data, 0, 0);
                return Child(field);
            }

            private Message Child(Field field)
            {
                if (field.Wire != 2) throw new InvalidDataException("중첩 메시지의 형식이 다릅니다.");
                return new Message(data, field.Start, field.Start + field.Length);
            }

            public IEnumerable<Message> Children(int number)
            {
                List<Field> entries;
                if (!fields.TryGetValue(number, out entries)) yield break;
                foreach (Field field in entries) yield return Child(field);
            }

            public IEnumerable<ulong> RepeatedIds(int number, bool fixed64)
            {
                List<Field> entries;
                if (!fields.TryGetValue(number, out entries)) yield break;
                int directWire = fixed64 ? 1 : 0;
                foreach (Field field in entries) {
                    if (field.Wire == directWire) { yield return field.Number; continue; }
                    if (field.Wire != 2 || (fixed64 && field.Length % 8 != 0))
                        throw new InvalidDataException("반복 ID 목록의 형식이 다릅니다.");
                    int end = field.Start + field.Length;
                    int position = field.Start;
                    while (position < end) {
                        if (!fixed64) { yield return Varint(data, ref position, end); continue; }
                        yield return U64(data, position);
                        position += 8;
                    }
                }
            }

            public IEnumerable<ulong> CasPartIds()
            {
                List<Field> entries;
                if (!fields.TryGetValue(1, out entries)) yield break;
                foreach (Field field in entries) {
                    if (field.Wire != 2) { yield return field.Number; continue; }
                    if (field.Length % 8 != 0) throw new InvalidDataException("Malformed packed outfit IDs.");
                    for (int position = field.Start; position < field.Start + field.Length; position += 8)
                        yield return U64(data, position);
                }
            }
        }
    }
}
