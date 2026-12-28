using System;
using System.IO;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class RemoteBindingStoreTests
    {
        [Test]
        public void Constructor_RequiresExplicitPath()
        {
            Assert.That(typeof(JsonRemoteBindingStore).GetConstructor(Type.EmptyTypes), Is.Null);
        }

        [Test]
        public void ApprovedGrant_AuthorizesExactKeysAndVersion()
        {
            var store = new JsonRemoteBindingStore(CreatePath());
            store.ApproveCloudGrant("tenant", "host", CreateGrant("claim", 1));

            var active = store.FindActive("tenant", "host", "device");
            Assert.That(active, Is.Not.Null);
            Assert.That(active.DeviceSigningPublicKey, Is.EqualTo("signing"));
            Assert.That(active.DeviceAgreementPublicKey, Is.EqualTo("agreement"));
            Assert.That(active.BindingVersion, Is.EqualTo(1));
        }

        [Test]
        public void RevokedBinding_DoesNotAuthorize()
        {
            var store = new JsonRemoteBindingStore(CreatePath());
            store.ApproveCloudGrant("tenant", "host", CreateGrant("claim", 1));
            store.Revoke("tenant", "host", "device");

            Assert.That(store.FindActive("tenant", "host", "device"), Is.Null);
        }

        [Test]
        public void OldConfigAndBindingData_AreDiscarded()
        {
            var path = CreatePath();
            File.WriteAllText(path, "{\"version\":0,\"bindings\":[{\"tenantId\":\"tenant\",\"hostId\":\"host\",\"deviceId\":\"device\",\"state\":\"active\"}]}");

            var store = new JsonRemoteBindingStore(path);

            Assert.That(store.FindActive("tenant", "host", "device"), Is.Null);
        }

        [Test]
        public void NewerGrant_ReplacesPreviousActiveBinding()
        {
            var store = new JsonRemoteBindingStore(CreatePath());
            store.ApproveCloudGrant("tenant", "host", CreateGrant("claim-1", 1));
            store.ApproveCloudGrant("tenant", "host", CreateGrant("claim-2", 2));

            var active = store.FindActive("tenant", "host", "device");
            Assert.That(active.ClaimId, Is.EqualTo("claim-2"));
            Assert.That(active.BindingVersion, Is.EqualTo(2));
            Assert.That(store.ListActive("tenant", "host"), Has.Count.EqualTo(1));
        }

        [Test]
        public void Grant_RejectsChangedIdentityForExistingDevice()
        {
            var store = new JsonRemoteBindingStore(CreatePath());
            store.ApproveCloudGrant("tenant", "host", CreateGrant("claim-1", 1));
            var changed = CreateGrant("claim-2", 2);
            changed.Device.SigningKey = "changed-signing";

            Assert.Throws<InvalidDataException>(() => store.ApproveCloudGrant("tenant", "host", changed));
        }

        [Test]
        public void CorruptBindingData_FailsClosed()
        {
            var path = CreatePath();
            File.WriteAllText(path, "{\"version\":1,\"bindings\":[");
            var store = new JsonRemoteBindingStore(path);

            Assert.Throws<InvalidOperationException>(
                () => store.FindActive("tenant", "host", "device"));
        }

        private static OfficialCloudClient.Grant CreateGrant(string requestId, int bindingVersion)
        {
            return new OfficialCloudClient.Grant
            {
                RequestId = requestId,
                BindingVersion = bindingVersion,
                Device = new OfficialCloudClient.Device
                {
                    Id = "device",
                    Role = "controller",
                    SigningKey = "signing",
                    AgreementKey = "agreement"
                }
            };
        }

        private static string CreatePath()
        {
            var directory = Path.Combine(
                TestContext.CurrentContext.WorkDirectory,
                "remote-bindings-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "bindings.json");
        }
    }
}
