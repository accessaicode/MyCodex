using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Services;

namespace MyCodex.WinForms.Forms
{
    internal static class MessageImageLoader
    {
        private const int MaxBytes = 16 * 1024 * 1024;
        private const long MaxPixels = 24 * 1000 * 1000;
        private static readonly HttpClient Web = new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            MaxAutomaticRedirections = 4
        })
        {
            Timeout = TimeSpan.FromSeconds(15),
            MaxResponseContentBufferSize = MaxBytes
        };

        internal static async Task<Bitmap> LoadAsync(string source, MessageViewerContext context,
            CancellationToken cancellation, HttpClient web = null)
        {
            cancellation.ThrowIfCancellationRequested();
            byte[] bytes;
            if (source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                const string prefix = ";base64,";
                int split = source.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (split < 0) throw new InvalidDataException();
                bytes = DecodeBase64(source.Substring(split + prefix.Length));
            }
            else if (MessageReference.IsFile(source, true))
            {
                var path = context == null ? MessageReference.Resolve(source, null, false) : context.Resolve(source);
                if (path == null) throw new InvalidDataException();
                if (context != null)
                    bytes = await context.ReadImageAsync(path, cancellation);
                else
                    bytes = await ReadLocalAsync(path, cancellation);
            }
            else
            {
                if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
                    (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                    throw new InvalidDataException();
                using (var response = await (web ?? Web).GetAsync(uri, cancellation))
                {
                    response.EnsureSuccessStatusCode();
                    bytes = await response.Content.ReadAsByteArrayAsync();
                }
            }

            return await Task.Run(() =>
            {
                if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException();
                using (var stream = new MemoryStream(bytes, false))
                using (var image = Image.FromStream(stream))
                {
                    if (!(image is Bitmap) || (long)image.Width * image.Height > MaxPixels) throw new InvalidDataException();
                    return new Bitmap(image);
                }
            }, cancellation);
        }

        internal static byte[] DecodeBase64(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > (MaxBytes + 2) / 3 * 4) throw new InvalidDataException();
            return Convert.FromBase64String(value);
        }

        internal static Task<byte[]> ReadLocalAsync(string path, CancellationToken cancellation)
        {
            return Task.Run(() =>
            {
                if (!WorkspacePathUtilities.LooksLikeWindowsDriveAbsolutePath(path) ||
                    new DriveInfo(path.Substring(0, 1)).DriveType == DriveType.Network)
                    throw new InvalidDataException();
                using (var file = File.OpenRead(path))
                using (var reader = new BinaryReader(file))
                {
                    if (file.Length > MaxBytes) throw new InvalidDataException();
                    return reader.ReadBytes((int)file.Length);
                }
            }, cancellation);
        }
    }
}
