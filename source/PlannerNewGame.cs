using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private async Task CreateDefaultSave()
        {
            if (busy || finalSaveInProgress) return;
            try
            {
                string source = DefaultWorldTemplate.SourcePath;
                if (!File.Exists(source)) throw new FileNotFoundException(L(
                    "EXE 옆 DefaultWorld 폴더에 기본 마을 파일이 필요합니다.",
                    "The DefaultWorld folder beside the editor must contain its starter world file."));
                string target = ChooseNewSlot(L("기본 NPC로 새 세이브 만들기", "Start a new save with default households"),
                    DefaultWorldTemplate.SourceSlot);
                if (target != null) await OpenNewDefaultSlot(source, target);
            }
            catch (Exception error)
            {
                SetNotice(L("새 세이브를 만들지 못했습니다. ", "Could not create the new save. ") + error.Message);
            }
        }

        private async Task OpenNewDefaultSlot(string source, string target)
        {
            var prior = snapshot;
            await FlushRecoveryBeforeSwitch();
            if (IsDisposed || busy || prior != snapshot) return;

            SetBusy(true, L("기본 NPC와 부지로 새 세이브를 만드는 중입니다.", "Creating a new save with the default households and lots."));
            try
            {
                await Task.Run(() => DefaultWorldTemplate.Write(source, target));
                if (IsDisposed) return;
                await LoadSaveAndMap(target, null);
                SetNotice(L("기본 NPC로 새 세이브를 만들었습니다.", "Created a new save with the default households."));
            }
            finally { if (!IsDisposed) SetBusy(false, null); }
        }

        private string ChooseNewSlot(string title, uint sourceSlot)
        {
            string liveRoot = Path.Combine(profile, "saves");
            try { Directory.CreateDirectory(liveRoot); }
            catch (IOException error) { ShowSaveFolderError(error); return null; }
            catch (UnauthorizedAccessException error) { ShowSaveFolderError(error); return null; }
            uint freeSlot = 0x20;
            while (freeSlot == sourceSlot || Program.SlotOccupied(liveRoot, freeSlot)) freeSlot++;
            using (var dialog = new SaveFileDialog {
                Title = title,
                Filter = L("심즈 4 세이브 (*.save)|*.save", "The Sims 4 saves (*.save)|*.save"),
                FileName = "Slot_" + freeSlot.ToString("x8") + ".save",
                DefaultExt = "save", OverwritePrompt = false, AddExtension = true, InitialDirectory = liveRoot
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return null;
                string target = Path.GetFullPath(dialog.FileName);
                uint nextSlot = Program.ManualSlot(target);
                if (nextSlot != 0 && nextSlot != UInt32.MaxValue && nextSlot != sourceSlot &&
                    !Program.SlotOccupied(liveRoot, nextSlot) && !Program.SlotOccupied(Path.GetDirectoryName(target), nextSlot))
                    return target;
                SetNotice(L("복구본을 포함해 사용 중인 번호입니다. 비어 있는 Slot_XXXXXXXX.save 이름을 고르세요.",
                    "Choose an unused Slot_XXXXXXXX.save filename. Existing files and backups reserve their slot numbers."));
                return null;
            }
        }

        private void ShowSaveFolderError(Exception error)
        {
            SetNotice(L("세이브 폴더를 열지 못했습니다. ", "Could not access the saves folder. ") + error.Message);
        }
    }

    internal static class DefaultWorldTemplate
    {
        internal const uint SourceSlot = 0x7fffff00;
        internal static string SourcePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "DefaultWorld", "Slot_7fffff00.save"); } }

        internal static void Write(string source, string target)
        {
            SlotCopy.Write(source, target, Program.ManualSlot(target), null, data => {
                var root = EditorSaveMessage.Parse(data);
                var slot = root.Message(2, true);
                var account = root.Message(3, true);
                var households = root.Messages(5).ToArray();
                if (Program.ManualSlot(source) != SourceSlot || account.Text(10) != EditorSaveWriter.SupportedBuild ||
                    slot.Number(11, 0) != 0 || slot.Number(5, 1) != 0 || households.Length == 0 ||
                    households.Any(family => family.Number(29, 0) == 0 && family.Number(32, 1) == 0) ||
                    !root.Messages(7).Any())
                    throw new InvalidDataException(EditorLocale.Text("기본 NPC 세이브 원본을 확인할 수 없습니다.",
                        "The default-world file could not be verified."));
                slot.SetText(9, EditorLocale.Text("기본 NPC 마을", "Default households"));
                slot.SetNumber(10, 0, (ulong)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
                slot.RemoveNumber(20, 0);
                slot.RemoveMessage(21);
                return root.Serialize();
            });
        }
    }
}
