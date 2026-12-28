using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class SharedRelayLifecycleTests
    {
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "shared-relay-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, true);
        }

        [Test]
        public async Task Ownership_SerializesConcurrentLeasesAndReleasesOnlyTheRequestedUser()
        {
            var stores = Enumerable.Range(0, 8).Select(_ => new SharedRelayStateStore(_root, identity => identity != null)).ToArray();
            await Task.WhenAll(stores.Select((store, index) => Task.Run(() => store.WithLock(state =>
            {
                state.Leases.Add(new SharedRelayLease
                {
                    Id = index.ToString(),
                    User = new SharedRelayProcessRecord { ProcessId = 42, ExecutablePath = "client.exe", StartTimeUtcTicks = 123 }
                });
                return true;
            }, CancellationToken.None))));

            stores[0].WithLock(state =>
            {
                Assert.That(state.Leases.Count, Is.EqualTo(8));
                state.Leases.RemoveAll(lease => lease.Id == "0");
                return true;
            }, CancellationToken.None);
            Assert.That(stores[1].WithLock(state => state.Leases.Count, CancellationToken.None), Is.EqualTo(7));
        }

        [Test]
        public void Ownership_RejectsReusedPidWrongPathAndWrongStartTime()
        {
            SharedRelayProcessRecord current;
            using (var process = Process.GetCurrentProcess()) current = SharedRelayProcessRecord.Capture(process);
            var store = new SharedRelayStateStore(_root);
            store.WithLock(state =>
            {
                state.Leases.Add(new SharedRelayLease { Id = "valid", User = current });
                state.Leases.Add(new SharedRelayLease { Id = "reused", User = new SharedRelayProcessRecord
                {
                    ProcessId = current.ProcessId, ExecutablePath = current.ExecutablePath,
                    StartTimeUtcTicks = current.StartTimeUtcTicks + 1
                } });
                state.Leases.Add(new SharedRelayLease { Id = "other-path", User = new SharedRelayProcessRecord
                {
                    ProcessId = current.ProcessId, ExecutablePath = current.ExecutablePath + ".other",
                    StartTimeUtcTicks = current.StartTimeUtcTicks
                } });
                return true;
            }, CancellationToken.None);

            Assert.That(store.WithLock(state => state.Leases.Select(lease => lease.Id).ToArray(), CancellationToken.None),
                Is.EqualTo(new[] { "valid" }));
        }

        [Test]
        public void Ownership_UnknownProcessInspectionAndMalformedLeaseDoNotGrantShutdownPermission()
        {
            var writer = new SharedRelayStateStore(_root, identity => true);
            writer.WithLock(state =>
            {
                state.Leases.Add(new SharedRelayLease { Id = "unknown", User = new SharedRelayProcessRecord
                {
                    ProcessId = 42, ExecutablePath = "client.exe", StartTimeUtcTicks = 123
                } });
                return true;
            }, CancellationToken.None);
            var record = Path.Combine(_root, "Relay", "shared-host.json");
            var original = File.ReadAllText(record);
            var called = false;
            var inaccessible = new SharedRelayStateStore(_root, identity => { throw new UnauthorizedAccessException(); });
            Assert.Throws<UnauthorizedAccessException>(() => inaccessible.WithLock(state => called = true, CancellationToken.None));
            Assert.That(called, Is.False);
            Assert.That(File.ReadAllText(record), Is.EqualTo(original));

            File.WriteAllText(record, "{\"Leases\":[{\"Id\":\"broken\",\"User\":null}]}");
            Assert.Throws<InvalidDataException>(() => writer.WithLock(state => called = true, CancellationToken.None));
            Assert.That(called, Is.False);
        }

        [Test]
        public void Ownership_LiveUserFromConflictingInstallationIsNotRemoved()
        {
            var store = new SharedRelayStateStore(_root, identity => true);
            store.WithLock(state =>
            {
                state.InstallationExecutable = "first.exe";
                state.Leases.Add(new SharedRelayLease { Id = "other-installation", User = new SharedRelayProcessRecord
                {
                    ProcessId = 42, ExecutablePath = "second.exe", StartTimeUtcTicks = 123
                } });
                return true;
            }, CancellationToken.None);
            var path = Path.Combine(_root, "Relay", "shared-host.json");
            var original = File.ReadAllText(path);
            Assert.Throws<InvalidDataException>(() => store.WithLock(state => state.Leases.Count, CancellationToken.None));
            Assert.That(File.ReadAllText(path), Is.EqualTo(original));
        }
    }
}
