using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SimsTrayPlanner
{
    internal sealed class FamilyDependencyAuditRow
    {
        public string Kind, Status, Name, Key, Detail;
        public IList<string> Sources = new List<string>();
    }

    internal sealed class FamilyDependencyAuditResult
    {
        public IList<FamilyDependencyAuditRow> Rows = new List<FamilyDependencyAuditRow>();
        public IList<string> Notes = new List<string>();
        public bool ScanComplete;
        public int MissingCc, MissingDlc, UnverifiedCc, UnverifiedDlc;
    }

    internal static class FamilyDependencyAudit
    {
        private static readonly Regex PackCode = new Regex(@"^(EP|GP|SP|FP)[0-9]{2,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PackInstruction = new Regex(@"^PackedFile\s+((?:\*\/)*\*\.package)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PriorityInstruction = new Regex(@"^Priority\s+-?\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ScriptFolder = new Regex(
            @"^(?:DD(?:Animations|Body|Interactions|Modules|Objects|Requirements)|SS(?:Animations|Modules|Parts)|mod_data|fomod|_fomodimages|(?:devious[ _-]?desires|wicked[ _-]?whims|wonderful[ _-]?whims|mc[ _-]?command[ _-]?center|basemental)(?:[ _-].*)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private enum Scope { Mods, Base, Pack, Delta, Reference }

        private sealed class Candidate
        {
            public Scope Scope;
            public string ReadablePath, Pack;
            public FileInfo File;
            public FamilyPackageEntry Entry;
        }

        private sealed class ScanState
        {
            public readonly Dictionary<ulong, List<Candidate>> Matches;
            public readonly HashSet<string> PackDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> IndexedPacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, FamilyDependencyAuditRow> PackRows = new Dictionary<string, FamilyDependencyAuditRow>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Notes = new List<string>();
            public readonly int[] FileCounts = new int[5];
            public readonly CancellationToken Token;
            public readonly HashSet<int> ModDepths = new HashSet<int>();
            public int Errors, ReferenceErrors, ExcludedScriptFolders, ExcludedScriptPackages;

            public ScanState(IEnumerable<ulong> ids, CancellationToken token)
            {
                Matches = ids.Where(id => id != 0).Distinct().ToDictionary(id => id, id => new List<Candidate>());
                Token = token;
            }

            public void Error(string location, string reason, bool reference = false)
            {
                if (reference) ReferenceErrors++; else Errors++;
                if (Errors + ReferenceErrors <= 14) Notes.Add(location + " · " + reason);
            }
        }

        internal static FamilyDependencyAuditResult Scan(string profile, IEnumerable<ulong> casParts,
            CancellationToken cancellationToken, string gameRoot = null, IEnumerable<string> referencePackages = null)
        {
            if (String.IsNullOrWhiteSpace(profile)) throw new ArgumentException("심즈 4 프로필 폴더가 필요합니다.", "profile");
            if (casParts == null) throw new ArgumentNullException("casParts");
            cancellationToken.ThrowIfCancellationRequested();
            var scan = new ScanState(casParts, cancellationToken);
            var result = new FamilyDependencyAuditResult();
            if (scan.Matches.Count == 0)
            {
                result.Notes.Add("이 선택 항목에서 검사할 수 있는 의상 CASP ID를 읽지 못했습니다.");
                return result;
            }
            string mods = Path.Combine(Path.GetFullPath(profile), "Mods");
            ReadModDepths(mods, scan);
            ScanDirectory(mods, "Mods", Scope.Mods, null, 0, scan);
            if (String.IsNullOrWhiteSpace(gameRoot))
            {
                try { gameRoot = WorldMapData.FindInstallation(); }
                catch (Exception error) { NoteReadError(scan, "설치 게임", error); }
            }
            if (String.IsNullOrWhiteSpace(gameRoot)) scan.Error("설치 게임", "설치 폴더를 확인하지 못했습니다.");
            else ScanGame(Path.GetFullPath(gameRoot), scan);
            if (referencePackages != null)
                foreach (string file in referencePackages.Where(path => !String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ScanReference(file, scan);
                }

            result.ScanComplete = scan.Errors == 0;
            foreach (var match in scan.Matches.OrderBy(pair => pair.Key))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Classify(match.Key, match.Value, scan, result);
            }
            foreach (var row in scan.PackRows.Values.OrderBy(row => row.Key, StringComparer.Ordinal)) result.Rows.Add(row);
            result.MissingCc = result.Rows.Count(row => row.Kind == "CC" && row.Status == "missing");
            result.UnverifiedCc = result.Rows.Count(row => row.Kind == "CC" && (row.Status == "unverified" || row.Status == "conflict"));
            result.MissingDlc = result.Rows.Count(row => row.Kind == "DLC" && row.Status == "missing");
            result.UnverifiedDlc = result.Rows.Count(row => row.Kind == "DLC" && (row.Status == "unverified" || row.Status == "conflict"));
            result.Notes.Add(String.Format(CultureInfo.InvariantCulture,
                "검사한 패키지 {0:N0}개 (Mods {1:N0}, 본편 {2:N0}, 팩 {3:N0}, 업데이트 {4:N0}, 참조 {5:N0})",
                scan.FileCounts.Sum(), scan.FileCounts[0], scan.FileCounts[1], scan.FileCounts[2], scan.FileCounts[3], scan.FileCounts[4]));
            result.Notes.Add("의상 CASP 인덱스를 대조했습니다. 의상 외 리소스, 메시·텍스처, 기본 교체 및 게임의 실제 로드·활성 팩은 별도 확인이 필요합니다.");
            if (scan.ExcludedScriptFolders + scan.ExcludedScriptPackages > 0)
                result.Notes.Add(String.Format(CultureInfo.InvariantCulture, "스크립트 및 관련 범위에서 폴더 {0:N0}개와 패키지 {1:N0}개를 제외했습니다.",
                    scan.ExcludedScriptFolders, scan.ExcludedScriptPackages));
            if (scan.Errors + scan.ReferenceErrors > 0)
                result.Notes.Add(String.Format(CultureInfo.InvariantCulture, "읽지 못했거나 확인이 필요한 항목 {0:N0}건", scan.Errors + scan.ReferenceErrors));
            foreach (string note in scan.Notes) result.Notes.Add(note);
            return result;
        }

        private static void NoteReadError(ScanState scan, string location, Exception error)
        {
            if (!IsReadError(error)) throw error;
            scan.Error(location, error.Message);
        }

        private static bool IsReadError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException ||
                error is InvalidDataException || error is FormatException || error is NotSupportedException;
        }

        private static void ReadModDepths(string mods, ScanState scan)
        {
            string path = Path.Combine(mods, "Resource.cfg");
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || IsReparse(file) || file.Length > 256 * 1024)
                {
                    scan.Error("Mods/Resource.cfg", "경로 규칙을 확인하지 못했습니다.");
                    return;
                }
                bool supported = true;
                foreach (string row in File.ReadLines(path, Encoding.UTF8))
                {
                    scan.Token.ThrowIfCancellationRequested();
                    string line = row.Split('#')[0].Trim().Replace('\\', '/');
                    if (line.Length == 0 || PriorityInstruction.IsMatch(line)) continue;
                    Match packed = PackInstruction.Match(line);
                    if (packed.Success) scan.ModDepths.Add(packed.Groups[1].Value.Count(c => c == '/'));
                    else supported = false;
                }
                if (!supported || scan.ModDepths.Count == 0 || scan.ModDepths.Max() > 32)
                {
                    scan.ModDepths.Clear();
                    scan.Error("Mods/Resource.cfg", "일부 경로 규칙을 해석하지 못해 디스크 후보만 조회합니다.");
                }
            }
            catch (Exception error) { NoteReadError(scan, "Mods/Resource.cfg", error); }
        }

        private static void ScanGame(string root, ScanState scan)
        {
            FileSystemInfo[] entries = Entries(root, "설치 게임", scan);
            if (entries == null) return;
            foreach (var entry in entries.OfType<DirectoryInfo>().Where(dir => PackCode.IsMatch(dir.Name)))
                scan.PackDirectories.Add(entry.Name.ToUpperInvariant());
            ScanDirectory(Path.Combine(root, "Data"), "게임/Data", Scope.Base, null, 0, scan);
            if (scan.FileCounts[(int)Scope.Base] == 0) scan.Error("게임/Data", "판독할 본편 패키지가 없습니다.");
            foreach (var pack in scan.PackDirectories.OrderBy(code => code, StringComparer.Ordinal))
                ScanDirectory(Path.Combine(root, pack), "게임/" + pack, Scope.Pack, pack, 0, scan);
            string delta = Path.Combine(root, "Delta");
            if (Directory.Exists(delta)) ScanDirectory(delta, "게임/Delta", Scope.Delta, null, 0, scan);
        }

        internal static void VisitModPackages(string profile, Action<FileInfo> visit, CancellationToken token)
        {
            string mods = Path.Combine(Path.GetFullPath(profile), "Mods");
            var scan = new ScanState(Enumerable.Empty<ulong>(), token);
            ReadModDepths(mods, scan);
            ScanDirectory(mods, "Mods", Scope.Mods, null, 0, scan, visit);
        }

        private static FileSystemInfo[] Entries(string directory, string display, ScanState scan)
        {
            try
            {
                var folder = new DirectoryInfo(directory);
                if (!folder.Exists || IsReparse(folder))
                {
                    scan.Error(display, "폴더를 읽을 수 없거나 별도 위치로 연결되어 있습니다.");
                    return null;
                }
                return folder.GetFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            catch (Exception error)
            {
                NoteReadError(scan, display, error);
                return null;
            }
        }

        private static void ScanDirectory(string directory, string display, Scope scope, string pack, int depth,
            ScanState scan, Action<FileInfo> visit = null)
        {
            scan.Token.ThrowIfCancellationRequested();
            int maximum = scope == Scope.Mods && scan.ModDepths.Count != 0 ? scan.ModDepths.Max() : 32;
            if (depth > maximum)
            {
                if (scope != Scope.Mods || scan.ModDepths.Count == 0) scan.Error(display, "지원하는 조회 깊이를 넘었습니다.");
                return;
            }
            FileSystemInfo[] entries = Entries(directory, display, scan);
            if (entries == null) return;
            var scriptStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scope == Scope.Mods)
            {
                foreach (var script in entries.OfType<FileInfo>().Where(file => HasExtension(file, ".ts4script")))
                    scriptStems.Add(Path.GetFileNameWithoutExtension(script.Name));
                if (depth > 0 && scriptStems.Count != 0)
                {
                    scan.ExcludedScriptFolders++;
                    return;
                }
            }
            foreach (FileSystemInfo entry in entries)
            {
                scan.Token.ThrowIfCancellationRequested();
                string name = entry.Name;
                string entryDisplay = display + "/" + name;
                try
                {
                    var folder = entry as DirectoryInfo;
                    if (folder != null)
                    {
                        if (scope == Scope.Mods && ScriptFolder.IsMatch(name)) { scan.ExcludedScriptFolders++; continue; }
                        string childPack = scope == Scope.Delta && depth == 0 && PackCode.IsMatch(name) ? name.ToUpperInvariant() : pack;
                        ScanDirectory(folder.FullName, entryDisplay, scope, childPack, depth + 1, scan, visit);
                        continue;
                    }
                    var package = entry as FileInfo;
                    if (package == null || !HasExtension(package, ".package")) continue;
                    if (scope == Scope.Mods && scan.ModDepths.Count != 0 && !scan.ModDepths.Contains(depth)) continue;
                    string stem = Path.GetFileNameWithoutExtension(name);
                    if (scope == Scope.Mods && (ScriptFolder.IsMatch(stem) || scriptStems.Contains(stem)))
                    {
                        scan.ExcludedScriptPackages++;
                        continue;
                    }
                    if (visit == null) ScanPackage(package, entryDisplay, scope, pack, scan);
                    else if (package.Exists && !IsReparse(package)) visit(package);
                }
                catch (Exception error) { NoteReadError(scan, entryDisplay, error); }
            }
        }

        private static void ScanReference(string filename, ScanState scan)
        {
            var file = new FileInfo(filename);
            try
            {
                if (!file.Exists || !HasExtension(file, ".package") || ScriptFolder.IsMatch(Path.GetFileNameWithoutExtension(file.Name)))
                {
                    scan.Error("참조/" + file.Name, "참조할 CC 패키지를 확인하지 못했습니다.", true);
                    return;
                }
                for (var folder = file.Directory; folder != null; folder = folder.Parent)
                    if (ScriptFolder.IsMatch(folder.Name) || IsReparse(folder))
                    {
                        scan.Error("참조/" + file.Name, "스크립트 보호 범위 또는 연결된 경로입니다.", true);
                        return;
                    }
                if (file.Directory.GetFiles("*.ts4script").Length != 0)
                {
                    scan.Error("참조/" + file.Name, "스크립트가 포함된 폴더입니다.", true);
                    return;
                }
                ScanPackage(file, "참조/" + file.Name, Scope.Reference, null, scan);
            }
            catch (Exception error)
            {
                if (!IsReadError(error)) throw;
                scan.Error("참조/" + file.Name, error.Message, true);
            }
        }

        private static void ScanPackage(FileInfo file, string display, Scope scope, string pack, ScanState scan)
        {
            if (IsReparse(file)) { scan.Error(display, "외부 경로에 연결되어 있습니다.", scope == Scope.Reference); return; }
            foreach (var entry in FamilyDependencyIndex.Read(file, scan.Token))
            {
                List<Candidate> list;
                if (scan.Matches.TryGetValue(entry.Instance, out list))
                    list.Add(new Candidate { Entry = entry, Scope = scope, Pack = pack, File = file, ReadablePath = display });
            }
            scan.FileCounts[(int)scope]++;
            if (scope == Scope.Pack) scan.IndexedPacks.Add(pack);
        }

        private static bool IsReparse(FileSystemInfo info) { return (info.Attributes & FileAttributes.ReparsePoint) != 0; }
        private static bool HasExtension(FileInfo file, string extension) { return String.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase); }

        private static void Classify(ulong instance, List<Candidate> candidates, ScanState scan, FamilyDependencyAuditResult result)
        {
            string key = "CASP 0x" + instance.ToString("X16", CultureInfo.InvariantCulture);
            var mods = candidates.Where(row => row.Scope == Scope.Mods).ToList();
            var game = candidates.Where(row => row.Scope != Scope.Mods && row.Scope != Scope.Reference).ToList();
            var reference = candidates.Where(row => row.Scope == Scope.Reference).ToList();
            string[] packs = game.Where(row => row.Pack != null).Select(row => row.Pack).Distinct().OrderBy(code => code).ToArray();
            bool baseCandidate = game.Any(row => row.Scope == Scope.Base);
            bool installedCandidate = baseCandidate || game.Any(row => row.Scope == Scope.Pack ||
                (row.Pack != null && scan.IndexedPacks.Contains(row.Pack)));

            if (mods.Count != 0) result.Rows.Add(DescribeMods(key, mods, scan.Token));
            if (!baseCandidate && packs.Length > 0)
            {
                foreach (string pack in packs)
                {
                    string status = "unverified";
                    string detail = "파일 근거가 있지만 이 의상에 필요한 팩을 하나로 확정하지 못했습니다.";
                    if (mods.Count == 0 && packs.Length == 1 && game.All(row => row.Pack == pack))
                    {
                        if (scan.IndexedPacks.Contains(pack))
                        {
                            status = "present";
                            detail = "해당 팩 디스크 데이터가 있습니다. 게임에서 활성화되었는지는 확인하지 않았습니다.";
                        }
                        else if (result.ScanComplete && !scan.PackDirectories.Contains(pack))
                        {
                            status = "missing";
                            detail = "팩의 Delta 업데이트에서 참조를 확인했고, 같은 설치 폴더의 팩 본체를 찾지 못했습니다.";
                        }
                        else detail = "팩 업데이트에서 참조를 확인했지만 팩 본체를 판독하지 못했습니다.";
                    }
                    AddPack(scan, pack, status, key, detail, game.Where(row => row.Pack == pack));
                }
            }
            if (mods.Count != 0 || installedCandidate) return;
            if (game.Count != 0 && packs.Length == 1 && game.All(row => row.Pack == packs[0]) && result.ScanComplete &&
                !scan.PackDirectories.Contains(packs[0])) return;

            string[] referenceNames = reference.Select(row => row.File.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            bool exactReference = referenceNames.Length == 1 && reference.Select(row => row.Entry.Group).Distinct().Count() == 1;
            if (reference.Count != 0 && game.Count == 0 && result.ScanComplete && scan.ReferenceErrors == 0 && exactReference)
            {
                result.Rows.Add(Row("CC", "missing", referenceNames[0], key,
                    "참조 패키지에서 리소스를 찾았고, 검사 범위의 Mods 및 게임 패키지에는 없습니다.", reference));
                return;
            }
            string reason = !result.ScanComplete ? "일부 인덱스를 판독하지 못해 누락 여부를 확정할 수 없습니다." : game.Count != 0
                ? "업데이트에 단서가 있지만 현재 사용할 공급원을 확인하지 못했습니다."
                : "검사 범위에서 리소스를 찾지 못했습니다. CC인지 설치하지 않은 팩의 리소스인지 확인할 근거가 없습니다.";
            if (reference.Count > 0 && !exactReference) reason += " 다른 파일명 또는 그룹의 참조 후보가 있습니다.";
            result.Rows.Add(Row("CC", "unverified", exactReference ? referenceNames[0] : "파일명 확인 불가", key, reason, game.Concat(reference)));
        }

        private static FamilyDependencyAuditRow DescribeMods(string key, List<Candidate> mods, CancellationToken token)
        {
            if (mods.Count == 1) return Row("CC", "present", mods[0].File.Name, KeyWithGroup(key, mods[0].Entry.Group), "Mods에서 리소스를 찾았습니다.", mods);
            if (mods.Select(row => row.Entry.Group).Distinct().Count() > 1)
                return Row("CC", "conflict", "여러 그룹의 패키지 후보", key, "Tray의 인스턴스 ID만으로 사용할 그룹을 확정할 수 없습니다.", mods);
            try
            {
                var hashes = new HashSet<string>(StringComparer.Ordinal);
                foreach (var candidate in mods)
                {
                    token.ThrowIfCancellationRequested();
                    hashes.Add(FamilyDependencyIndex.ContentHash(candidate.File, candidate.Entry));
                    if (hashes.Count >= 2) return Row("CC", "conflict", "내용이 다른 패키지 후보", KeyWithGroup(key, candidate.Entry.Group),
                        "같은 리소스 키의 바이트가 서로 다릅니다. 로드 우선순위는 확인하지 않았습니다.", mods);
                }
                return Row("CC", "present", mods[0].File.Name, KeyWithGroup(key, mods[0].Entry.Group), "동일한 내용의 리소스 사본이 있습니다.", mods);
            }
            catch (Exception error)
            {
                if (!IsReadError(error) && !(error is ArgumentException)) throw;
                return Row("CC", "unverified", "비교하지 못한 패키지 후보", key, "겹치는 후보의 내용을 확인하지 못했습니다. " + error.Message, mods);
            }
        }

        private static string KeyWithGroup(string key, uint group) { return key + " · 그룹 0x" + group.ToString("X8", CultureInfo.InvariantCulture); }

        private static FamilyDependencyAuditRow Row(string kind, string status, string name, string key, string details, IEnumerable<Candidate> sources)
        {
            return new FamilyDependencyAuditRow { Kind = kind, Status = status, Name = name, Key = key, Detail = details,
                Sources = sources.Select(row => row.ReadablePath).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToList() };
        }

        private static void AddPack(ScanState scan, string code, string status, string key, string detail, IEnumerable<Candidate> sources)
        {
            FamilyDependencyAuditRow prior;
            var row = Row("DLC", status, DescribePack(code), code, detail, sources);
            row.Sources.Add(key);
            if (!scan.PackRows.TryGetValue(code, out prior)) { scan.PackRows[code] = row; return; }
            if (PackRank(row.Status) > PackRank(prior.Status)) { prior.Status = row.Status; prior.Detail = row.Detail; }
            prior.Sources = prior.Sources.Concat(row.Sources).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static int PackRank(string status) { return status == "missing" ? 2 : status == "present" ? 1 : 0; }

        private static string DescribePack(string code)
        {
            switch (code)
            {
                case "EP01": return "가자! 일터로 (Get to Work)";
                case "EP02": return "모두 함께 놀아요 (Get Together)";
                case "EP03": return "시끌벅적 도시 생활 (City Living)";
                case "EP04": return "고양이와 강아지 (Cats & Dogs)";
                case "EP05": return "사계절 이야기 (Seasons)";
                case "EP06": return "스타 탄생 (Get Famous)";
                case "EP07": return "아일랜드 라이프 (Island Living)";
                case "EP08": return "캠퍼스 라이프 (Discover University)";
                case "EP09": return "Eco Lifestyle";
                case "EP10": return "겨울 이야기 (Snowy Escape)";
                case "EP11": return "코티지 라이프 (Cottage Living)";
                case "EP12": return "하이스쿨 라이프 (High School Years)";
                case "EP13": return "Growing Together";
                case "EP14": return "Horse Ranch";
                case "EP15": return "For Rent";
                case "EP16": return "Lovestruck";
                case "EP17": return "Life & Death";
                case "EP18": return "Businesses & Hobbies";
                case "EP19": return "Enchanted by Nature";
                case "EP20": return "Adventure Awaits";
                case "EP21": return "Royalty & Legacy";
                case "GP01": return "Outdoor Retreat";
                case "GP02": return "Spa Day";
                case "GP03": return "Dine Out";
                case "GP04": return "Vampires";
                case "GP05": return "Parenthood";
                case "GP06": return "Jungle Adventure";
                case "GP07": return "StrangerVille";
                case "GP08": return "Realm of Magic";
                case "GP09": return "Star Wars: Journey to Batuu";
                case "GP10": return "Dream Home Decorator";
                case "GP11": return "My Wedding Stories";
                case "GP12": return "Werewolves";
                case "FP01": return "Holiday Celebration Pack";
                case "SP01": return "Luxury Party Stuff";
                case "SP14": return "My First Pet Stuff";
                case "SP16": return "Tiny Living Stuff";
                case "SP18": return "Paranormal Stuff";
                default: return "팩 " + code;
            }
        }
    }
}
