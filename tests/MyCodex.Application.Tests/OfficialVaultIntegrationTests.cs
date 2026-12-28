using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    public sealed class OfficialVaultIntegrationTests
    {
        [Test]
        public async Task TwoWindowsProfilesTransferAndResolveOneSelectedCredential()
        {
            var root = Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_PROFILES");
            if (string.IsNullOrEmpty(root)) Assert.Ignore("Requires two signed-in disposable development profiles.");
            Assert.That(Path.GetFullPath(root), Does.StartWith(Path.Combine(Path.GetTempPath(), "mycodex-vault-qa-")).IgnoreCase);
            var executable = Environment.GetEnvironmentVariable("MYCODEX_QA_AUTH_EXE");
            Assert.That(File.Exists(executable), Is.True);
            using (var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
            {
                var token = lifetime.Token;
                var first = Client(root, "a");
                var second = Client(root, "b");
                var recovery = Client(root, "c");
                Assert.That(first.ReadSession().AccountId, Is.EqualTo(second.ReadSession().AccountId));
                Assert.That(first.ReadSession().AccountId, Is.EqualTo(recovery.ReadSession().AccountId));
                Assert.That(first.ReadSession().DeviceId, Is.Not.EqualTo(second.ReadSession().DeviceId));
                var sourceHost = Host(root, "a", executable);
                var destinationHost = Host(root, "b", executable);
                var sourceAuth = new AuthenticationCenterClient("QA source", sourceHost.RequestAsync, true);
                var destinationAuth = new AuthenticationCenterClient("QA destination", destinationHost.RequestAsync, true);
                using (var a = new OfficialVault(first, applyLive: import => import()))
                using (var b = new OfficialVault(second, applyLive: import => import()))
                using (var c = new OfficialVault(recovery, applyLive: import => import()))
                try
                {
                    await a.RefreshAsync(token);
                    Assert.That(a.Current, Is.Null);
                    await Seed(sourceHost, "one", null, token);
                    await Seed(sourceHost, "omitted", null, token);
                    var source = await a.LocalEntriesAsync(sourceAuth, token);
                    var item = source.Entries.Single(e => e.Id == "one");
                    await a.RefreshAsync(token);
                    Assert.That(a.Current, Is.Null);
                    const string pin = "012345";
                    await a.CreateAsync(pin, token);
                    await a.RefreshAsync(token);
                    var peer = (await a.ComputersAsync(token)).Single(d => d.Id == second.ReadSession().DeviceId);
                    await b.RefreshAsync(token);
                    Assert.That(b.Trusted, Is.False);
                    await a.PushAsync(sourceAuth, source.Target, item, true, token);
                    Assert.ThrowsAsync<CloudRequestException>(async () => await b.SnapshotAsync(token));
                    await sourceHost.ShutdownAsync(token);
                    await c.RefreshAsync(token);
                    await c.RecoverAsync(pin,null,token);
                    await c.RefreshAsync(token);
                    var offlineCopy = (await c.SnapshotAsync(token)).Entries.Single();
                    var emptyDestination = await c.LocalEntriesAsync(destinationAuth,token);
                    var offlinePreview = await c.InspectAsync(destinationAuth,emptyDestination.Target,offlineCopy,true,token);
                    await c.RestoreAsync(destinationAuth,emptyDestination.Target,offlineCopy,offlinePreview,false,token);
                    Assert.That((await c.LocalEntriesAsync(destinationAuth,token)).Entries.Select(e=>e.Id),Does.Contain(item.Id));
                    sourceHost = Host(root, "a", executable);
                    sourceAuth = new AuthenticationCenterClient("QA source",sourceHost.RequestAsync,true);
                    await a.TrustAsync(peer, token);
                    var snapshot = await b.SnapshotAsync(token);
                    Assert.That(snapshot.Entries.Length, Is.EqualTo(1));
                    var entry = snapshot.Entries.Single();
                    var destination = await b.LocalEntriesAsync(destinationAuth, token);
                    var preview = await b.InspectAsync(destinationAuth, destination.Target, entry, true, token);
                    Assert.That(preview["id"], Is.EqualTo(item.Id));
                    await b.RestoreAsync(destinationAuth, destination.Target, entry, preview, true, token);
                    var restored = (await b.LocalEntriesAsync(destinationAuth, token)).Entries.Single(e => e.Id == item.Id);
                    await Seed(destinationHost, item.Id, restored.Version, token);
                    restored = (await b.LocalEntriesAsync(destinationAuth, token)).Entries.Single(e => e.Id == item.Id);
                    await b.PushAsync(destinationAuth, destination.Target, restored, true, token);
                    Assert.That(Assert.ThrowsAsync<CloudRequestException>(async () =>
                        await a.PushAsync(sourceAuth, source.Target, item, true, token)).Status, Is.EqualTo(409));
                    var changed = (await a.SnapshotAsync(token)).Entries.Single();
                    await a.PushAsync(sourceAuth, source.Target, item, true, token, changed);

                    Assert.That(c.Trusted, Is.True);
                    await a.RevokeAsync(peer, token);
                    await a.RefreshAsync(token);
                    await a.ChangePinAsync("026875", Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_PASSWORD"), token);
                    await a.RefreshAsync(token);
                    var previousPin = Assert.ThrowsAsync<CloudRequestException>(async () => await b.RecoverAsync(pin,null,token));
                    Assert.That(previousPin.Code,Is.EqualTo("sync_wrong_9"));
                    var rotated = (await c.SnapshotAsync(token)).Entries.Single();
                    await c.InspectAsync(sourceAuth, source.Target, rotated, false, token);
                    Assert.ThrowsAsync<CloudRequestException>(async () => await b.SnapshotAsync(token));
                    await a.RemoveAsync(rotated, token);
                    Assert.That(Assert.ThrowsAsync<CloudRequestException>(async () =>
                        await a.PushAsync(sourceAuth, source.Target, item, true, token)).Status, Is.EqualTo(409));
                    Assert.That((await c.SnapshotAsync(token)).Entries.Single().Deleted, Is.True);
                    await a.RefreshAsync(token);
                    await b.DeleteAsync(Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_PASSWORD"),token);
                    await b.RefreshAsync(token);
                    Assert.That(b.Current,Is.Null);
                    Assert.That((await b.LocalEntriesAsync(destinationAuth,token)).Entries.Select(e=>e.Id),Does.Contain(item.Id));
                    Assert.That((await first.GetAccountAsync(first.ReadSession(),token)),Is.Not.Null);
                    await first.DeleteAccountAsync(first.ReadSession(), token);
                    Assert.That(first.ReadSession(), Is.Null);
                    Assert.That(Assert.ThrowsAsync<CloudRequestException>(async () => await c.RefreshAsync(token)).Status, Is.EqualTo(403));
                }
                finally
                {
                    await sourceHost.ShutdownAsync(CancellationToken.None);
                    await destinationHost.ShutdownAsync(CancellationToken.None);
                }
            }
        }

        private sealed class Offline : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token) =>
                Task.FromException<HttpResponseMessage>(new HttpRequestException("offline"));
        }

        [Test]
        public async Task BulkSyncMergesTwoAuthorizedTargetsAndPreservesOfflineEdits()
        {
            var mailbox = Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_MAILBOX");
            if (string.IsNullOrEmpty(mailbox)) Assert.Ignore("Requires a disposable loopback Cloud and its development mailbox.");
            var origin = new Uri(Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_ORIGIN"));
            Assert.That(origin.IsLoopback, Is.True);
            var exe = Environment.GetEnvironmentVariable("MYCODEX_QA_AUTH_EXE");
            var root = Directory.CreateDirectory(Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N"))).FullName;
            var ca = Client(root, "a");
            var cb = Client(root, "b");
            var email = Guid.NewGuid().ToString("N") + "@example.invalid";
            var password = "Qa!" + Guid.NewGuid().ToString("N");
            using (var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(4)))
            {
                var t = lifetime.Token;
                var ha = Host(root, "a", exe);
                var hb = Host(root, "b", exe);
                var aa = new AuthenticationCenterClient("a", ha.RequestAsync);
                var ab = new AuthenticationCenterClient("b", hb.RequestAsync);
                try
                {
                    var challenge = await ca.RequestCodeAsync(email, t, "register");
                    await ca.LoginAsync(challenge, File.ReadAllLines(Path.Combine(mailbox, challenge + ".eml")).Last(), t, password, email);
                    await cb.LoginAsync(await cb.RequestCodeAsync(email, t, "login"), "", t, password, email);
                    using (var a = new OfficialVault(ca, Path.Combine(root, "a"), applyLive: import => import()))
                    using (var b = new OfficialVault(cb, Path.Combine(root, "b"), applyLive: import => import()))
                    {
                        await a.CreateAsync("012345", t);
                        await a.RefreshAsync(t);
                        await a.TrustAsync((await a.ComputersAsync(t)).Single(), t);
                        await b.RefreshAsync(t);
                        await Seed(ha, "first", null, t);
                        await Seed(hb, "second", null, t);
                        await a.EnableAllAsync(aa, t);
                        await a.SyncAutomaticAsync(aa, t);
                        await b.SyncAutomaticAsync(ab, t);
                        Assert.That((await b.LocalEntriesAsync(ab, t)).Entries.Select(x => x.Id), Is.EquivalentTo(new[] { "second" }));
                        await b.EnableAllAsync(ab, t);
                        await b.SyncAutomaticAsync(ab, t);
                        await a.SyncAutomaticAsync(aa, t);
                        var left = await a.LocalEntriesAsync(aa, t);
                        var right = await b.LocalEntriesAsync(ab, t);
                        Assert.That(left.Entries.Select(x => x.Id), Is.EquivalentTo(new[] { "first", "second" }));
                        Assert.That(right.Entries.Select(x => x.Id), Is.EquivalentTo(left.Entries.Select(x => x.Id)));
                        Assert.That(a.LastReport().Issues, Is.Empty);
                        Assert.That(b.LastReport().Issues, Is.Empty);

                        await Seed(ha, "third", null, t);
                        await a.SyncAutomaticAsync(aa, t);
                        await b.SyncAutomaticAsync(ab, t);
                        Assert.That(b.LastReport().Downloaded, Is.EqualTo(1));
                        var one = left.Entries.Single(x => x.Id == "first");
                        await Seed(ha, one.Id, one.Version, t);
                        await Seed(hb, one.Id, right.Entries.Single(x => x.Id == one.Id).Version, t);
                        using (var offlineHttp = new HttpClient(new Offline()))
                        using (var offline = new OfficialVault(new OfficialCloudClient(Path.Combine(root, "b"), origin.AbsoluteUri, true, offlineHttp), Path.Combine(root, "b")))
                            Assert.CatchAsync(async () => await offline.SyncAutomaticAsync(ab, t));
                        Assert.That(b.LastReport().RetryPending, Is.True);
                        await a.SyncAutomaticAsync(aa, t);
                        await b.SyncAutomaticAsync(ab, t);
                        var report = b.LastReport();
                        var conflict = report.Issues.Single();
                        Assert.That(conflict.Reason, Is.EqualTo("conflict"));
                        await b.ResolveAsync(ab, report, conflict, false, t);
                        Assert.That((await b.SyncAllAsync(ab, t)).Issues, Is.Empty);

                        Assert.That(b.LastReport().RetryPending, Is.False);
                        var second = (await b.LocalEntriesAsync(ab, t)).Entries.Single(x => x.Id == "second");
                        await Seed(hb, second.Id, second.Version, t, "https://changed.example.invalid/api");
                        var changedEndpoint = (await b.SyncAllAsync(ab, t)).Issues.Single();
                        Assert.That(changedEndpoint.Reason, Is.EqualTo("conflict"));
                        await b.ResolveAsync(ab, b.LastReport(), changedEndpoint, true, t);
                        Assert.That((await a.SyncAllAsync(aa, t)).Issues.Single().Reason, Is.EqualTo("conflict"));
                        var endpointConflict = a.LastReport();
                        await a.ResolveAsync(aa, endpointConflict, endpointConflict.Issues.Single(), false, t);

                        var third = (await b.LocalEntriesAsync(ab, t)).Entries.Single(x => x.Id == "third");
                        await hb.RequestAsync("gui/provider/delete", new Dictionary<string, object> {
                            { "providerId", third.Id }, { "expectedVersion", third.Version } }, t);
                        await b.SyncAutomaticAsync(ab, t);
                        Assert.That((await b.LocalEntriesAsync(ab, t)).Entries.Any(x => x.Id == third.Id), Is.False);
                        var copy = (await a.LocalEntriesAsync(aa, t)).Entries.Single(x => x.Id == third.Id);
                        var id = a.GetLink(left.Target, copy).EntryId;
                        await a.RemoveAsync((await a.SnapshotAsync(t)).Entries.Single(x => x.Id == id), t, true);
                        await a.SyncAutomaticAsync(aa, t);
                        Assert.That(a.LastReport().Removed, Is.EqualTo(1));
                        Assert.That((await a.LocalEntriesAsync(aa, t)).Entries.Any(x => x.Id == third.Id), Is.False);
                        var active = (await a.LocalEntriesAsync(aa, t)).Entries.Single(x => x.Id == one.Id);
                        var cloudId = a.GetLink(left.Target, active).EntryId;
                        await a.RemoveAsync((await a.SnapshotAsync(t)).Entries.Single(x => x.Id == cloudId), t, true);
                        var activeIssue = (await a.SyncAllAsync(aa, t)).Issues.Single();
                        Assert.That(activeIssue.Reason, Is.EqualTo("inUse"));
                        await Seed(ha, active.Id, active.Version, t);
                        var edited = await a.SyncAllAsync(aa, t);
                        Assert.That(edited.Issues.Single().Reason, Is.EqualTo("deletedEdited"));
                        await a.ResolveAsync(aa, edited, edited.Issues.Single(), true, t);
                        Assert.That((await a.SyncAllAsync(aa, t)).Issues, Is.Empty);
                        await Seed(ha, "label-a", null, t, name: "Shared label");
                        await Seed(hb, "label-b", null, t, name: "Shared label");
                        await a.SyncAutomaticAsync(aa, t);
                        var duplicate = await b.SyncAllAsync(ab, t);
                        Assert.That(duplicate.Issues.Count(i => i.Reason == "sameName"), Is.EqualTo(2));
                        Assert.That((await b.LocalEntriesAsync(ab, t)).Entries.Any(x => x.Id == "label-a"), Is.False);
                        var other = (await b.LocalEntriesAsync(ab, t)).Entries.Single(x => x.Id == "label-b");
                        await Seed(hb, other.Id, other.Version, t, name: "Independent provider");
                        Assert.That((await b.SyncAllAsync(ab, t)).Issues, Is.Empty);
                        Assert.That((await b.LocalEntriesAsync(ab, t)).Entries.Any(x => x.Id == "label-a"), Is.True);

                        b.SetSelectedSync(false);
                        await Seed(ha, "paused", null, t);
                        await a.SyncAutomaticAsync(aa, t);
                        await b.SyncAutomaticAsync(ab, t);
                        Assert.That((await b.LocalEntriesAsync(ab, t)).Entries.Any(x => x.Id == "paused"), Is.False);
                    }
                }
                finally
                {
                    await ha.ShutdownAsync(CancellationToken.None);
                    await hb.ShutdownAsync(CancellationToken.None);
                    foreach (var profile in new[] { "a", "b" })
                    {
                        var path = Path.Combine(root, profile, "cloud-v2", "development", "installation.id");
                        if (File.Exists(path)) OfficialCloudFormKeyboardTests.CloudFixture.DeleteIdentity(File.ReadAllText(path));
                    }
                    Directory.Delete(root, true);
                }
            }
        }

        private static OfficialCloudClient Client(string root, string name) =>
            new OfficialCloudClient(Path.Combine(root, name), Environment.GetEnvironmentVariable("MYCODEX_QA_VAULT_ORIGIN") ?? "http://127.0.0.1:2018", true);

        private static LocalAuthenticationHost Host(string root, string name, string executable) =>
            new LocalAuthenticationHost("bundled", executable, Path.Combine(root, name, "home"), Path.Combine(root, name, "auth"));

        private static Task Seed(LocalAuthenticationHost host, string id, string expectedVersion, CancellationToken token,
            string endpoint = "https://vault-qa.example.invalid/v1", string name = null)
        {
            var fields = new Dictionary<string, object>
            {
                { "id", id }, { "name", name ?? id }, { "kind", "responses" }, { "presetId", "custom" },
                { "baseUrl", endpoint }, { "model", "qa-model" },
                { "apiKey", "synthetic-qa-" + Guid.NewGuid().ToString("N") }
            };
            if (expectedVersion != null) fields["expectedVersion"] = expectedVersion;
            return host.RequestAsync("gui/provider/save", fields, token);
        }
    }
}
