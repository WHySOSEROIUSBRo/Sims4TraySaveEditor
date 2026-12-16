using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private sealed class DraftHistoryFrame
        {
            internal string Action;
            internal Placement[] Placements;
            internal EditorSaveChange[] Changes;
        }

        private sealed class DraftHistory
        {
            internal readonly List<DraftHistoryFrame> Undo = new List<DraftHistoryFrame>();
            internal readonly List<DraftHistoryFrame> Redo = new List<DraftHistoryFrame>();
        }

        private readonly Dictionary<string, DraftHistory> draftHistories =
            new Dictionary<string, DraftHistory>(StringComparer.OrdinalIgnoreCase);
        private readonly ContextMenuStrip draftHistoryMenu = new ContextMenuStrip { Font = MapStyle.Body };
        private GelButton draftHistoryButton;

        private DraftHistory CurrentDraftHistory(bool create)
        {
            if (snapshot == null) return null;
            string key = DraftKey(snapshot.Path, snapshot.Fingerprint);
            DraftHistory history;
            if (!draftHistories.TryGetValue(key, out history) && create) {
                history = new DraftHistory();
                draftHistories.Add(key, history);
            }
            return history;
        }

        private DraftHistoryFrame CaptureDraftEdit(string action)
        {
            return new DraftHistoryFrame {
                Action = action,
                Placements = Queue().Select(DraftRecoveryState.CopyPlacement).ToArray(),
                Changes = EditQueue().Select(DraftRecoveryState.CopyChange).ToArray()
            };
        }

        private void RememberDraftEdit(string action)
        {
            var history = CurrentDraftHistory(true);
            if (history == null) return;
            if (history.Undo.Count >= 100) history.Undo.RemoveAt(0);
            history.Undo.Add(CaptureDraftEdit(action));
            history.Redo.Clear();
        }

        private void ClearDraftHistory(SaveSnapshot source)
        {
            draftHistories.Remove(DraftKey(source.Path, source.Fingerprint));
        }

        private void UpdateDraftHistoryControls()
        {
            var history = CurrentDraftHistory(false);
            bool canUndo = !busy && history != null && history.Undo.Count > 0;
            draftHistoryButton.Enabled = canUndo || (!busy && history != null && history.Redo.Count > 0);
            if (familyWorkspace != null) familyWorkspace.SetUndoDraftAvailable(canUndo);
        }

        private void ShowDraftHistory()
        {
            var history = CurrentDraftHistory(false);
            if (busy || history == null) return;
            draftHistoryMenu.Items.Clear();
            AddDraftHistoryItem(history.Undo, false);
            AddDraftHistoryItem(history.Redo, true);
            draftHistoryMenu.Show(draftHistoryButton, Point.Empty, ToolStripDropDownDirection.AboveRight);
        }

        private void AddDraftHistoryItem(List<DraftHistoryFrame> entries, bool redo)
        {
            var frame = entries.LastOrDefault();
            string label = redo ? L("다시 적용", "Redo") : L("되돌리기", "Undo");
            var item = new ToolStripMenuItem(frame == null ? label : label + " · " + frame.Action) {
                Enabled = frame != null, ShortcutKeyDisplayString = redo ? "Ctrl+Y" : "Ctrl+Z"
            };
            item.Click += (sender, args) => RestoreDraftEdit(redo);
            draftHistoryMenu.Items.Add(item);
        }

        private bool DraftHistoryShortcut(Keys keys)
        {
            bool redo = keys == (Keys.Control | Keys.Y);
            if (!redo && keys != (Keys.Control | Keys.Z)) return false;
            if (familyWorkspace.Visible && (familyWorkspace.InlineGenealogyVisible || HasFocusedTextBox(familyWorkspace))) return false;
            return RestoreDraftEdit(redo);
        }

        private static bool HasFocusedTextBox(Control parent)
        {
            var focused = parent.Controls.Cast<Control>().FirstOrDefault(control => control.ContainsFocus);
            return focused is TextBoxBase || (focused != null && HasFocusedTextBox(focused));
        }

        private bool RestoreDraftEdit(bool redo)
        {
            if (busy || activeLotTool != null || (familyWorkspace.Visible && familyWorkspace.InlineGenealogyVisible)) return false;
            var history = CurrentDraftHistory(false);
            if (history == null) return false;
            var from = redo ? history.Redo : history.Undo;
            if (from.Count == 0) return false;
            var frame = from[from.Count - 1];
            string previousOccupant = familyWorkspace.Visible ? LotHouseholdKey() : null;
            var to = redo ? history.Undo : history.Redo;
            to.Add(CaptureDraftEdit(frame.Action));
            from.RemoveAt(from.Count - 1);
            var placements = (List<Placement>)Queue();
            placements.Clear();
            placements.AddRange(frame.Placements);
            var changes = EditQueue();
            changes.Clear();
            changes.AddRange(frame.Changes);
            MarkDraftChanged();
            RefreshWorld();
            if (familyWorkspace.Visible) {
                string occupant = LotHouseholdKey();
                if (!SameFile(occupant, previousOccupant))
                    PresentFamilyWorkspace(occupant ?? workspaceFamilyKey, 2, occupant != null);
                else {
                    ResetWorkspaceGenealogy();
                    familyWorkspace.SetDetail(BuildWorkspaceDetail(workspaceFamilyKey));
                }
            }
            SetNotice(LF(redo ? "다시 적용 · {0}" : "되돌림 · {0}", redo ? "Redone · {0}" : "Undone · {0}", frame.Action));
            return true;
        }
    }
}
