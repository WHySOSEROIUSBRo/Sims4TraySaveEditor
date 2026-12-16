using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;

namespace SimsTrayPlanner
{
    internal sealed class DraftRecoveryStore
    {
        internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
        private const int MaximumSaveBytes = 256 * 1024 * 1024;
        private readonly string trayDirectory, storageRoot, directory;

        internal DraftRecoveryStore(string profile, string recoveryRootOverride = null)
        {
            string profileRoot = NormalizeDirectory(profile);
            trayDirectory = Path.Combine(profileRoot, "Tray");
            storageRoot = NormalizeDirectory(recoveryRootOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Sims4TrayPlanner", "recovery-v1"));
            directory = Path.Combine(storageRoot, PathKey(profileRoot));
            if (IsWithin(profileRoot, directory)) throw new ArgumentException("복구 저장소는 게임 프로필 외부에 있어야 합니다.");
        }

        internal DraftRecoveryCheckpoint TryLoadLatest()
        {
            if (!Directory.Exists(directory)) return null;
            try
            {
                RequirePlainDirectory(directory);
                var candidates = Directory.EnumerateFiles(directory, "*.draft", SearchOption.TopDirectoryOnly)
                    .Select(TryRead).Where(candidate => candidate != null && candidate.State.HasEdits)
                    .OrderByDescending(candidate => candidate.CreatedUtc);
                foreach (DraftRecoveryFile candidate in candidates)
                    if (SourceMatches(candidate.State)) return Checkpoint(candidate);
                return null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SecurityException) { return null; }
        }

        internal DraftRecoveryCheckpoint TryLoad(string sourcePath)
        {
            try
            {
                if (!DraftRecoveryState.IsAbsolutePath(sourcePath)) return null;
                string current = Path.GetFullPath(sourcePath);
                if (GetSourceSlot(current) == 0 || !Directory.Exists(directory)) return null;
                RequirePlainDirectory(directory);
                DraftRecoveryFile document = TryRead(DocumentPath(current));
                return document != null && SourceMatches(document.State) ? Checkpoint(document) : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SecurityException) { return null; }
            catch (ArgumentException) { return null; }
        }

        // The caller captures the resolved writer request before dispatching this operation off the UI thread.
        // Leave materialize null when any part of this draft cannot be expressed as a native save.
        internal DraftRecoveryCheckpoint Save(DraftRecoveryState state, string expectedGeneration,
            Action<string, uint> materialize = null)
        {
            if (state == null) throw new ArgumentNullException("state");
            uint sourceSlot = GetSourceSlot(state.SourcePath);
            if (sourceSlot == 0) throw new InvalidDataException("임시 복구 사본이 아닌 일반 세이브만 자동 저장할 수 있습니다.");
            if (!TrayPathsMatchProfile(state)) throw new InvalidDataException("자동 저장의 Tray 파일이 현재 게임 프로필 밖에 있습니다.");
            if (expectedGeneration != null && !DraftRecoveryFile.IsGeneration(expectedGeneration))
                throw new ArgumentException("자동 저장 세대가 올바르지 않습니다.", "expectedGeneration");
            if (!File.Exists(state.SourcePath)) return null;
            RequirePlainFile(state.SourcePath);
            using (var sourcePin = new FileStream(state.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (!SourceMatches(state)) return null;
                byte[] payload = DraftRecoveryFile.EncodeState(state);
                using (FileStream gate = OpenGate())
                {
                    string documentPath = DocumentPath(state.SourcePath);
                    DraftRecoveryFile previous = TryRead(documentPath);
                    DraftRecoveryFile sameSource = previous != null && previous.State.Fingerprint == state.Fingerprint ? previous : null;
                    if (!String.Equals(expectedGeneration, sameSource == null ? null : sameSource.Generation, StringComparison.Ordinal))
                        return null;
                    if (sameSource != null && sameSource.Payload.SequenceEqual(payload))
                    {
                        DraftRecoveryCheckpoint existing = Checkpoint(sameSource);
                        if (existing.SnapshotPath != null || materialize == null || !state.HasEdits) return existing;
                        DeleteSnapshot(sameSource);
                        sameSource.SnapshotSha256 = null;
                        AttachSnapshot(documentPath, sameSource, sourceSlot, materialize);
                        return Checkpoint(sameSource, false);
                    }

                    var next = new DraftRecoveryFile {
                        State = state, Payload = payload, Generation = Guid.NewGuid().ToString("N"), CreatedUtc = DateTime.UtcNow
                    };
                    Publish(documentPath, next);
                    if (previous != null) DeleteSnapshot(previous);
                    if (state.HasEdits && materialize != null) AttachSnapshot(documentPath, next, sourceSlot, materialize);
                    return Checkpoint(next, false);
                }
            }
        }

        internal bool Clear(DraftRecoveryCheckpoint checkpoint)
        {
            if (checkpoint == null || GetSourceSlot(checkpoint.State.SourcePath) == 0 ||
                !DraftRecoveryFile.IsGeneration(checkpoint.Generation) || !Directory.Exists(directory)) return false;
            using (FileStream gate = OpenGate())
            {
                string path = DocumentPath(checkpoint.State.SourcePath);
                DraftRecoveryFile current = TryRead(path);
                if (current == null || current.Generation != checkpoint.Generation ||
                    current.State.Fingerprint != checkpoint.State.Fingerprint) return false;
                RequirePlainFile(path);
                File.Delete(path);
                DeleteSnapshot(current);
                return true;
            }
        }

        private void AttachSnapshot(string documentPath, DraftRecoveryFile document, uint sourceSlot, Action<string, uint> writer)
        {
            TryMaterialize(document, sourceSlot, writer);
            if (document.SnapshotSha256 == null) return;
            bool committed = false;
            try
            {
                Publish(documentPath, document);
                committed = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            finally
            {
                if (!committed)
                {
                    DeleteSnapshot(document);
                    document.SnapshotSha256 = null;
                }
            }
        }

        private void TryMaterialize(DraftRecoveryFile document, uint sourceSlot, Action<string, uint> writer)
        {
            string filename = SnapshotPath(document.Generation, sourceSlot);
            string parent = Path.GetDirectoryName(filename);
            try
            {
                if (Directory.Exists(parent) || File.Exists(parent)) throw new IOException("자동 저장 사본 경로가 이미 있습니다.");
                Directory.CreateDirectory(parent);
                RequirePlainDirectory(parent);
                writer(filename, CheckpointSlot(sourceSlot));
                RequirePlainFile(filename);
                string fingerprint = SlotCopy.Fingerprint(filename);
                SlotCopy.Read(filename, fingerprint, data => { });
                document.SnapshotSha256 = fingerprint;
            }
            catch (IOException) { DeleteSnapshot(document); }
            catch (InvalidDataException) { DeleteSnapshot(document); }
            catch (UnauthorizedAccessException) { DeleteSnapshot(document); }
            catch (SecurityException) { DeleteSnapshot(document); }
            catch (NotSupportedException) { DeleteSnapshot(document); }
            catch (ArgumentException) { DeleteSnapshot(document); }
            catch (InvalidOperationException) { DeleteSnapshot(document); }
        }

        private DraftRecoveryCheckpoint Checkpoint(DraftRecoveryFile document, bool checkSnapshotHash = true)
        {
            string snapshot = null;
            if (document.SnapshotSha256 != null)
            {
                string candidate = SnapshotPath(document.Generation, GetSourceSlot(document.State.SourcePath));
                if (!checkSnapshotHash || SnapshotMatches(candidate, document.SnapshotSha256)) snapshot = candidate;
            }
            return new DraftRecoveryCheckpoint(document.State, document.Generation, document.CreatedUtc, snapshot);
        }

        private bool SourceMatches(DraftRecoveryState state)
        {
            return GetSourceSlot(state.SourcePath) != 0 && SnapshotMatches(state.SourcePath, state.Fingerprint);
        }

        private static bool SnapshotMatches(string filename, string fingerprint)
        {
            try
            {
                RequirePlainFile(filename);
                var info = new FileInfo(filename);
                return info.Length >= 96 && info.Length <= MaximumSaveBytes &&
                    String.Equals(SlotCopy.Fingerprint(filename), fingerprint, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        private DraftRecoveryFile TryRead(string path)
        {
            try
            {
                RequirePlainFile(path);
                using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    DraftRecoveryFile candidate = DraftRecoveryFile.Read(input);
                    if (GetSourceSlot(candidate.State.SourcePath) == 0 || !SamePath(path, DocumentPath(candidate.State.SourcePath)) ||
                        !TrayPathsMatchProfile(candidate.State)) return null;
                    return candidate;
                }
            }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SecurityException) { return null; }
            catch (ArgumentException) { return null; }
            catch (FormatException) { return null; }
            catch (NotSupportedException) { return null; }
        }

        private void Publish(string path, DraftRecoveryFile document)
        {
            string temporaryFile = Path.Combine(directory, document.Generation + ".pending");
            try
            {
                using (var pending = new FileStream(temporaryFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    document.Write(pending);
                    pending.Flush(true);
                }
                if (File.Exists(path))
                {
                    RequirePlainFile(path);
                    File.Replace(temporaryFile, path, null);
                }
                else File.Move(temporaryFile, path);
            }
            finally { TryDeleteFile(temporaryFile); }
        }

        private FileStream OpenGate()
        {
            RequirePlainDirectory(directory, true);
            Directory.CreateDirectory(directory);
            RequirePlainDirectory(directory);
            string filename = Path.Combine(directory, "checkpoint.lock");
            if (File.Exists(filename)) RequirePlainFile(filename);
            return new FileStream(filename, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        private void DeleteSnapshot(DraftRecoveryFile document)
        {
            string file = SnapshotPath(document.Generation, GetSourceSlot(document.State.SourcePath));
            string parent = Path.GetDirectoryName(file);
            TryDeleteFile(file);
            try
            {
                if (Directory.Exists(parent))
                {
                    RequirePlainDirectory(parent);
                    Directory.Delete(parent, false);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                RequirePlainFile(path);
                File.Delete(path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
        }

        private uint GetSourceSlot(string sourcePath)
        {
            if (IsWithin(storageRoot, sourcePath)) return 0;
            string name = Path.GetFileName(sourcePath);
            uint slot;
            return name.Length == 18 && name.StartsWith("Slot_", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".save", StringComparison.OrdinalIgnoreCase) &&
                UInt32.TryParse(name.Substring(5, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out slot) &&
                slot != UInt32.MaxValue ? slot : 0;
        }

        private bool TrayPathsMatchProfile(DraftRecoveryState state)
        {
            return state.CopyChanges().All(item => item.TrayPath == null || SamePath(Path.GetDirectoryName(item.TrayPath), trayDirectory));
        }

        private string DocumentPath(string sourcePath) { return Path.Combine(directory, PathKey(sourcePath) + ".draft"); }

        private string SnapshotPath(string generation, uint sourceSlot)
        {
            if (!DraftRecoveryFile.IsGeneration(generation) || sourceSlot == 0)
                throw new InvalidDataException("자동 저장 사본의 경로를 확인할 수 없습니다.");
            return Path.Combine(directory, generation,
                String.Format(CultureInfo.InvariantCulture, "Slot_{0:x8}.save", CheckpointSlot(sourceSlot)));
        }

        private static uint CheckpointSlot(uint sourceSlot) { return sourceSlot == 1 ? 2U : 1U; }

        private static string PathKey(string path)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())), 0, 16).Replace("-", "");
        }

        private static string NormalizeDirectory(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool SamePath(string left, string right) { return String.Equals(left, right, StringComparison.OrdinalIgnoreCase); }

        private static bool IsWithin(string parent, string child)
        {
            return SamePath(parent, child) || child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static void RequirePlainFile(string path)
        {
            RequirePlainDirectory(Path.GetDirectoryName(path));
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("자동 저장에 연결된 경로를 사용할 수 없습니다.");
        }

        private static void RequirePlainDirectory(string path, bool mayBeMissing = false)
        {
            for (var location = new DirectoryInfo(path); location != null; location = location.Parent)
            {
                if (mayBeMissing && !location.Exists && !File.Exists(location.FullName)) continue;
                FileAttributes attributes = File.GetAttributes(location.FullName);
                if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) == 0)
                    throw new IOException("자동 저장에 연결된 폴더를 사용할 수 없습니다.");
            }
        }
    }
}
