using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class CloudVaultCryptoTests
    {
        [Test]
        public void EntryVersionsUseIndependentKeysAndAuthenticateTheirContext()
        {
            var first = VaultCrypto.Random(32);
            var next = VaultCrypto.Random(32);
            var data = VaultCrypto.Seal(first,VaultCrypto.Bytes("synthetic"),"entry/1");
            Assert.That(VaultCrypto.Open(first,data,"entry/1"),Is.EqualTo(VaultCrypto.Bytes("synthetic")));
            Assert.Throws<CryptographicException>(()=>VaultCrypto.Open(next,data,"entry/1"));
            Assert.Throws<CryptographicException>(()=>VaultCrypto.Open(first,data,"entry/2"));
        }

        [TestCase("012345",true)]
        [TestCase("12345",false)]
        [TestCase("1234567",false)]
        [TestCase("１２３４５６",false)]
        public void SyncPinUsesExactlySixAsciiDigits(string text,bool valid) =>
            Assert.That(OfficialVault.ValidPin(text),Is.EqualTo(valid));

        [Test]
        public async Task OutboxPersistsOnlyRoutingFieldsAndRetriesTheSameEvent()
        {
            var dir=Path.Combine(Path.GetTempPath(),"mycodex-notice-"+Guid.NewGuid().ToString("N"));
            var account=Guid.NewGuid().ToString("D");
            try
            {
                var item=new RemoteRelayEvent {EventType=RemoteEventTypes.ApprovalRequested,RequestId="request-number",NoticeTitle="private synthetic title",
                    Payload=new Dictionary<string,object>{{"sessionId","qa-session"},{"detailsText","private synthetic message"}}};
                var queue=new CloudTaskOutbox(dir);
                queue.Enqueue(account,CloudTaskOutbox.Select(item));queue.Enqueue(account,CloudTaskOutbox.Select(item));
                var path=Directory.GetFiles(dir,"*.json",SearchOption.AllDirectories);Assert.That(path.Length,Is.EqualTo(1));
                Assert.That(File.ReadAllText(path[0]),Does.Not.Contain("private synthetic message").And.Not.Contain("private synthetic title"));
                Assert.ThrowsAsync<IOException>(async()=>await queue.DrainAsync(account,n=>Task.FromException(new IOException()),CancellationToken.None));
                var delivered=0;
                await new CloudTaskOutbox(dir).DrainAsync(account,n=>
                {
                    Assert.That(n.eventId,Is.EqualTo(CloudTaskOutbox.Select(item).eventId));
                    Assert.That(n.title,Is.EqualTo("private synthetic title"));
                    Assert.That(n.text,Is.EqualTo("private synthetic message"));
                    delivered++;
                    return Task.CompletedTask;
                },CancellationToken.None);
                Assert.That(delivered,Is.EqualTo(1));Assert.That(File.Exists(path[0]),Is.False);
            }
            finally { if(Directory.Exists(dir))Directory.Delete(dir,true); }
        }
    }
}
