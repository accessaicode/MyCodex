using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public class RelayHostClientTests
    {
        [Test]
        public async Task RevokeDeviceAsync_UsesDeviceBoundPurposeTicket()
        {
            using (var relayKey = CngKey.Create(CngAlgorithm.ECDsaP256))
            {
                var fixture = SecureRelayAuthenticatorTests.CreateFixture(relayKey);
                var ticket = QueueAuthentication(
                    fixture,
                    relayKey,
                    RelayTicketPurpose.DeviceRevoke,
                    "device_a",
                    90);
                fixture.Transport.Enqueue(new RelayHttpResponse(
                    200,
                    "{\"tenantId\":\"tenant_a\",\"hostId\":\"" + SecureRelayAuthenticatorTests.HostId +
                    "\",\"deviceId\":\"device_a\",\"revoked\":true}"));
                var client = new RelayHostClient(fixture.Transport, fixture.Authenticator);

                var result = await client.RevokeDeviceAsync(
                    fixture.Config,
                    SecureRelayAuthenticatorTests.HostId,
                    "device_a",
                    CancellationToken.None);

                Assert.That(result, Is.True);
                Assert.That(fixture.Transport.Requests[2].Headers["Authorization"], Is.EqualTo("Bearer " + ticket));
                Assert.That(fixture.Transport.Requests[0].Body, Does.Contain("\"purpose\":\"device_revoke\""));
                Assert.That(fixture.Transport.Requests[2].Url, Does.Contain("/devices/device_a/revoke?tenantId=tenant_a"));
                Assert.That(fixture.Transport.Requests[2].Body, Is.Null);
                AssertRuntimeRequestDoesNotUseManagementBearer(fixture.Transport.Requests[2]);
            }
        }

        [Test]
        public void RevokeDeviceErrors_AreRedacted()
        {
            using (var relayKey = CngKey.Create(CngAlgorithm.ECDsaP256))
            {
                var fixture = SecureRelayAuthenticatorTests.CreateFixture(relayKey);
                var ticket = QueueAuthentication(
                    fixture,
                    relayKey,
                    RelayTicketPurpose.DeviceRevoke,
                    "device_a",
                    90);
                fixture.Transport.Enqueue(new RelayHttpResponse(
                    401,
                    "{\"code\":\"unauthorized\",\"details\":\"" + ticket + "\"}"));
                var client = new RelayHostClient(fixture.Transport, fixture.Authenticator);

                var ex = Assert.ThrowsAsync<InvalidOperationException>(
                    async () => await client.RevokeDeviceAsync(
                        fixture.Config,
                        SecureRelayAuthenticatorTests.HostId,
                        "device_a",
                        CancellationToken.None));

                Assert.That(ex.Message, Does.Contain("HTTP 401"));
                Assert.That(ex.Message, Does.Contain("unauthorized"));
                Assert.That(ex.Message, Does.Not.Contain(ticket));
            }
        }

        private static string QueueAuthentication(
            SecureRelayAuthenticatorTests.TestFixture fixture,
            CngKey relayKey,
            RelayTicketPurpose purpose,
            string deviceId,
            int ticketSeed)
        {
            fixture.Transport.Enqueue(SecureRelayAuthenticatorTests.JsonResponse(
                SecureRelayAuthenticatorTests.CreateChallenge(
                    relayKey,
                    fixture.Config,
                    purpose,
                    deviceId,
                    SecureRelayAuthenticatorTests.Now,
                    SecureRelayAuthenticatorTests.Now + 60000)));
            var ticket = SecureRemoteBase64Url.Encode(CreateBytes(32, ticketSeed));
            fixture.Transport.Enqueue(SecureRelayAuthenticatorTests.JsonResponse(new Dictionary<string, object>
            {
                { "ticket", ticket },
                { "purpose", SecureRelayAuthenticator.GetPurposeValue(purpose) },
                { "expiresAt", SecureRelayAuthenticatorTests.Now + 60000 }
            }));
            return ticket;
        }

        private static byte[] CreateBytes(int length, int seed)
        {
            var result = new byte[length];
            for (var index = 0; index < result.Length; index++)
            {
                result[index] = (byte)(seed + index);
            }

            return result;
        }

        private static void AssertRuntimeRequestDoesNotUseManagementBearer(RelayHttpRequest request)
        {
            Assert.That(request.Headers["Authorization"], Is.Not.EqualTo("Bearer tenant-secret-value"));
            Assert.That(request.Url, Does.Not.Contain("tenant-secret-value"));
            Assert.That(request.Body ?? string.Empty, Does.Not.Contain("tenant-secret-value"));
        }
    }
}
