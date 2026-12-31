using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.DTOs;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Shared.Constants;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class MessageImageLoaderTests
    {
        private static byte[] Sample()
        {
            using (var bitmap = new Bitmap(7, 3))
            using (var stream = new MemoryStream())
            {
                bitmap.SetPixel(1, 1, Color.Red);
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        private static void Verify(Bitmap bitmap)
        {
            using (bitmap)
            {
                Assert.That(bitmap.Size, Is.EqualTo(new Size(7, 3)));
                Assert.That(bitmap.GetPixel(1, 1).ToArgb(), Is.EqualTo(Color.Red.ToArgb()));
            }
        }

        [Test]
        public async Task WebAndEmbeddedImagesAreOnlyReadOnRequest()
        {
            var handler = new ImageHandler();
            using (var client = new HttpClient(handler))
            {
                var base64 = Convert.ToBase64String(Sample());
                var doc = new MessageTextDocument("![logo](https://example.org/a.png)\n\n![inline](data:image/png;base64," + base64 + ")", false);
                var images = doc.Elements.Where(e => e.Kind == MessageElementKind.Image).ToArray();
                Assert.That(images.Length, Is.EqualTo(2));
                Verify(await MessageImageLoader.LoadAsync(images[1].Value, null, default, client));
                Assert.That(handler.Requests, Is.Zero);
                Verify(await MessageImageLoader.LoadAsync(images[0].Value, null, default, client));
                Assert.That(handler.Requests, Is.EqualTo(1));
            }
        }

        [TestCase("ftp://example.org/a.png")]
        [TestCase("https://user@example.org/a.png")]
        [TestCase("file://server/a.png")]
        [TestCase("data:image/svg+xml,content")]
        public void InvalidSourcesNeverReachNetwork(string source)
        {
            var handler = new ImageHandler();
            using (var client = new HttpClient(handler))
            {
                Assert.ThrowsAsync<InvalidDataException>(async () =>
                    await MessageImageLoader.LoadAsync(source, null, default, client));
                Assert.That(handler.Requests, Is.Zero);
            }
        }

        [Test]
        public async Task FileUriWithSpacesLoadsWithoutHoldingTheFileOpen()
        {
            var folder = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N")));
            var path = Path.Combine(folder.FullName, "test image.png");
            File.WriteAllBytes(path, Sample());
            var bitmap = await MessageImageLoader.LoadAsync(new Uri(path).AbsoluteUri, null, default);
            File.Delete(path);
            Verify(bitmap);
        }

        [TestCase(CodexRuntimeSources.Wsl)]
        [TestCase(CodexRuntimeSources.RemoteMacSsh)]
        [TestCase(CodexRuntimeSources.RemoteUnixSsh)]
        public async Task RelativeImageUsesOriginalTargetOnly(string source)
        {
            var fs = new ImageFiles();
            var scope = new AppServerFileWindowRuntimeScope { RuntimeSource = source, RuntimeProfileId = "a", RemoteProfileId = "b" };
            var context = new MessageViewerContext((IAppServerClient)fs.GetTransparentProxy(), null,
                new WorkspaceInfo { RootPath = "/project" }, scope, () => scope, () => ApprovalMode.ReadOnly, "target", null);
            Verify(await MessageImageLoader.LoadAsync("src/test.png", context, default));
            Assert.That(fs.Path, Is.EqualTo("/project/src/test.png"));
            scope = null;
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await MessageImageLoader.LoadAsync("another.png", context, default));
            Assert.That(fs.Path, Is.EqualTo("/project/src/test.png"));
        }

        private sealed class ImageHandler : HttpMessageHandler
        {
            internal int Requests;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
            {
                Requests++;
                return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(Sample()) });
            }
        }

        private sealed class ImageFiles : RealProxy
        {
            internal string Path;
            internal ImageFiles() : base(typeof(IAppServerClient)) { }

            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                if (call.MethodName != "ReadFileAsync") return new ReturnMessage(new NotSupportedException(call.MethodName), call);
                Path = (string)call.Args[0];
                var result = Task.FromResult(new AppServerFileSystemReadResult { DataBase64 = Convert.ToBase64String(Sample()) });
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }
    }
}
