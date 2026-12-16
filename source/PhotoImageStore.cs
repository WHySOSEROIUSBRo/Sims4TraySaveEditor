using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace SimsTrayPlanner
{
    internal static class PhotoImageStore
    {
        private const int MaximumBytes = 16 * 1024 * 1024;
        private const int RequestTimeout = 6000;
        private static readonly HashSet<string> Hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "simscommunity.info", "chatelainsims.com", "media.thetab.com", "twinfinite.net",
            "fkxqgntvverrjcnzkpoy.supabase.co", "static.wikia.nocookie.net"
        };

        internal static bool IsPublicReference(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.Port == 443 &&
                uri.UserInfo.Length == 0 && Hosts.Contains(uri.IdnHost);
        }

        internal static Task<Bitmap> LoadAsync(PhotoFrame frame, bool allowNetwork)
        {
            return LoadAsync(frame, allowNetwork, CancellationToken.None);
        }

        internal static Task<Bitmap> LoadAsync(PhotoFrame frame, bool allowNetwork, CancellationToken cancellation)
        {
            return Task.Run(() => Load(frame, allowNetwork, cancellation), cancellation);
        }

        internal static bool MatchesOriginal(PhotoFrame frame, Bitmap bitmap)
        {
            return frame != null && bitmap != null && !String.IsNullOrWhiteSpace(frame.ContentSha256) &&
                String.Equals(frame.ContentSha256, bitmap.Tag as string, StringComparison.OrdinalIgnoreCase);
        }

        private static Bitmap Load(PhotoFrame frame, bool allowNetwork, CancellationToken cancellation)
        {
            if (frame == null || !IsPublicReference(frame.ImageUri)) return null;
            cancellation.ThrowIfCancellationRequested();
            Bitmap embedded = TryReadEmbedded(frame);
            if (embedded != null) return embedded;
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "photo-assets");
            foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".webp" })
            {
                Bitmap bundled = TryRead(Path.Combine(local, frame.Id + extension), frame);
                if (bundled != null) return bundled;
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cache = Path.Combine(appData, "Sims4TrayPlanner", "photo-cache-v1");
            string cacheFile = Path.Combine(cache, CacheName(frame));
            Bitmap cached = TryRead(cacheFile, frame);
            if (cached != null || !allowNetwork) return cached;

            byte[] data;
            try { data = Download(frame.ImageUri, cancellation); }
            catch (WebException) { cancellation.ThrowIfCancellationRequested(); return null; }
            catch (IOException) { return null; }
            cancellation.ThrowIfCancellationRequested();
            if (data == null) return null;
            Bitmap decoded = Decode(data, frame);
            if (decoded == null) return null;
            if (cancellation.IsCancellationRequested)
            {
                decoded.Dispose();
                cancellation.ThrowIfCancellationRequested();
            }
            TryCache(cache, cacheFile, data);
            return decoded;
        }

        private static Bitmap TryReadEmbedded(PhotoFrame frame)
        {
            try
            {
                using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream("MapPhotoAsset." + frame.Id))
                {
                    if (source == null || source.Length == 0 || source.Length > MaximumBytes) return null;
                    byte[] bytes = ReadBounded(source);
                    return bytes == null ? null : Decode(bytes, frame);
                }
            }
            catch (IOException) { return null; }
        }

        private static string CacheName(PhotoFrame frame)
        {
            using (SHA256 sha = SHA256.Create())
            {
                string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(frame.ImageUri.AbsoluteUri))).Replace("-", "");
                return frame.Id + "-" + hash.Substring(0, 20) + ".map-image";
            }
        }

        private static byte[] Download(Uri uri, CancellationToken cancellation)
        {
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect = false;
            request.Timeout = RequestTimeout;
            request.ReadWriteTimeout = RequestTimeout;
            request.UserAgent = "Sims4TrayPlanner/1.0 (world map reference)";
            request.Accept = "image/png,image/jpeg,image/webp";
            using (cancellation.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > MaximumBytes ||
                    !response.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
                using (Stream source = response.GetResponseStream())
                {
                    return source == null ? null : ReadBounded(source);
                }
            }
        }

        private static byte[] ReadBounded(Stream source)
        {
            using (var result = new MemoryStream())
            {
                var buffer = new byte[64 * 1024];
                int count;
                while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (result.Length + count > MaximumBytes) return null;
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }

        private static Bitmap TryRead(string filename, PhotoFrame frame)
        {
            try
            {
                if (!File.Exists(filename)) return null;
                using (var input = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (input.Length == 0 || input.Length > MaximumBytes) return null;
                    byte[] bytes = ReadBounded(input);
                    return bytes == null ? null : Decode(bytes, frame);
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (SecurityException) { return null; }
        }

        private static Bitmap Decode(byte[] data, PhotoFrame frame)
        {
            if (data.Length < 12) return null;
            bool png = data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G';
            bool jpeg = data[0] == 0xff && data[1] == 0xd8;
            bool webp = data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
                data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P';
            if (!png && !jpeg && !webp) return null;
            try
            {
                Bitmap decoded;
                if (webp) decoded = DecodeWebP(data, frame);
                else using (var input = new MemoryStream(data, false)) decoded = DecodeGdi(input, frame);
                if (decoded != null && !String.IsNullOrEmpty(frame.ContentSha256))
                {
                    using (SHA256 sha = SHA256.Create())
                        decoded.Tag = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                }
                return decoded;
            }
            catch (NotSupportedException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (IOException) { return null; }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
            // GDI+ uses this exception for unsupported or corrupt image formats.
            catch (OutOfMemoryException) { return null; }
        }

        private static Bitmap DecodeGdi(Stream stream, PhotoFrame frame)
        {
            using (Image image = Image.FromStream(stream, false, false))
            {
                if (image.Width != frame.Width || image.Height != frame.Height) return null;
                return new Bitmap(image);
            }
        }

        private static Bitmap DecodeWebP(byte[] data, PhotoFrame frame)
        {
            using (var input = new MemoryStream(data, false))
            using (var png = new MemoryStream())
            {
                BitmapDecoder decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
                if (decoder.Frames.Count == 0) return null;
                BitmapFrame first = decoder.Frames[0];
                if (first.PixelWidth != frame.Width || first.PixelHeight != frame.Height) return null;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(first);
                encoder.Save(png);
                png.Position = 0;
                return DecodeGdi(png, frame);
            }
        }

        private static void TryCache(string directory, string path, byte[] data)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(directory);
                if (File.Exists(path)) return;
                File.WriteAllBytes(temporary, data);
                File.Move(temporary, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
            }
        }
    }
}
