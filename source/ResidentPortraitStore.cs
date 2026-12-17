using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SimsTrayPlanner
{
    // Sidecar data for the editor. Store the independent picture files and never add fields to the game save.
    internal sealed class ResidentPortraitStore
    {
        private const int MaxMediaBytes = 4 * 1024 * 1024;
        private const int MaxRecordBytes = 1024;
        private readonly string directory, mediaDirectory;

        internal ResidentPortraitStore(string libraryPath, string profile)
        {
            string root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(libraryPath)), "resident-portraits-v1");
            string key = Digest(Encoding.UTF8.GetBytes(Path.GetFullPath(profile).TrimEnd('\\', '/').ToUpperInvariant()));
            directory = Path.Combine(root, key.Substring(0, 32));
            mediaDirectory = Path.Combine(root, "media");
        }

        internal void Remember(SavedTrayLinks links, IReadOnlyList<TrayFamily> trays)
        {
            if (links.AccountId == 0) return;
            foreach (var entry in links.Households)
            {
                string sourceFile = Path.GetFileName(entry.TrayPath);
                var tray = Source(trays, sourceFile, entry.TraySha256);
                if (tray == null) continue;
                if (entry.SimIds.Count == tray.Sims.Count && tray.Sims.All(sim => entry.SimIds.ContainsKey(sim.Id)))
                {
                    string asset = StoreMedia(tray.ThumbnailPath);
                    WriteLink(links.AccountId, "household", entry.HouseholdId, sourceFile, entry.TraySha256, asset,
                        entry.SimIds.Values.OrderBy(id => id));
                }
                foreach (var member in entry.SimIds)
                    RememberSim(links.AccountId, member.Value, sourceFile, entry.TraySha256, tray, member.Key);
            }
            foreach (var entry in links.Members)
            {
                string sourceFile = Path.GetFileName(entry.TrayPath);
                var tray = Source(trays, sourceFile, entry.TraySha256);
                if (tray != null) RememberSim(links.AccountId, entry.SimId, sourceFile, entry.TraySha256, tray, entry.TraySimId);
            }
        }

        private void RememberSim(ulong accountId, ulong savedId, string sourceFile, string sha, TrayFamily tray, ulong trayId)
        {
            if (!tray.Sims.Any(sim => sim.Id == trayId)) return;
            WriteLink(accountId, "sim", savedId, sourceFile, sha, StoreMedia(SimPicture(tray, trayId)), new[] { trayId });
        }

        internal string HouseholdPhoto(ulong accountId, ExistingFamily resident, IReadOnlyList<TrayFamily> trays)
        {
            var link = ReadLink(accountId, "household", resident.Id);
            if (link == null || !resident.Roster.Select(sim => Key(sim.Id)).OrderBy(key => key, StringComparer.Ordinal)
                .SequenceEqual(link.Skip(3))) return null;
            string cached = CachedMedia(link[2]);
            if (cached != null) return cached;
            var tray = Source(trays, link[0], link[1]);
            return tray == null ? null : tray.ThumbnailPath;
        }

        internal string SimPhoto(ulong accountId, ulong simId, IReadOnlyList<TrayFamily> trays)
        {
            var link = ReadLink(accountId, "sim", simId);
            ulong trayId;
            if (link == null || link.Length != 4 || !UInt64.TryParse(link[3], NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out trayId)) return null;
            return CachedMedia(link[2]) ?? SimPicture(Source(trays, link[0], link[1]), trayId);
        }

        private static TrayFamily Source(IReadOnlyList<TrayFamily> trays, string file, string digest)
        {
            var candidates = trays.Where(item => item.Sims.Count != 0 &&
                String.Equals(item.Digest, digest, StringComparison.OrdinalIgnoreCase)).ToArray();
            return candidates.FirstOrDefault(item => String.Equals(item.FileName, file, StringComparison.OrdinalIgnoreCase)) ??
                (candidates.Length == 1 ? candidates[0] : null);
        }

        private static string SimPicture(TrayFamily tray, ulong id)
        {
            if (tray == null) return null;
            string result;
            if (tray.SimThumbnailPaths.TryGetValue(id, out result)) return result;
            return tray.Sims.Count == 1 && tray.Sims[0].Id == id ? tray.ThumbnailPath : null;
        }

        private string LinkPath(ulong accountId, string kind, ulong id)
        {
            string key = Digest(Encoding.UTF8.GetBytes(Key(accountId) + "-" + Key(id)));
            return Path.Combine(directory, kind, key.Substring(0, 32) + ".txt");
        }

        private void WriteLink(ulong accountId, string kind, ulong id, string file, string digest, string asset, IEnumerable<ulong> ids)
        {
            var lines = new[] { file, digest, asset ?? String.Empty }.Concat(ids.Select(Key));
            Publish(LinkPath(accountId, kind, id), Encoding.UTF8.GetBytes(String.Join("\n", lines)));
        }

        private string[] ReadLink(ulong accountId, string kind, ulong id)
        {
            if (id == 0 || accountId == 0) return null;
            byte[] bytes;
            try { bytes = ReadFile(LinkPath(accountId, kind, id), MaxRecordBytes); }
            catch (PathTooLongException) { return null; }
            if (bytes == null) return null;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            return lines.Length >= 4 && lines[0].EndsWith(".householdbinary", StringComparison.OrdinalIgnoreCase) &&
                IsDigest(lines[1]) ? lines : null;
        }

        private string StoreMedia(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            byte[] bytes = ReadFile(path, MaxMediaBytes);
            if (bytes == null) return null;
            string asset = Digest(bytes);
            return Publish(MediaPath(asset), bytes) ? asset : null;
        }

        private string CachedMedia(string key)
        {
            if (!IsDigest(key)) return null;
            try {
                string path = MediaPath(key);
                return File.Exists(path) ? path : null;
            }
            catch (PathTooLongException) { return null; }
        }

        private string MediaPath(string key) { return Path.Combine(mediaDirectory, key + ".portrait"); }

        private static byte[] ReadFile(string path, int limit)
        {
            if (!File.Exists(path)) return null;
            try {
                using (var stream = File.OpenRead(path))
                using (var input = new BinaryReader(stream)) {
                    if (stream.Length <= 0 || stream.Length > limit) return null;
                    int length = (int)stream.Length;
                    byte[] data = input.ReadBytes(length);
                    return data.Length == length ? data : null;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }

        private static bool Publish(string path, byte[] bytes)
        {
            if (File.Exists(path)) return true;
            string folder = Path.GetDirectoryName(path);
            string pending = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsPending = false;
            try {
                Directory.CreateDirectory(folder);
                using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    ownsPending = true;
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                File.Move(pending, path);
                ownsPending = false;
                return true;
            }
            catch (IOException) { return File.Exists(path); }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
            finally {
                try { if (ownsPending) File.Delete(pending); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
        }

        private static string Digest(byte[] data)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(data)).Replace("-", "");
        }

        private static string Key(ulong id) { return id.ToString("X16", CultureInfo.InvariantCulture); }
        private static bool IsDigest(string value) { return value.Length == 64 && value.All(Uri.IsHexDigit); }
    }
}
