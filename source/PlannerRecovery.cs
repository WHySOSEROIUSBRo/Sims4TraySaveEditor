using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private readonly string draftRecoveryRoot;
        private System.Windows.Forms.Timer autosaveTimer;
        private Task runningRecovery;
        private bool finalSaveInProgress;
        private DraftRecoveryStore recoveryStore;
        private readonly Dictionary<string, DraftRecoveryCheckpoint> recoveryCheckpoints =
            new Dictionary<string, DraftRecoveryCheckpoint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> dirtyDrafts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private long revisionCounter;

        private void StartRecoveryTimer()
        {
            autosaveTimer = new System.Windows.Forms.Timer { Interval = (int)DraftRecoveryStore.Interval.TotalMilliseconds };
            autosaveTimer.Tick += async (sender, args) => await SaveRecovery();
            autosaveTimer.Start();
        }

        private void StopRecoveryTimer()
        {
            if (autosaveTimer == null) return;
            autosaveTimer.Stop();
            autosaveTimer.Dispose();
            autosaveTimer = null;
        }

        private static string DraftKey(string path, string sha) { return path + "|" + sha; }

        private void MarkDraftChanged()
        {
            if (snapshot == null) return;
            var changes = EditQueue();
            if (changes.Any(item => item.PlayStart != null) && ResolvePlayStart(changes, Queue()) == null)
                changes.RemoveAll(item => item.PlayStart != null);
            dirtyDrafts[DraftKey(snapshot.Path, snapshot.Fingerprint)] = ++revisionCounter;
        }

        private async Task<bool> RestoreOnStartup()
        {
            recoveryStore = new DraftRecoveryStore(profile, draftRecoveryRoot);
            var store = recoveryStore;
            var checkpoint = await Task.Run(() => store.TryLoadLatest());
            if (checkpoint == null) return false;
            var draft = checkpoint.State;
            string key = DraftKey(draft.SourcePath, draft.Fingerprint);
            recoveryCheckpoints[key] = checkpoint;
            string localTime = checkpoint.CreatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            string summary = LF("자동 저장 작업을 찾았습니다.\r\n{0} · {1}\r\n\r\n이 작업을 불러와 이어서 편집할까요?",
                "Auto-saved work was found.\r\n{0} · {1}\r\n\r\nRestore this draft and continue editing?",
                Path.GetFileName(draft.SourcePath), localTime);
            var answer = MessageBox.Show(this, summary, L("자동 저장 복구", "Restore auto-save"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (answer != DialogResult.Yes) return false;
            return await ApplyRecovery(checkpoint);
        }

        private async Task<bool> ApplyRecovery(DraftRecoveryCheckpoint checkpoint)
        {
            var draft = checkpoint.State;
            string key = DraftKey(draft.SourcePath, draft.Fingerprint);
            recoveryCheckpoints[key] = checkpoint;
            await ReadSave(draft.SourcePath);
            if (snapshot == null || !String.Equals(snapshot.Path, draft.SourcePath, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(snapshot.Fingerprint, draft.Fingerprint, StringComparison.OrdinalIgnoreCase))
            {
                SetNotice(L("기준 세이브가 바뀌어 복구 작업을 적용하지 못했습니다.", "The source save changed, so the draft was not applied."));
                return false;
            }
            if (draft.HasEdits && Queue().Count == 0 && EditQueue().Count == 0)
                RememberDraftEdit(L("임시 편집 복구", "Restore temporary draft"));
            var plans = (List<Placement>)Queue();
            plans.Clear();
            plans.AddRange(draft.CopyPlacements());
            var changes = EditQueue();
            changes.Clear();
            changes.AddRange(draft.CopyChanges());
            int index = worlds.IndexOf(draft.SelectedWorld ?? "");
            if (index >= 0) worldIndex = index;
            string selectionPrefix = key + "|";
            foreach (var pair in draft.CopySettings().Where(entry => entry.Key.StartsWith("selected:", StringComparison.Ordinal)))
            {
                string world = pair.Key.Substring("selected:".Length);
                ulong zone;
                if (worlds.Contains(world) && UInt64.TryParse(pair.Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out zone) &&
                    snapshot.Lots.Any(lot => lot.ZoneId == zone && EditorLocale.WorldKey(lot) == world))
                    selections[selectionPrefix + world] = zone;
            }
            if (draft.SelectedZone.HasValue && CurrentWorld != null)
                selections[selectionPrefix + CurrentWorld] = draft.SelectedZone.Value;
            EditorLocale.English = draft.Language == "en";
            TranslateChrome();
            RestoreSelection();
            dirtyDrafts.Remove(key);
            RefreshWorld();
            SetNotice(checkpoint.SnapshotPath == null
                ? L("자동 저장된 편집 내역을 불러왔습니다.", "Restored the auto-saved edits.")
                : L("임시 세이브 작업을 불러왔습니다. 편집을 계속할 수 있습니다.", "Restored the temporary save draft. You can continue editing."));
            return true;
        }

        private async Task FlushRecoveryBeforeSwitch()
        {
            if (runningRecovery != null) await runningRecovery;
            await SaveRecovery();
        }

        private async Task SaveRecovery()
        {
            if (busy || finalSaveInProgress || runningRecovery != null || recoveryStore == null || snapshot == null ||
                !CompatibleSave || Program.ManualSlot(snapshot.Path) != snapshot.SlotId) return;
            var captured = snapshot;
            var store = recoveryStore;
            string key = DraftKey(captured.Path, captured.Fingerprint);
            long revision;
            if (!dirtyDrafts.TryGetValue(key, out revision)) return;
            if (Queue().Count == 0 && EditQueue().Count == 0 && !recoveryCheckpoints.ContainsKey(key))
            {
                dirtyDrafts.Remove(key);
                return;
            }
            var settings = selections.Where(pair => pair.Key.StartsWith(key + "|", StringComparison.Ordinal))
                .ToDictionary(pair => "selected:" + pair.Key.Substring(key.Length + 1),
                    pair => pair.Value.ToString("X16", CultureInfo.InvariantCulture), StringComparer.Ordinal);
            DraftRecoveryState draft;
            try
            {
                draft = new DraftRecoveryState(captured.Path, captured.Fingerprint, Queue(), EditQueue(), CurrentWorld ?? "",
                    selectedLot == null ? (ulong?)null : selectedLot.ZoneId, EditorLocale.Code, settings);
            }
            catch (InvalidDataException) { return; }

            EditorSaveChange[] ready = null;
            try { ready = ChangesForSave(tray).ToArray(); }
            catch (InvalidOperationException) { }
            DraftRecoveryCheckpoint previous;
            recoveryCheckpoints.TryGetValue(key, out previous);
            var work = WriteRecovery(store, key, revision, draft, ready, previous);
            runningRecovery = work;
            try { await work; }
            finally { if (Object.ReferenceEquals(runningRecovery, work)) runningRecovery = null; }
        }

        private async Task WriteRecovery(DraftRecoveryStore store, string key, long capturedRevision,
            DraftRecoveryState draft, EditorSaveChange[] ready, DraftRecoveryCheckpoint previous)
        {
            try
            {
                var result = await Task.Run(() =>
                {
                    string baseline = previous == null ? null : previous.Generation;
                    Action<string, uint> writer = ready == null || ready.Length == 0 ? (Action<string, uint>)null :
                        (file, slot) => EditorSaveWriter.Write(draft.SourcePath, file, slot, draft.Fingerprint, ready);
                    return store.Save(draft, baseline, writer);
                });
                if (result == null) return;
                recoveryCheckpoints[key] = result;
                long currentRevision;
                if (dirtyDrafts.TryGetValue(key, out currentRevision) && currentRevision == capturedRevision)
                    dirtyDrafts.Remove(key);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
            catch (InvalidOperationException) { }
        }

        private async Task ClearSavedRecovery(SaveSnapshot exportedFrom)
        {
            var store = recoveryStore;
            if (store == null) return;
            string key = DraftKey(exportedFrom.Path, exportedFrom.Fingerprint);
            DraftRecoveryCheckpoint checkpoint;
            if (!recoveryCheckpoints.TryGetValue(key, out checkpoint)) return;
            try { await Task.Run(() => store.Clear(checkpoint)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                recoveryCheckpoints.Remove(key);
                dirtyDrafts.Remove(key);
            }
        }

    }
}
