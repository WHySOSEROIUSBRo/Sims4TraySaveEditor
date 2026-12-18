using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 3 && args[0] == "--self-test")
            {
                return SelfTest(args[1], args[2]);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new PlannerForm(DefaultProfile()));
            return 0;
        }

        internal static string DefaultProfile()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Electronic Arts", "The Sims 4");
        }

        internal static List<string> ManualSaves(string profile)
        {
            string root = Path.Combine(profile, "saves");
            if (!Directory.Exists(root)) return new List<string>();
            return Directory.EnumerateFiles(root, "Slot_*.save", SearchOption.TopDirectoryOnly)
                .Where(path => ManualSlot(path) > 0 && ManualSlot(path) != uint.MaxValue)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ThenByDescending(ManualSlot)
                .ToList();
        }

        internal static uint ManualSlot(string path)
        {
            string filename = Path.GetFileNameWithoutExtension(path);
            uint slot;
            return filename.Length == 13 && filename.StartsWith("Slot_", StringComparison.OrdinalIgnoreCase)
                && uint.TryParse(filename.Substring(5), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out slot)
                ? slot : 0;
        }

        internal static bool SlotOccupied(string directory, uint slot)
        {
            if (!Directory.Exists(directory)) return false;
            string name = String.Format(CultureInfo.InvariantCulture, "Slot_{0:x8}.save", slot);
            return Directory.EnumerateFiles(directory, "Slot_*", SearchOption.TopDirectoryOnly).Any(path =>
                Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(path).StartsWith(name + ".ver", StringComparison.OrdinalIgnoreCase));
        }

        private static int SelfTest(string profile, string reportPath)
        {
            try
            {
                var families = TrayLibrary.Load(profile, false);
                var candidates = families.Where(QuickPlacement.CanSelectFamily).ToList();
                string source = ManualSaves(profile).FirstOrDefault();
                if (source == null) throw new InvalidDataException("No manual save was found in the test profile.");
                SaveSnapshot snapshot = SaveCatalog.Load(source);
                var eligible = snapshot.Lots.Where(PlacementRules.CanAssign).ToList();
                if (candidates.Count < 2 || snapshot.SlotId != ManualSlot(source) || eligible.Count < 2)
                    throw new InvalidDataException("The test needs a matching save slot, two eligible Tray households, and two vacant residential lots.");
                var plans = new List<Placement>();
                Placement first = PlacementRules.Add(plans, candidates[0], eligible[0], "", 0UL);
                string rejection = null;
                try { PlacementRules.Add(plans, candidates[1], eligible[0], "", null); }
                catch (InvalidOperationException error) { rejection = error.Message; }
                if (rejection == null || plans.Count != 1)
                    throw new InvalidDataException("부지 중복 예약을 막지 못했습니다.");
                PlacementRules.Add(plans, candidates[1], eligible[1], "", null);
                string csv = PlacementRules.ToCsv(snapshot, plans);
                if (plans.Count != 2 || !csv.Contains(first.TargetName) || !csv.Contains(first.SourceName))
                    throw new InvalidDataException("배치표를 검증하지 못했습니다.");
                string text = String.Format(
                    "families={0}\r\nvalidRosters={1}\r\nselectedSave={2}\r\nslot={3:x}\r\n"
                    + "lots={4}\r\nassignableLots={5}\r\nplanned={6}\r\nduplicateRejected={7}\r\n"
                    + "csvVerified=True\r\nassignableFamilies={8}\r\ntotalSims={9}\r\n",
                    families.Count, families.Count(f => f.Members.Count > 0), Path.GetFileName(source),
                    snapshot.SlotId, snapshot.Lots.Count, eligible.Count, plans.Count, rejection,
                    candidates.Count, families.Sum(f => f.Members.Count));
                File.WriteAllText(reportPath, text, new UTF8Encoding(true));
                return 0;
            }
            catch (Exception error)
            {
                File.WriteAllText(reportPath, error.ToString(), new UTF8Encoding(true));
                return 1;
            }
        }
    }

    internal sealed class Placement
    {
        public string SourceName;
        public string TrayFile;
        public string TrayDigest;
        public string Members;
        public ulong ZoneId;
        public string World;
        public string TargetName;
        public string DesiredName;
        public ulong? DesiredFunds;
        public string DesiredDescription;
        public EditorSaveChange[] MemberEdits;
        public ulong[] TrayExcludedSimIds;

        public string DisplayName { get { return String.IsNullOrWhiteSpace(DesiredName) ? SourceName : DesiredName; } }
    }

    internal static class PlacementRules
    {
        internal static bool CanAssign(LotEntry lot)
        {
            return lot != null && lot.VenueId == 28614UL && lot.ZoneId != 0
                && lot.IsSupportedResidential && lot.OccupantId == 0 && lot.Status == "free";
        }

        internal static bool CanAssignAfterEviction(LotEntry lot)
        {
            return lot != null && lot.VenueId == 28614UL && lot.ZoneId != 0 && lot.IsSupportedResidential &&
                lot.OccupantId != 0 && lot.Status == "occupied";
        }

        internal static Placement Add(List<Placement> queue, TrayFamily family, LotEntry lot, string name, ulong? funds,
            bool evictionQueued = false)
        {
            if (family == null || family.Members.Count == 0)
                throw new InvalidOperationException("가구원 정보를 읽은 가족을 선택하세요.");
            if (!CanAssign(lot) && !(evictionQueued && CanAssignAfterEviction(lot)))
                throw new InvalidOperationException(EditorLocale.Text("입주 가능한 빈 주거 부지 또는 아파트 세대를 선택하세요.",
                    "Select a vacant supported residential lot or apartment unit."));
            if (queue.Any(item => item.ZoneId == lot.ZoneId))
                throw new InvalidOperationException("이미 배치표에 예약된 부지입니다.");
            if (queue.Any(item => String.Equals(item.TrayFile, family.FileName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("이미 배치표에 넣은 가족입니다.");
            var placement = new Placement
            {
                SourceName = family.Name, TrayFile = family.FileName, TrayDigest = family.Digest,
                Members = String.Join(" / ", family.Members), ZoneId = lot.ZoneId,
                World = lot.WorldName, TargetName = lot.Name, DesiredName = (name ?? String.Empty).Trim(), DesiredFunds = funds
            };
            queue.Add(placement);
            return placement;
        }

        private static string CsvCell(string value)
        {
            string text = value ?? "";
            string trimmed = text.TrimStart();
            if (trimmed.Length > 0 && "=+-@".IndexOf(trimmed[0]) >= 0) text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        internal static string ToCsv(SaveSnapshot save, List<Placement> records)
        {
            var builder = new StringBuilder();
            builder.AppendLine(EditorLocale.Text("기준 파일,기준 세이브 SHA256,Tray 가족,Tray 파일,구성원,지역,부지,부지 ID,변경할 가족명,변경할 자금",
                "Source file,Source save SHA256,Tray household,Tray file,Members,World,Lot,Zone ID,New household name,New funds"));
            foreach (Placement record in records)
            {
                LotEntry lot = save.Lots.FirstOrDefault(site => site.ZoneId == record.ZoneId);
                string[] row = {
                    Path.GetFileName(save.Path), save.Fingerprint, record.SourceName, record.TrayFile, record.Members,
                    lot == null ? record.World : EditorLocale.World(EditorLocale.WorldKey(lot)),
                    lot == null ? record.TargetName : EditorLocale.Lot(lot), "0x" + record.ZoneId.ToString("x16"),
                    record.DesiredName, record.DesiredFunds.HasValue ?
                    record.DesiredFunds.Value.ToString(CultureInfo.InvariantCulture) : ""
                };
                builder.AppendLine(String.Join(",", row.Select(CsvCell)));
            }
            return builder.ToString();
        }
    }
}
