using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm : Form
    {
        private static readonly string[] OrderedWorlds = {
            "윌로우 크릭", "오아시스 스프링스", "뉴크레스트", "매그놀리아", "빈든부르크",
            "샌미슈노", "브린들턴 베이", "델 솔 밸리", "스트레인저빌", "술라니",
            "글리머브룩", "브라이트체스터", "에버그린 하버", "코모레비", "헨포드",
            "타르토사", "문우드", "카퍼데일", "산 세쿼이아", "그라나이트 폴스", "셀바도라다"
        };

        private string profile;
        private readonly string membershipPath;
        private readonly Random random = new Random();
        private bool busy;
        private SaveSnapshot snapshot;
        private SaveSnapshot mapSnapshot;
        private SaveSnapshot nameEditSnapshot;
        private HashSet<ulong> editableSimNames = new HashSet<ulong>();
        private string mapWorld;
        private int mapRequest;
        private CancellationTokenSource mapLoad;
        private LotEntry selectedLot;
        private readonly PhotoCatalog photoCatalog = PhotoCatalog.LoadEmbedded();
        private readonly LotDetailsCard lotCard = new LotDetailsCard();
        private List<TrayFamily> tray = new List<TrayFamily>();
        private HashSet<string> membership = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<Placement>> queues = new Dictionary<string, List<Placement>>();
        private readonly Dictionary<string, List<EditorSaveChange>> edits = new Dictionary<string, List<EditorSaveChange>>();
        private readonly Dictionary<string, ulong> selections = new Dictionary<string, ulong>(StringComparer.Ordinal);
        private List<string> worlds = new List<string>();
        private int worldIndex;
        private int worldLayoutDepth;
        private bool dpiLayoutScheduled;
        private readonly Label saveCaption = new MapPill();
        private readonly Label worldName = new MapPill();
        private readonly Label worldDetail = new MapPill();
        private readonly Label notice = new MapPill();
        private readonly MapCanvas map = new MapCanvas();
        private Button previous, next, newSave, saveChanges, loadSave, libraryMenu, moreMenu, lotList, quick, queueMenu, export;
        private Button familyEdit, skillEdit, relationView, genealogyView, lotEdit;

        internal PlannerForm(string profilePath) : this(profilePath,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Sims4TrayPlanner", "library-v1.txt")) {}

        internal PlannerForm(string profilePath, string appLibraryPath, string recoveryRoot = null)
        {
            profile = profilePath;
            membershipPath = appLibraryPath;
            draftRecoveryRoot = recoveryRoot;
            Icon = SystemIcons.Application;
            Font = MapStyle.Body;
            BackColor = Color.FromArgb(227, 243, 246);
            ForeColor = MapStyle.Ink;
            MinimumSize = new Size(930, 670);
            Size = new Size(1320, 850);
            StartPosition = FormStartPosition.WindowsDefaultLocation;
            AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;
            BuildLayout();
            StartRecoveryTimer();
            RefreshWorld();
            Shown += async (sender, args) => await StartProfile();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (activeLotTool != null) {
                if (keyData == Keys.Escape) {
                    if (busy) return true;
                    var relations = activeLotTool as RelationshipWorkspace;
                    var genealogy = activeLotTool as GenealogyWorkspace;
                    var sims = activeLotTool as SimSkillsWorkspace;
                    if (relations != null) {
                        if (!relations.TryBackFromTree()) relations.RequestCancel();
                    }
                    else if (genealogy != null) genealogy.HandleEscape();
                    else if (sims != null) sims.RequestCancel();
                    else CloseLotTool();
                    return true;
                }
                return base.ProcessCmdKey(ref message, keyData);
            }
            if (!busy && DraftHistoryShortcut(keyData)) return true;
            if (familyWorkspace != null && familyWorkspace.Visible) {
                if (keyData == Keys.Escape) {
                    if (busy) return true;
                    if (familyWorkspace.TryBackFromInline()) return true;
                    CloseFamilyWorkspace(true);
                    return true;
                }
                return base.ProcessCmdKey(ref message, keyData);
            }
            if (keyData == Keys.Escape && retargetFamilyKey != null) {
                retargetFamilyKey = null;
                retargetSnapshot = null;
                SetNotice("");
                return true;
            }
            if (!busy && keyData == Keys.Left && worlds.Count > 1) { Navigate(-1); return true; }
            if (!busy && keyData == Keys.Right && worlds.Count > 1) { Navigate(1); return true; }
            if (keyData == Keys.Escape && lotCard.Visible) { CloseCard(); return true; }
            return base.ProcessCmdKey(ref message, keyData);
        }

        private async Task StartProfile()
        {
            SetBusy(true, L("Tray와 기준 세이브를 읽는 중입니다.", "Reading Tray households and the source save."));
            snapshot = null;
            worlds.Clear();
            HideCard();
            RefreshWorld();
            try
            {
                string root = profile;
                BeginInvoke((Action)(async () => await PrepareTraitLabels(root)));
                tray = await Task.Run(() => TrayLibrary.Load(root, false));
                membership = ReadMembership(tray);
                if (await RestoreOnStartup()) return;
                var saves = Program.ManualSaves(root);
                if (saves.Count > 0) await ReadSave(saves[0]);
                else SetNotice(L("기준 세이브를 열면 해당 월드의 부지를 표시합니다.", "Open a source save to see its worlds and lots."));
            }
            catch (Exception error) { SetNotice(L("심즈 4 사용자 폴더를 읽지 못했습니다. ", "Could not open The Sims 4 user folder. ") + error.Message); }
            finally { startupFinished = true; SetBusy(false, null); map.Invalidate(); }
        }

        private HashSet<string> ReadMembership(List<TrayFamily> source)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(membershipPath))
            {
                foreach (TrayFamily family in source.Where(item => item.Added && item.Members.Count > 0)) result.Add(family.FileName);
                return result;
            }
            foreach (string raw in File.ReadLines(membershipPath, Encoding.UTF8))
            {
                string name = raw.Trim();
                if (name.Length > 0 && name.IndexOfAny(new char[] { '/', '\\' }) < 0 &&
                    name.EndsWith(".householdbinary", StringComparison.OrdinalIgnoreCase)) result.Add(name);
            }
            return result;
        }

        private void WriteMembership(HashSet<string> accepted)
        {
            string directory = Path.GetDirectoryName(membershipPath);
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, ".library-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool staged = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    staged = true;
                    foreach (string name in accepted.OrderBy(item => item, StringComparer.OrdinalIgnoreCase)) writer.WriteLine(name);
                }
                if (File.Exists(membershipPath)) File.Replace(temp, membershipPath, null);
                else File.Move(temp, membershipPath);
                staged = false;
            }
            finally { if (staged) File.Delete(temp); }
        }

        private IEnumerable<TrayFamily> MyLibrary()
        {
            return tray.Where(item => membership.Contains(item.FileName));
        }

        private List<TrayFamily> TrayForManager()
        {
            var known = new HashSet<string>(tray.Select(item => item.FileName), StringComparer.OrdinalIgnoreCase);
            var items = new List<TrayFamily>(tray);
            foreach (string name in membership)
                if (!known.Contains(name)) items.Add(new TrayFamily { FileName = name, Name = name, Status = "Missing" });
            return items;
        }

        private async Task ManageLibrary()
        {
            if (busy) return;
            SetBusy(true, L("현재 Tray를 다시 읽는 중입니다.", "Refreshing Tray households."));
            try
            {
                string root = profile;
                tray = await Task.Run(() => TrayLibrary.Load(root, false));
            }
            catch (Exception error)
            {
                SetNotice(L("Tray를 읽지 못했습니다. ", "Could not read Tray. ") + error.Message);
                return;
            }
            finally { SetBusy(false, null); }

            using (var window = new LibraryManagerForm(profile, TrayForManager(), membership))
            {
                if (window.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    WriteMembership(window.SelectedFiles);
                    membership = new HashSet<string>(window.SelectedFiles, StringComparer.OrdinalIgnoreCase);
                    SetNotice(LF("라이브러리에 {0}가구가 있습니다.", "The library contains {0} households.", membership.Count));
                }
                catch (Exception error) { SetNotice(L("라이브러리 변경을 저장하지 못했습니다. ", "Could not save library changes. ") + error.Message); }
            }
            UpdateMenus();
        }

        private async Task PickProfile()
        {
            if (busy) return;
            using (var dialog = new FolderBrowserDialog {
                Description = L("Tray와 saves가 있는 심즈 4 사용자 폴더", "The Sims 4 profile folder containing Tray and saves"), ShowNewFolderButton = false,
                SelectedPath = Directory.Exists(profile) ? profile : ""
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (!Directory.Exists(Path.Combine(dialog.SelectedPath, "Tray")))
                {
                    SetNotice(L("선택한 폴더 아래에 Tray가 없습니다.", "The selected folder has no Tray subfolder."));
                    return;
                }
                profile = dialog.SelectedPath;
            }
            await StartProfile();
        }

        private async Task PickSave()
        {
            if (busy) return;
            using (var dialog = new OpenFileDialog {
                Filter = L("심즈 4 세이브 (*.save)|*.save", "The Sims 4 saves (*.save)|*.save"), InitialDirectory = Path.Combine(profile, "saves")
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) await ReadSave(dialog.FileName);
            }
        }

        private async Task ReadSave(string filename)
        {
            if (snapshot != null && !String.Equals(snapshot.Path, filename, StringComparison.OrdinalIgnoreCase))
                await FlushRecoveryBeforeSwitch();
            SetBusy(true, L("선택한 세이브를 읽는 중입니다.", "Reading the selected save."));
            try
            {
                if (snapshot != null && String.Equals(snapshot.Path, filename, StringComparison.OrdinalIgnoreCase))
                {
                    string savedWorld = CurrentWorld;
                    await LoadSaveAndMap(filename, savedWorld);
                }
                else await LoadSaveAndMap(filename, CurrentWorld);
            }
            catch (Exception error) { SetNotice(L("세이브를 불러오지 못했습니다. ", "Could not open the save. ") + error.Message); }
            finally { SetBusy(false, null); }
        }

        private async Task LoadSaveAndMap(string filename, string priorWorld)
        {
            SaveSnapshot loaded = await Task.Run(() => SaveCatalog.Load(filename));
            snapshot = loaded;
            ReadSocialForWorkspace(loaded);
            HideCard();
            var worldList = loaded.Lots.Select(EditorLocale.WorldKey).Distinct(StringComparer.Ordinal);
            worlds = worldList.OrderBy(WorldOrder).ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToList();
            int retained = worlds.IndexOf(priorWorld ?? "");
            worldIndex = retained < 0 ? 0 : retained;
            RestoreSelection();
            RefreshWorld();
            SetNotice(L("지도의 부지를 클릭해 상세를 여세요.", "Click a lot on the map to open its details."));
        }

        private static int WorldOrder(string name)
        {
            for (int index = 0; index < OrderedWorlds.Length; index++)
                if (name.IndexOf(OrderedWorlds[index], StringComparison.Ordinal) >= 0) return index;
            return OrderedWorlds.Length;
        }

        private string CurrentWorld { get { return worlds.Count == 0 ? null : worlds[worldIndex]; } }

        private List<LotEntry> CurrentLots()
        {
            string chosen = CurrentWorld;
            return snapshot == null || chosen == null ? new List<LotEntry>() :
                snapshot.Lots.Where(lot => EditorLocale.WorldKey(lot) == chosen).ToList();
        }

        private IList<Placement> Queue()
        {
            if (snapshot == null) return new List<Placement>();
            string key = snapshot.Path + "|" + snapshot.Fingerprint;
            List<Placement> result;
            if (!queues.TryGetValue(key, out result))
            {
                result = new List<Placement>();
                queues.Add(key, result);
            }
            return result;
        }

        private List<EditorSaveChange> EditQueue()
        {
            if (snapshot == null) return new List<EditorSaveChange>();
            string key = snapshot.Path + "|" + snapshot.Fingerprint;
            List<EditorSaveChange> result;
            if (!edits.TryGetValue(key, out result))
            {
                result = new List<EditorSaveChange>();
                edits.Add(key, result);
            }
            return result;
        }

        private bool Reserved(ulong zone)
        {
            return Queue().Any(item => item.ZoneId == zone) || EditQueue().Any(item => item.ZoneId == zone);
        }

        private List<Placement> MapReservations()
        {
            var plans = Queue().ToList();
            if (snapshot == null) return plans;
            foreach (var change in EditQueue().Where(item => item.ZoneId.HasValue))
            {
                var zone = snapshot.Lots.FirstOrDefault(lot => lot.ZoneId == change.ZoneId.Value);
                var owner = snapshot.FindFamily(change.HouseholdId);
                if (zone == null || owner == null) continue;
                plans.Add(new Placement { ZoneId = zone.ZoneId, SourceName = ScheduledHouseholdName(owner), TargetName = zone.Name,
                    World = zone.WorldName });
            }
            foreach (var change in EditQueue().Where(item => item.EvictZoneId.HasValue)) {
                var zone = snapshot.Lots.FirstOrDefault(lot => lot.ZoneId == change.EvictZoneId.Value);
                var owner = snapshot.FindFamily(change.HouseholdId);
                if (zone == null || owner == null) continue;
                int index = plans.FindIndex(item => item.ZoneId == zone.ZoneId);
                string summary = LF("퇴거 · {0}", "Move-out · {0}", owner.Name);
                if (index >= 0) summary += LF(" → 입주 · {0}", " → Move-in · {0}", plans[index].DisplayName);
                var entry = new Placement { ZoneId = zone.ZoneId, SourceName = summary, TargetName = zone.Name, World = zone.WorldName };
                if (index < 0) plans.Add(entry);
                else plans[index] = entry;
            }
            return plans;
        }

        private void Navigate(int direction)
        {
            if (worlds.Count < 2) return;
            GoToWorld((worldIndex + direction + worlds.Count) % worlds.Count);
        }

        private void GoToWorld(int index)
        {
            if (index < 0 || index >= worlds.Count || index == worldIndex || busy) return;
            UpdateWorldLayout(() => {
                HideCard();
                worldIndex = index;
                RestoreSelection();
                if (Queue().Count != 0 || EditQueue().Count != 0) MarkDraftChanged();
                RefreshWorld();
            });
        }

        private void UpdateWorldLayout(Action update)
        {
            worldLayoutDepth++;
            try { update(); }
            finally { worldLayoutDepth--; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPosition
        {
            public IntPtr Window, InsertAfter;
            public int X, Y, Width, Height;
            public uint Flags;
        }

        // A map change updates children only. Disallow top-level moves even if a native
        // layout pass requests them inside that update. User movement between passes is unaffected.
        protected override void WndProc(ref Message message)
        {
            const int windowPositionChanging = 0x0046;
            const int dpiChanged = 0x02E0;
            const uint noMoveOrSize = 0x0001 | 0x0002;
            bool monitorChanged = message.Msg == dpiChanged;
            if (worldLayoutDepth != 0 && message.Msg == windowPositionChanging && message.LParam != IntPtr.Zero) {
                var position = (WindowPosition)Marshal.PtrToStructure(message.LParam, typeof(WindowPosition));
                position.Flags |= noMoveOrSize;
                Marshal.StructureToPtr(position, message.LParam, false);
            }
            base.WndProc(ref message);
            if (monitorChanged && !dpiLayoutScheduled && IsHandleCreated && !IsDisposed && !Disposing)
            {
                // The child handles switch to the new monitor after the top-level message.
                // Measure the assembled layout after they all report the same DPI.
                dpiLayoutScheduled = true;
                BeginInvoke(new Action(RelayoutForMonitor));
            }
        }

        private void RelayoutForMonitor()
        {
            dpiLayoutScheduled = false;
            if (IsDisposed || Disposing) return;
            LayoutChrome();
            if (lotCard.Visible) lotCard.RelayoutForDpi();
            if (familyWorkspace != null && familyWorkspace.Visible) familyWorkspace.RelayoutForDpi();
            var relations = activeLotTool as RelationshipWorkspace;
            var genealogy = activeLotTool as GenealogyWorkspace;
            var sims = activeLotTool as SimSkillsWorkspace;
            if (relations != null) relations.RelayoutForDpi();
            if (genealogy != null) genealogy.RelayoutForDpi();
            if (sims != null) sims.RelayoutForDpi();
            Invalidate(true);
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (worldLayoutDepth != 0) { x = Left; y = Top; width = Width; height = Height; }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        private string SelectionKey()
        {
            return snapshot == null || CurrentWorld == null ? null : snapshot.Path + "|" + snapshot.Fingerprint + "|" + CurrentWorld;
        }

        private void RestoreSelection()
        {
            string key = SelectionKey();
            ulong zone;
            selectedLot = key != null && selections.TryGetValue(key, out zone)
                ? CurrentLots().FirstOrDefault(lot => lot.ZoneId == zone) : null;
            map.SelectZone(selectedLot == null ? (ulong?)null : selectedLot.ZoneId);
            lotCard.Visible = selectedLot != null;
        }

        private void RefreshWorld()
        {
            string chosen = CurrentWorld;
            List<LotEntry> lots = CurrentLots();
            var queue = Queue();
            saveCaption.Text = snapshot == null ? L("기준 세이브 선택", "Open a source save") : Path.GetFileName(snapshot.Path);
            worldName.Text = chosen == null ? L("마을 지도", "World map") : EditorLocale.World(chosen);
            int free = lots.Count(lot => CanReceiveFamily(lot) && !Reserved(lot.ZoneId));
            worldDetail.Text = chosen == null ? "" : (queue.Count > 0 || EditQueue().Count > 0)
                ? L("저장 전 미리보기", "Save preview")
                : LF("{0}곳 · 빈집 {1}", "{0} lots · {1} open", lots.Count, free);
            map.SetProjectedOccupants(lots.ToDictionary(lot => lot.ZoneId, lot => {
                var occupant = ProjectOccupancy(lot);
                return new MapLotPreview {
                    Text = occupant.Problem ?? occupant.Name ?? (occupant.IsEvicting ? L("빈 주거 부지", "Vacant residence") : null),
                    Photo = occupant.Name == null ? null : ProjectedPhoto(occupant)
                };
            }));
            if (mapSnapshot != snapshot || !String.Equals(mapWorld, chosen, StringComparison.Ordinal))
            {
                mapSnapshot = snapshot;
                mapWorld = chosen;
                LoadPhoto(chosen, lots);
            }
            else map.UpdateQueue(MapReservations());
            queueMenu.Text = LF("배치표 · {0}", "Queue · {0}", queue.Count + EditQueue().Count(item => item.ZoneId.HasValue || item.EvictZoneId.HasValue));
            RefreshCard();
            UpdateMenus();
            LayoutChrome();
        }

        private async void LoadPhoto(string chosen, List<LotEntry> lots)
        {
            int request = ++mapRequest;
            if (mapLoad != null) mapLoad.Cancel();
            var views = chosen == null ? new List<PhotoMapView>() : photoCatalog.ViewsForWorld(chosen, lots).ToList();
            var empty = new Dictionary<ulong, PointF>();
            if (views.Count == 0) {
                map.ShowWorld(chosen, lots, empty, MapReservations(), false);
                return;
            }
            map.BeginWorldPhoto(chosen, lots, MapReservations());
            lotCard.Visible = false;
            var load = new CancellationTokenSource();
            mapLoad = load;
            try
            {
                foreach (var view in views)
                {
                    Bitmap image = null;
                    try { image = await PhotoImageStore.LoadAsync(view.Frame, true, load.Token); }
                    catch (OperationCanceledException) { return; }
                    catch (Exception) { /* Try another registered photo for the same region. */ }
                    if (request != mapRequest || IsDisposed || Disposing)
                    {
                        if (image != null) image.Dispose();
                        return;
                    }
                    if (image == null) continue;
                    UpdateWorldLayout(() => {
                        map.ShowPhotoWorld(chosen, lots, view, image, MapReservations(), false);
                        var relationships = activeLotTool as RelationshipWorkspace;
                        if (relationships != null) relationships.CaptureMap();
                        var genealogy = activeLotTool as GenealogyWorkspace;
                        if (genealogy != null) genealogy.CaptureMap();
                        lotCard.Visible = CanShowLotCard();
                        PositionBubble();
                        stage.Refresh();
                    });
                    return;
                }
                UpdateWorldLayout(() => {
                    map.ShowWorld(chosen, lots, empty, MapReservations(), false);
                    lotCard.Visible = CanShowLotCard();
                    PositionBubble();
                    stage.Refresh();
                });
            }
            finally
            {
                if (Object.ReferenceEquals(mapLoad, load)) mapLoad = null;
                load.Dispose();
            }
        }

        private void UpdateMenus()
        {
            previous.Enabled = next.Enabled = !busy && worlds.Count > 1;
            worldButton.Enabled = !busy && worlds.Count > 0;
            loadSave.Enabled = libraryMenu.Enabled = moreMenu.Enabled = !busy;
            bool canSave = !busy && CompatibleSave && snapshot.SlotId != 0 && Program.ManualSlot(snapshot.Path) == snapshot.SlotId;
            bool haveChanges = Queue().Count > 0 || EditQueue().Count > 0;
            newSave.Enabled = canSave && !haveChanges;
            saveChanges.Enabled = canSave && haveChanges;
            lotList.Enabled = !busy && CurrentLots().Count > 0;
            quick.Enabled = !busy && CompatibleSave && CurrentLots().Any(lot => CanReceiveFamily(lot) && !Reserved(lot.ZoneId))
                && MyLibrary().Any(QuickPlacement.CanSelectFamily);
            export.Enabled = !busy && Queue().Count > 0;
            queueMenu.Enabled = !busy && (export.Enabled || EditQueue().Any(item => item.ZoneId.HasValue || item.EvictZoneId.HasValue));
            resetLots.Enabled = !busy && snapshot != null;
            bool haveFamily = LotHouseholdKey() != null;
            bool canEditFamily = haveFamily && (ReservedTrayAt(selectedLot) == null || TraySource(ReservedTrayAt(selectedLot)) != null);
            familyEdit.Visible = skillEdit.Visible = relationView.Visible = haveFamily;
            genealogyView.Visible = true;
            lotEdit.Visible = true;
            familyEdit.Enabled = skillEdit.Enabled = relationView.Enabled = !busy && canEditFamily;
            genealogyView.Enabled = !busy && canEditFamily;
            UpdateDraftHistoryControls();
        }

        private bool CompatibleSave
        {
            get { return snapshot != null && String.Equals(snapshot.Build, EditorSaveWriter.SupportedBuild, StringComparison.Ordinal); }
        }

        private void OpenLotList()
        {
            using (var dialog = new LotListForm(EditorLocale.World(CurrentWorld), CurrentLots(), MapReservations()))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedLot != null)
                    ChooseLot(dialog.SelectedLot);
            }
        }

        private void ChooseLot(LotEntry lot)
        {
            if (busy || activeLotTool != null || (familyWorkspace != null && familyWorkspace.Visible) || snapshot == null || lot == null || !snapshot.Lots.Contains(lot)) return;
            selectedLot = lot;
            map.SelectZone(lot.ZoneId);
            var key = SelectionKey();
            if (key != null) selections[key] = lot.ZoneId;
            if (Queue().Count != 0 || EditQueue().Count != 0) MarkDraftChanged();
            lotCard.Visible = true;
            RefreshCard();
            UpdateMenus();
            LayoutChrome();
            TryOpenRetargetedFamily(lot);
        }

        private void ChooseBuilding(PhotoMapTarget building)
        {
            if (busy || activeLotTool != null || (familyWorkspace != null && familyWorkspace.Visible) || snapshot == null || building == null) return;
            var choices = building.Lots.Where(lot => snapshot.Lots.Contains(lot)).ToList();
            if (choices.Count == 0) return;
            using (var dialog = new LotListForm(building.Title, choices, MapReservations()))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) ChooseLot(dialog.SelectedLot);
            }
        }

        private void CloseCard()
        {
            var key = SelectionKey();
            if (key != null) selections.Remove(key);
            if (Queue().Count != 0 || EditQueue().Count != 0) MarkDraftChanged();
            HideCard();
            UpdateMenus();
            LayoutChrome();
        }

        private void HideCard()
        {
            selectedLot = null;
            map.SelectZone(null);
            lotCard.SetPicture(null);
            lotCard.Visible = false;
        }

        private ExistingFamily Resident()
        {
            return snapshot == null || selectedLot == null ? null : snapshot.FindResident(selectedLot);
        }

        private void RefreshCard()
        {
            var lot = selectedLot;
            if (lot == null) return;
            var projected = ProjectOccupancy(lot);
            var family = projected.Original;
            var planned = projected.Reservation;
            var incoming = projected.Tray;
            bool eviction = projected.IsEvicting;
            bool reserved = projected.IsMoving;
            string type = EditorLocale.Venue(lot.VenueLabel);
            string size = lot.Details == null ? L("크기 미확인", "Size unknown") : String.Format("{0} × {1}", lot.Details.Width, lot.Details.Depth);
            string price = lot.Details == null ? L("가격 미확인", "Price unknown") : L("기본 토지값  §", "Base land value  §") + lot.Details.BasePrice.ToString("N0");
            string state = lot.Status == "occupied" ? L("거주 중", "Occupied") :
                lot.Status == "free" ? L("현재 거주 가구 없음", "No current household") :
                lot.Status == "conflict" ? L("점유 기록이 일치하지 않습니다.", "Occupancy records disagree.") : L("점유 확인 필요", "Unconfirmed occupancy");
            if (projected.Problem != null) state = projected.Problem;
            else if (projected.Name != null) state = String.Empty;
            else if (eviction) state = L("빈 주거 부지", "Vacant residence");
            var displayed = projected.Household;
            string household = projected.Name;
            ulong? original = displayed == null ? (incoming == null ? null : incoming.Funds) : displayed.Funds;
            ulong? scheduled = planned != null ? planned.DesiredFunds : ScheduledFunds(displayed);
            ulong? previous = scheduled.HasValue ? original : null;
            if (eviction) {
                scheduled = reserved ? scheduled ?? original : 0UL;
                previous = family == null ? null : family.Funds;
            }
            if (household != null && !scheduled.HasValue)
                household += Environment.NewLine + (original.HasValue ? L("가구 자금  §", "Household funds  §") + original.Value.ToString("N0") :
                    L("가구 자금 확인 필요", "Household funds unknown"));
            string photoPath = ProjectedPhoto(projected);
            Image picture = TrayLibrary.ReadThumbnail(photoPath);
            bool canPick = !busy && !reserved && CompatibleSave && CanReceiveFamily(lot);
            lotCard.Present(EditorLocale.Lot(lot), type + " · " + size + Environment.NewLine + price, household, picture, state,
                canPick, canPick && MyLibrary().Any(QuickPlacement.CanSelectFamily),
                canPick && Directory.Exists(Path.Combine(profile, "Tray")), canPick && ExistingMoveCandidates().Any(), !busy && reserved,
                hasVerifiedResident: family != null && family.RosterVerified, canKickResident: !busy && CanKickResident(lot, family),
                evictionQueued: eviction, scheduledFunds: scheduled, previousFunds: previous,
                canAddMember: !busy && CanAddToHousehold(displayed, incoming));
            RefreshPlaySelection(lot, projected);
            PositionBubble();
        }

        private async Task PickDirectTray()
        {
            var lot = selectedLot;
            if (busy || lot == null || Reserved(lot.ZoneId)) return;
            SetBusy(true, L("현재 Tray의 가족을 읽는 중입니다.", "Reading your Tray households."));
            try { tray = await Task.Run(() => TrayLibrary.Load(profile, false)); }
            catch (Exception error) { SetNotice(L("Tray를 읽지 못했습니다. ", "Could not read Tray. ") + error.Message); return; }
            finally { SetBusy(false, null); }
            if (Object.ReferenceEquals(lot, selectedLot)) await PickTrayFamily(true);
        }

        private async Task PickTrayFamily(bool fromTray)
        {
            var lot = selectedLot;
            if (busy || lot == null || Reserved(lot.ZoneId) || !CanReceiveFamily(lot)) return;
            var plan = (List<Placement>)Queue();
            var source = fromTray ? tray : MyLibrary();
            var available = source.Where(QuickPlacement.CanSelectFamily).Where(family => !plan.Any(item =>
                String.Equals(item.TrayFile, family.FileName, StringComparison.OrdinalIgnoreCase))).ToList();
            if (available.Count == 0) { SetNotice(L("이 목록에 예약할 수 있는 가족이 없습니다.", "There are no available households in this list.")); return; }
            using (var dialog = new PickHouseholdForm(lot, available))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                await QueueTrayPlacement(lot, dialog.SelectedFamily, dialog.FamilyName, dialog.Funds);
            }
        }

        private async Task<bool> QueueTrayPlacement(LotEntry lot, TrayFamily family, string desiredName, ulong? funds)
        {
            if (busy || lot == null || lot != selectedLot || Reserved(lot.ZoneId) || !CanReceiveFamily(lot)) return false;
            var captured = snapshot;
            var plan = (List<Placement>)Queue();
            try {
                var staged = new List<Placement>(plan);
                Placement item = PlacementRules.Add(staged, family, lot, desiredName, funds ?? PendingTrayFunds(family), QueuedEviction(lot.ZoneId) != null);
                var request = TrayRequest(profile, item, family);
                TrayImportPreflight preflight;
                SetBusy(true, L("Tray 가족의 구성과 관계를 확인하는 중입니다.", "Checking the Tray household and its relationships."));
                try { preflight = await Task.Run(() => TrayImport.Preflight(request.TrayPath, request.TrayExpectedSha256)); }
                finally { if (!IsDisposed) SetBusy(false, null); }
                if (IsDisposed || snapshot != captured || selectedLot != lot) return false;
                if (!preflight.CanImport) {
                    MessageBox.Show(this, family.Name + Environment.NewLine + Environment.NewLine + preflight.BlockingReason,
                        L("이 가족을 입주시킬 수 없는 이유", "Why this household cannot move in"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                if (!String.IsNullOrEmpty(preflight.Warning)) {
                    string text = family.Name + Environment.NewLine + Environment.NewLine + preflight.Warning + Environment.NewLine + Environment.NewLine +
                        L("여기서 ‘부모’는 심의 가족관계를 뜻합니다. 확인할 수 없는 부모 연결을 제외하고 입주를 예약할까요?",
                          "‘Parent’ refers to a Sim’s family relationship. Queue this household without those unresolved links?");
                    if (MessageBox.Show(this, text, L("Tray에 없는 부모 심", "Parent Sims outside the Tray household"), MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                }
                if (!await ValidateChanges(WithRequiredEvictions(new[] { request }))) return false;
                if (!Object.ReferenceEquals(lot, selectedLot) || Reserved(lot.ZoneId)) return false;
                RememberDraftEdit(L("Tray 가족 입주", "Move in Tray household"));
                plan.Add(item);
                ClearPendingTrayFunds(family);
                MarkDraftChanged();
                RefreshWorld();
                SetNotice(LF("{0} → {1} 입주 예약. 새 세이브에서 입주가 반영됩니다.",
                    "{0} → {1} queued. The household will move in when the new slot is saved.", item.DisplayName, EditorLocale.Lot(lot)));
                return true;
            }
            catch (InvalidOperationException error) { SetNotice(error.Message); return false; }
        }

        private IEnumerable<ExistingFamily> ExistingMoveCandidates()
        {
            if (!CompatibleSave || !EditorFeatures.ExistingMoves) return Enumerable.Empty<ExistingFamily>();
            var moved = new HashSet<ulong>(EditQueue().Where(entry => entry.ZoneId.HasValue).Select(entry => entry.HouseholdId));
            return snapshot.Families.Where(family => family.HomeZone == 0 && family.RosterVerified
                && family.Members > 0 && !moved.Contains(family.Id));
        }

        private async Task PickExistingFamily()
        {
            var lot = selectedLot;
            if (busy || lot == null || Reserved(lot.ZoneId) || !CanReceiveFamily(lot)) return;
            using (var dialog = new PickExistingFamilyForm(lot.Name, ExistingMoveCandidates()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedFamily == null) return;
                if (!Object.ReferenceEquals(lot, selectedLot) || Reserved(lot.ZoneId)) return;
                var request = new EditorSaveChange { HouseholdId = dialog.SelectedFamily.Id, ZoneId = lot.ZoneId };
                if (!await ValidateChanges(WithRequiredEvictions(new[] { request }))) return;
                if (!Object.ReferenceEquals(lot, selectedLot) || Reserved(lot.ZoneId)) return;
                RememberDraftEdit(L("세이브 가구 입주", "Move in saved household"));
                EditQueue().Add(request);
                MarkDraftChanged();
                RefreshWorld();
                SetNotice(LF("{0}의 입주를 예약했습니다.", "Queued the move-in for {0}.", dialog.SelectedFamily.Name));
            }
            OpenLotFamilyDetail();
            familyWorkspace.FocusMemberAdd();
        }

        private void RemoveSelectedPlacement()
        {
            if (selectedLot == null || busy || !Reserved(selectedLot.ZoneId)) return;
            ulong zone = selectedLot.ZoneId;
            RememberDraftEdit(L("입주 예약 취소", "Cancel move-in"));
            ((List<Placement>)Queue()).RemoveAll(item => item.ZoneId == zone);
            EditQueue().RemoveAll(item => item.ZoneId == zone);
            int removed = RemoveUnplacedSocialEdits();
            MarkDraftChanged();
            RefreshWorld();
            SetNotice(L("선택한 부지의 배치 예약을 지웠습니다.", "Cancelled the move-in for this lot.") + SocialRemovalNotice(removed));
        }

        private async Task<bool> ValidateChanges(IEnumerable<EditorSaveChange> requested)
        {
            var captured = snapshot;
            var batch = requested.ToArray();
            SetBusy(true, L("변경할 세이브 항목을 검증하는 중입니다.", "Validating the requested save changes."));
            try
            {
                await Task.Run(() => EditorSaveWriter.Validate(captured.Path, captured.Fingerprint, batch));
                return captured == snapshot;
            }
            catch (Exception error)
            {
                SetNotice(L("변경을 예약하지 못했습니다. ", "Could not queue this change. ") + error.Message);
                MessageBox.Show(this, error.Message, L("편집 확인", "Check the requested edit"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            finally { SetBusy(false, null); }
        }

        private async Task Randomize()
        {
            if (busy || !CompatibleSave) return;
            var captured = snapshot;
            string world = CurrentWorld;
            var plan = (List<Placement>)Queue();
            var homes = CurrentLots().Where(lot => !Reserved(lot.ZoneId) && CanReceiveFamily(lot)).ToList();
            var evictions = new HashSet<ulong>(EditQueue().Where(item => item.EvictZoneId.HasValue).Select(item => item.EvictZoneId.Value));
            var candidates = MyLibrary().Where(family => QuickPlacement.CanSelectFamily(family) && !plan.Any(entry =>
                String.Equals(entry.TrayFile, family.FileName, StringComparison.OrdinalIgnoreCase))).ToList();
            if (homes.Count == 0 || candidates.Count == 0) {
                SetNotice(L("이 지역에 남은 빈집 또는 배치할 가족이 없습니다.", "There are no open homes or available households for this world."));
                return;
            }
            var accepted = new List<TrayFamily>();
            var skipped = new List<string>();
            string trayDirectory = Path.Combine(profile, "Tray");
            SetBusy(true, L("빠른 배치에 사용할 수 있는 가족을 확인하는 중입니다.", "Checking households for quick placement."));
            try { await Task.Run(() => {
                foreach (var family in candidates) {
                    var check = TrayImport.Preflight(Path.Combine(trayDirectory, family.FileName), family.Digest);
                    if (check.CanImport && check.OmittedExternalParents == 0) accepted.Add(family);
                    else skipped.Add(family.Name + " · " + (check.BlockingReason ?? check.Warning));
                }
            }); }
            finally { if (!IsDisposed) SetBusy(false, null); }
            if (IsDisposed || captured != snapshot || world != CurrentWorld) return;
            int capacity = Math.Min(homes.Count, accepted.Count);
            if (capacity == 0) {
                MessageBox.Show(this, L("검사를 통과한 가족이 없습니다. 다음 가족은 빠른 배치에서 제외했습니다.", "No households passed the quick placement check. Examples of exclusions:") +
                    Environment.NewLine + Environment.NewLine + String.Join(Environment.NewLine, skipped.Take(6)), L("빠른 마을 편집", "Quick world edit"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var count = new QuickCountForm(EditorLocale.World(world), capacity, skipped.Count))
            {
                if (count.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    List<Placement> additions = QuickPlacement.Build(plan, accepted, homes, count.SelectedCount, random, evictions);
                    var sources = accepted.ToDictionary(family => family.FileName, StringComparer.OrdinalIgnoreCase);
                    foreach (var item in additions) item.DesiredFunds = PendingTrayFunds(sources[item.TrayFile]);
                    if (!await ValidateChanges(WithRequiredEvictions(additions.Select(item => TrayRequest(profile, item, sources[item.TrayFile]))))) return;
                    if (additions.Count == 0) return;
                    RememberDraftEdit(L("빠른 마을 편집", "Quick world edit"));
                    plan.AddRange(additions);
                    foreach (var item in additions) ClearPendingTrayFunds(sources[item.TrayFile]);
                    MarkDraftChanged();
                    RefreshWorld();
                    SetNotice(LF("{0}에 Tray {1}가구 입주를 예약했습니다.", "Queued {1} Tray households in {0}.",
                        EditorLocale.World(world), additions.Count) +
                        (skipped.Count == 0 ? "" : LF(" · 사전 검사 제외 {0}가구", " · {0} excluded by the precheck", skipped.Count)));
                }
                catch (InvalidOperationException error) { SetNotice(error.Message); }
            }
        }

        private void OpenQueue()
        {
            var plan = (List<Placement>)Queue();
            using (var dialog = new QueueForm(MapReservations(), snapshot == null ? null : snapshot.Lots))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.RemovedZones.Count == 0) return;
                RememberDraftEdit(L("배치표 예약 취소", "Cancel queued placements"));
                plan.RemoveAll(item => dialog.RemovedZones.Contains(item.ZoneId));
                EditQueue().RemoveAll(item => (item.ZoneId.HasValue && dialog.RemovedZones.Contains(item.ZoneId.Value)) ||
                    (item.EvictZoneId.HasValue && dialog.RemovedZones.Contains(item.EvictZoneId.Value)));
                int removed = RemoveUnplacedSocialEdits();
                MarkDraftChanged();
                RefreshWorld();
                SetNotice(L("선택한 항목을 배치표에서 지웠습니다.", "Removed the selected items from the queue.") + SocialRemovalNotice(removed));
            }
        }

        private void ExportPlan()
        {
            if (snapshot == null || Queue().Count == 0) return;
            using (var dialog = new SaveFileDialog {
                Filter = L("배치표 CSV (*.csv)|*.csv", "Placement CSV (*.csv)|*.csv"), FileName = L("심즈4 배치표.csv", "Sims 4 placements.csv"),
                OverwritePrompt = false, AddExtension = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    using (var output = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(output, new UTF8Encoding(true)))
                        writer.Write(PlacementRules.ToCsv(snapshot, (List<Placement>)Queue()));
                    SetNotice(L("배치표를 CSV로 저장했습니다.", "Exported the placement queue to CSV."));
                }
                catch (Exception error) { SetNotice(L("배치표를 저장하지 못했습니다. ", "Could not export the placement queue. ") + error.Message); }
            }
        }

        private async Task CreateSave()
        {
            if (busy || !CompatibleSave || Program.ManualSlot(snapshot.Path) != snapshot.SlotId) return;
            if (finalSaveInProgress) return;
            var sourceBeforeSave = snapshot;
            finalSaveInProgress = true;
            try
            {
                if (runningRecovery != null) await runningRecovery;
                await CreateSaveCore();
            }
            finally { finalSaveInProgress = false; }
            if (!IsDisposed && snapshot != sourceBeforeSave && EditQueue().Any(edit => edit.TrayMember != null || edit.IsUnplacedTrayFunds))
                await SaveRecovery();
        }

        private async Task CreateSaveCore()
        {
            SaveSnapshot sourceSnapshot = snapshot;
            List<TrayFamily> freshTray = tray;
            if (Queue().Count != 0 || EditQueue().Any(edit => edit.TrayMember != null))
            {
                SetBusy(true, L("편집에 사용한 Tray 원본을 다시 확인하는 중입니다.", "Rechecking the original Tray files used in this edit."));
                try { freshTray = await Task.Run(() => TrayLibrary.Load(profile, false)); }
                catch (Exception) { freshTray = new List<TrayFamily>(); }
                finally { SetBusy(false, null); }
                if (snapshot != sourceSnapshot) return;
            }
            List<EditorSaveChange> changes;
            try { changes = ChangesForSave(freshTray); }
            catch (InvalidOperationException error)
            {
                SetNotice(error.Message);
                MessageBox.Show(this, error.Message, L("저장 전 확인", "Check before saving"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string liveRoot = Path.Combine(profile, "saves");
            uint freeSlot = 0x20;
            while (Program.SlotOccupied(liveRoot, freeSlot)) freeSlot++;
            using (var dialog = new SaveFileDialog {
                Title = L("새 세이브 슬롯 만들기", "Create a new save slot"),
                Filter = L("심즈 4 세이브 (*.save)|*.save", "The Sims 4 saves (*.save)|*.save"), FileName = "Slot_" + freeSlot.ToString("x8") + ".save",
                DefaultExt = "save", OverwritePrompt = false, AddExtension = true,
                InitialDirectory = Directory.Exists(liveRoot) ? liveRoot : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                uint nextSlot = Program.ManualSlot(dialog.FileName);
                if (nextSlot == 0 || nextSlot == UInt32.MaxValue || nextSlot == sourceSnapshot.SlotId ||
                    Program.SlotOccupied(liveRoot, nextSlot) || Program.SlotOccupied(Path.GetDirectoryName(dialog.FileName), nextSlot))
                {
                    SetNotice(L("복구본을 포함해 사용 중인 번호입니다. 비어 있는 Slot_XXXXXXXX.save 이름을 고르세요.",
                        "That slot or its backup already exists. Choose an unused Slot_XXXXXXXX.save filename."));
                    return;
                }
                string target = Path.GetFullPath(dialog.FileName);
                SetBusy(true, L("원본을 확인하고 새 슬롯을 작성하는 중입니다.", "Checking the source and writing a new slot."));
                try
                {
                    if (changes.Any(change => change.SimState != null &&
                        (change.SimState.AgeStage.HasValue || change.SimState.OccultType.HasValue ||
                         (change.SimState.Traits != null && change.SimState.Traits.Length > 0))))
                        await EditorLabels.PrepareTraits(profile);
                    await Task.Run(() => EditorSaveWriter.Write(sourceSnapshot.Path, target, nextSlot,
                        sourceSnapshot.Fingerprint, changes));
                    var deferred = DormantMemberEdits(EditQueue(), Queue(), false)
                        .Concat(EditQueue().Where(edit => edit.IsUnplacedTrayFunds)).ToArray();
                    await ClearSavedRecovery(sourceSnapshot);
                    ClearDraftHistory(sourceSnapshot);
                    Queue().Clear();
                    EditQueue().Clear();
                    await LoadSaveAndMap(target, CurrentWorld);
                    if (deferred.Length > 0 && snapshot != null && SameFile(snapshot.Path, target)) {
                        EditQueue().AddRange(deferred);
                        MarkDraftChanged();
                        RefreshWorld();
                    }
                    SetNotice(changes.Count == 0 ? L("기준 세이브를 새 슬롯으로 복제했습니다.", "Copied the source save into a new slot.") :
                        LF("새 슬롯 저장 완료 · 변경 {0}건", "New slot saved · {0} changes", changes.Count));
                }
                catch (Exception error) { SetNotice(L("새 슬롯을 처리하지 못했습니다. ", "Could not save the new slot. ") + error.Message); }
                finally { SetBusy(false, null); }
            }
        }

        private List<EditorSaveChange> ChangesForSave(IEnumerable<TrayFamily> freshTray)
        {
            return ResolveDraftChanges(freshTray, EditQueue(), Queue());
        }

        private List<EditorSaveChange> ResolveDraftChanges(IEnumerable<TrayFamily> freshTray, IEnumerable<EditorSaveChange> edits,
            IEnumerable<Placement> placements)
        {
            var draft = edits.ToList();
            var assignments = placements.ToArray();
            var deferred = DormantMemberEdits(draft, assignments, true);
            deferred.UnionWith(SuspendRemovedMemberRelations(draft, assignments));
            var resolved = draft.Where(edit => edit.PlayStart == null && !edit.IsUnplacedTrayFunds && !deferred.Contains(edit)).ToList();
            var playStart = ResolvePlayStart(draft, assignments);
            if (playStart != null) resolved.Add(new EditorSaveChange { PlayStart = playStart });
            foreach (var addition in resolved.Where(edit => edit.TrayMember != null).Select(edit => edit.TrayMember))
            {
                var donor = FindMemberDonor(addition, freshTray);
                if (donor == null || !SameFile(addition.DonorPath, Path.Combine(profile, "Tray", donor.FileName)))
                    throw new InvalidOperationException(L("추가한 심의 Tray 원본이 바뀌었거나 없습니다. 가구 상세에서 취소한 뒤 다시 선택하세요.",
                        "The added Sim’s original Tray file is missing or has changed. Remove the addition and choose the Sim again."));
            }
            foreach (var item in assignments)
            {
                var source = freshTray.SingleOrDefault(family => String.Equals(family.FileName, item.TrayFile, StringComparison.OrdinalIgnoreCase)
                    && !String.IsNullOrEmpty(item.TrayDigest) && String.Equals(family.Digest, item.TrayDigest, StringComparison.OrdinalIgnoreCase));
                resolved.Add(TrayRequest(profile, item, source));
            }
            return resolved;
        }

        private static EditorSaveChange TrayRequest(string profileRoot, Placement item, TrayFamily source)
        {
            if (!QuickPlacement.CanSelectFamily(source) || String.IsNullOrEmpty(item.TrayFile) ||
                item.TrayFile != Path.GetFileName(item.TrayFile) || String.IsNullOrWhiteSpace(item.TrayDigest))
                throw new InvalidOperationException(LF("{0}의 Tray 원본이 변경되었거나 없습니다. 배치표에서 취소한 뒤 다시 선택하세요.",
                    "The Tray file for {0} is missing or has changed. Cancel that move-in and select the household again.", item.SourceName));
            var excluded = new HashSet<ulong>(item.TrayExcludedSimIds ?? new ulong[0]);
            var retainedEdits = item.MemberEdits;
            if (retainedEdits != null && excluded.Count != 0)
                retainedEdits = retainedEdits.Where(edit => !excluded.Contains(edit.SimId.GetValueOrDefault()) &&
                    !excluded.Contains(edit.RelationTargetId.GetValueOrDefault())).ToArray();
            return new EditorSaveChange {
                HouseholdId = 0, ZoneId = item.ZoneId,
                TrayPath = Path.Combine(profileRoot, "Tray", item.TrayFile), TrayExpectedSha256 = item.TrayDigest,
                HouseholdName = String.IsNullOrWhiteSpace(item.DesiredName) ? null : item.DesiredName, Funds = item.DesiredFunds,
                Description = item.DesiredDescription, TrayMemberEdits = retainedEdits,
                TrayExcludedSimIds = item.TrayExcludedSimIds
            };
        }

        private void SetNotice(string text)
        {
            notice.Text = text ?? "";
            notice.Visible = notice.Text.Length != 0;
        }

        protected override void OnFormClosed(FormClosedEventArgs args)
        {
            if (mapLoad != null) mapLoad.Cancel();
            StopFamilyAudit();
            StopRecoveryTimer();
            DisposeChrome();
            base.OnFormClosed(args);
        }

        private void SetBusy(bool active, string text)
        {
            busy = active;
            UseWaitCursor = active;
            if (text != null) SetNotice(text);
            RefreshCard();
            if (familyWorkspace != null) familyWorkspace.SetKickBusy(active);
            if (activeLotTool != null) activeLotTool.Enabled = !active;
            UpdateMenus();
        }
    }
}
