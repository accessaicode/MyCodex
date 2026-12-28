using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Application.Tests.TestSupport;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.AppServer;
using MyCodex.Infrastructure.AuthenticationCenter;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class AuthenticationHostCompatibilityTests
    {
        private const string PreviousUpstream = "85ad4969b3399500baaea9d46b1e08f87aba80e1";
        private const string CurrentUpstream = "768eec9ca94db629f086e8c01ca91e2f63bb273d";
        private const string SyntheticSource = "dddddddddddddddddddddddddddddddddddddddd";
        private const string EarlierUpstream = "790ed8009df809bedaf6c31b5ced05da46bb1f1f";
        private const string LinuxX64 = "x86_64-unknown-linux-gnu";
        private const string LinuxArm = "aarch64-unknown-linux-gnu";
        private const string MacArm = "aarch64-apple-darwin";

        private static IEnumerable<TestCaseData> CompatibleReleases()
        {
            yield return new TestCaseData("0.6.1", "dc416aebb3b4d2dd062aff7c7361f9388b88e9d7", LinuxX64,
                "79f79a54d7de1dd564be4fc26c9b4be84b95a8c2b4546062db9c585dac4860a8");
            yield return new TestCaseData("0.6.1", "dc416aebb3b4d2dd062aff7c7361f9388b88e9d7", LinuxArm,
                "8e1aa3a9ac076fc29d177018e02cf92c810e878a094d7d39c2e74792dc0a4a69");
            yield return new TestCaseData("0.6.1", "dc416aebb3b4d2dd062aff7c7361f9388b88e9d7", MacArm,
                "a8cd5fd5b48490ac1a27b11fe674dc8a1f428f44d7077280159f918288e59bff");
        }

        private static IEnumerable<TestCaseData> FormerCompatibleReleases()
        {
            yield return new TestCaseData("0.3.11", "db8aaeb16afd633e6fc2a880a7832ef8c376154f", LinuxX64,
                "4ff895f1c51be81ab5f3f39e992240a714697f080c4471364a07cf1230f27bf6");
            yield return new TestCaseData("0.3.11", "db8aaeb16afd633e6fc2a880a7832ef8c376154f", LinuxArm,
                "c21dc5dc083a638a3b0056a919c7dabe1ddc5bd0af93d27a7fcbdd139b1e1c5d");
            yield return new TestCaseData("0.3.11", "db8aaeb16afd633e6fc2a880a7832ef8c376154f", MacArm,
                "968bef2266c7cd67c60c3329ae81351ba38514d2937c55ff0d376a4e3ca9f5be");
            yield return new TestCaseData("0.3.12", "425c6301abfbf0e67cbdacd04d8c914a7b77ac67", LinuxX64,
                "ec3dfe275eb10543869e5ca0af5f5f33cf16f7865bd5e44df679e1fc55c20df2");
            yield return new TestCaseData("0.3.12", "425c6301abfbf0e67cbdacd04d8c914a7b77ac67", LinuxArm,
                "d341854852693b63e083ffad540161ac27f731d0d40f4993a986a77971e9f1b3");
            yield return new TestCaseData("0.3.12", "425c6301abfbf0e67cbdacd04d8c914a7b77ac67", MacArm,
                "90481a66e1c9a4aa9076de67ec1ca8b546c78777d9786871f489c98312b4dd24");
            yield return new TestCaseData("0.4.0", "3578e9083a058ab9c9a3cfb0b6be5e4d3201fc7f", LinuxX64,
                "76faac1de93a56575422ea13476084485cfd15e186574d6f4204a7cccf2921c6");
            yield return new TestCaseData("0.4.0", "3578e9083a058ab9c9a3cfb0b6be5e4d3201fc7f", LinuxArm,
                "fa8d9520cce84c29cffc6df486efc07c14710ec82922175f3cd0cc3731f8d804");
            yield return new TestCaseData("0.4.0", "3578e9083a058ab9c9a3cfb0b6be5e4d3201fc7f", MacArm,
                "66159b5a8a8f3b448c7de5bc34c73ae8533bba923260cd3f1d57212dac247201");
            yield return new TestCaseData("0.4.1", "cb24120fe6d9d03e2f3998fab8a2b292e231fc8b", LinuxX64,
                "cc8da32032922a58b1755459ab1047e36b91ec1f49abc4e358bfbe00d16faa71");
            yield return new TestCaseData("0.4.1", "cb24120fe6d9d03e2f3998fab8a2b292e231fc8b", LinuxArm,
                "e2ecaf0212fa6933ea40213faea60e4cc86ec2542e6fc65437e602604a54df49");
            yield return new TestCaseData("0.4.1", "cb24120fe6d9d03e2f3998fab8a2b292e231fc8b", MacArm,
                "393a16ccb2b9b1593432339938814add601ecd8bb4ba2bdc2f8e119318a8de0b");
            yield return new TestCaseData("0.4.2", "e120f4dd61c339763bb33b53105c9e182d679ea4", LinuxX64,
                "817944f0f5e8bc253095b3de1a83afa3eae1b92e7051a1e673f102be5ab2c2e2");
            yield return new TestCaseData("0.4.2", "e120f4dd61c339763bb33b53105c9e182d679ea4", LinuxArm,
                "cafc29934635b196031a3314eb421e68f3b85b45e60532ecf18adfd403454956");
            yield return new TestCaseData("0.4.2", "e120f4dd61c339763bb33b53105c9e182d679ea4", MacArm,
                "5a39f2aeff14694d706b2f895079d588990d70d3cdafe591d6251ca9389d2be4");
        }

        [TestCaseSource(nameof(FormerCompatibleReleases))]
        public void EarlierReleasesMustBeUpdatedBeforeServingRequests(string version, string source, string target, string hash)
        {
            var manifest = Manifest(version, PreviousUpstream, source, target, hash);
            Assert.That(AuthenticationHostRelease.IsCompatibleRelease(new JavaScriptSerializer().Serialize(manifest), hash), Is.False);
            var fake = new FakeTarget(manifest, target);
            var host = fake.Ssh();

            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                host.RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None)).Code,
                Is.EqualTo("backend_update_available"));
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
            Assert.That(FormTestDriver.Field<AuthenticationHostRelease.Archive>(host, "_automaticUpdate"), Is.Not.Null);
        }

        [TestCase("0.5.1", "341fe383bd4501493213fd56d5edfd237dfc8a4e", LinuxX64, "365d3a9038f0286bf79d4d7e8a9ba6848c0c99a5643ab2d5a9a89ed55ee8ffdc")]
        [TestCase("0.5.1", "341fe383bd4501493213fd56d5edfd237dfc8a4e", LinuxArm, "f437625e359338cfc7d0be0d8d1f1eb91ce8be3d08a2d865a50d396791bfb79f")]
        [TestCase("0.5.1", "341fe383bd4501493213fd56d5edfd237dfc8a4e", MacArm, "025d7c0f43a7da7f8438e56fba54e1278cd1b2e1a8ffdbcb3df8c922de00be38")]
        [TestCase("0.5.2", "277e283d5845d263a8d0767083020695073efccf", LinuxX64, "1544218a1d2760d3862f01bc467011529fe07ada0b9714204a1ccf861dc22673")]
        [TestCase("0.5.2", "277e283d5845d263a8d0767083020695073efccf", LinuxArm, "6947681a79f8d740947373455102ac08bd9f4083d907538620d88c239d64bb7e")]
        [TestCase("0.5.2", "277e283d5845d263a8d0767083020695073efccf", MacArm, "f0d0eb5e2956ce996a0a8e1b9c385476a67639d7e4c0bd603640775de638acb3")]
        [TestCase("0.5.3", "1733e1ab44db7d68d6155efec1513c4b28e107d0", LinuxX64, "7674159becfde9538d5e95579e80d0f4a987cd409d425dbb996729233759b871")]
        [TestCase("0.5.3", "1733e1ab44db7d68d6155efec1513c4b28e107d0", LinuxArm, "ee0e4144ebbdf0f9addd40e29c4bfe85a88a4164b8f2731569e42f5685442b71")]
        [TestCase("0.5.3", "1733e1ab44db7d68d6155efec1513c4b28e107d0", MacArm, "b6bb485a145c8a57f1f72cb5f9089e3feb6b7acc7a2b176ae1f92c3b89e21c58")]
        [TestCase("0.5.4", "287607317b7492770d7dce0c03489901bfe47d0c", LinuxX64, "34d3204b089a3a14720133b2e9b620ceff9128dd1f8318ca041924251dca701a")]
        [TestCase("0.5.4", "287607317b7492770d7dce0c03489901bfe47d0c", LinuxArm, "658e160a9a87293b867599651e30de14f1c5a9022c8c9544af060ed69bd31786")]
        [TestCase("0.5.4", "287607317b7492770d7dce0c03489901bfe47d0c", MacArm, "31627f73ccb132f946987ec48450fc6c3e779a8dd97686e7a20ac76380259852")]
        [TestCase("0.5.5", "07bfb43ab61b64d54f36baeedb8ad05914af2ade", LinuxX64, "1a432249262460ed3abc766a199087678a7d057c58ff392bd5f15ff9578e2ab2")]
        [TestCase("0.5.5", "07bfb43ab61b64d54f36baeedb8ad05914af2ade", LinuxArm, "239c9f5d486d5d3cc97932c183f631836a2db37768f95253dce46bbe882f9b0b")]
        [TestCase("0.5.5", "07bfb43ab61b64d54f36baeedb8ad05914af2ade", MacArm, "18ba219013b2198d90de5a2fc9730eec585dafc740df5e3412d0b934f068c6d9")]
        [TestCase("0.5.6", "179cb05ab63e6c8b49f258a95626a9243d34a11d", LinuxX64, "04632fc064a1b50e5820d23aa63b5fc5be1ddf4814357172d114341d5737d95c")]
        [TestCase("0.5.6", "179cb05ab63e6c8b49f258a95626a9243d34a11d", LinuxArm, "26fcdab19cd53e6a782679933d90ceae6e7e55dc346157611794e01ef10bc1e6")]
        [TestCase("0.5.6", "179cb05ab63e6c8b49f258a95626a9243d34a11d", MacArm, "50c31d4ec2c6e4011192dcfa4ff58c15b22cf96488194259810b22e84dc85512")]
        [TestCase("0.6.0", "b556726e76ba99932a1d1b2ae91b7f9a7b324610", LinuxX64, "d75bd6c7e0a0c65ef889469d775d34686ec6f2be84e0ecc4b6c8951371a99006")]
        [TestCase("0.6.0", "b556726e76ba99932a1d1b2ae91b7f9a7b324610", LinuxArm, "a56aed6290d77573beeecf6200fa0af903c9e9bdc408e9a1900a8824abf455ce")]
        [TestCase("0.6.0", "b556726e76ba99932a1d1b2ae91b7f9a7b324610", MacArm, "4be4f3885bb5b02d57932a47366edc0bb3569b2cfca6ab43af66195549babfb8")]
        // 0.5.1-0.5.4 shift the rollout without rebasing the paginated history index; 0.5.5 and 0.5.6 never shipped;
        // 0.6.0 lacks the guarded vault writes and sync-all that cloud synchronization requires.
        public void DroppedReleases051To060MustBeUpdated(string version, string source, string target, string hash)
        {
            var manifest = Manifest(version, CurrentUpstream, source, target, hash);
            Assert.That(AuthenticationHostRelease.IsCompatibleRelease(new JavaScriptSerializer().Serialize(manifest), hash), Is.False);
            var fake = new FakeTarget(manifest, target);
            var host = fake.Ssh();

            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                host.RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None)).Code,
                Is.EqualTo("backend_update_available"));
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
            Assert.That(FormTestDriver.Field<AuthenticationHostRelease.Archive>(host, "_automaticUpdate"), Is.Not.Null);
        }

        [TestCaseSource(nameof(CompatibleReleases))]
        public async Task CompatibleOfficialReleaseServesSshTargetsAndOffersAnUpdate(string version, string source, string target, string hash)
        {
            var fake = new FakeTarget(Manifest(version, CurrentUpstream, source, target, hash), target);
            var host = fake.Ssh();

            var status = await host.RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None);
            Assert.That(status["backendUpdateAvailable"], Is.True);
            Assert.That(FormTestDriver.Field<AuthenticationHostRelease.Archive>(host, "_automaticUpdate"), Is.Not.Null);
            Assert.That(status["hostVersion"], Is.EqualTo(version));
            var snapshot = await new AuthenticationCenterClient("SSH: test", host.RequestAsync).ReadAsync(CancellationToken.None);
            Assert.That(snapshot.BackendUpdateAvailable, Is.True);
            Assert.That(snapshot.HostVersion, Is.EqualTo(version));
        }

        [TestCaseSource(nameof(CompatibleReleases))]
        public void CompatibleOfficialReleaseIsAllowedToRunOnWsl(string version, string source, string target, string hash)
        {
            if (target == MacArm) Assert.Pass("WSL runs Linux builds only.");
            // The fake stops at directory preparation, before a real wsl.exe would be started.
            var fake = new FakeTarget(Manifest(version, CurrentUpstream, source, target, hash), target) { PrepareExitCode = 1 };

            var error = Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                fake.Wsl().RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None));
            Assert.That(error.Code, Is.EqualTo("invalid_data_dir"));
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package", "mycodex-auth-paths", "mycodex-auth-prepare" }));
        }

        [TestCase("wsl")]
        [TestCase("ssh")]
        public void CompatibleReleaseCanStillBeUpdated(string transport)
        {
            var release = CompatibleReleases().First().Arguments;
            var fake = new FakeTarget(Manifest((string)release[0], CurrentUpstream, (string)release[1], (string)release[2], (string)release[3]), (string)release[2]);

            var error = Assert.ThrowsAsync<AuthenticationCenterException>(() => fake.Update(transport));
            // The fake probe fails, so reaching it proves the update was not skipped as already current.
            Assert.That(error.Code, Is.EqualTo("invalid_codex_home"));
            Assert.That(fake.Operations.Last(), Is.EqualTo("mycodex-auth-probe"));
        }

        [TestCase("wsl", LinuxX64, "41268c119be7f83bab963d1cb29f6f54b512e11c3ec6baa7f67ec643f5d09fde")]
        [TestCase("ssh", LinuxArm, "cb649541cfd99f87cca323f3560b84b71de721d2c2439a38844f8f20c0a9419b")]
        [TestCase("ssh", MacArm, "c40cfc811c1223ec6d4109f7c2c70081872c182eb0c057b713b55264c10d2f7b")]
        public void Public050OffersThePinnedVaultBackendUpdate(string transport, string target, string hash)
        {
            var fake = new FakeTarget(Manifest("0.5.0", CurrentUpstream,
                "aeef9eae917bde217aba924bb592024a34299cd8", target, hash), target);

            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => fake.Request(transport)).Code,
                Is.EqualTo("backend_update_available"));
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => fake.Update(transport)).Code,
                Is.EqualTo("invalid_codex_home"));
            Assert.That(fake.Operations.Last(), Is.EqualTo("mycodex-auth-probe"));
        }

        [TestCase("wsl")]
        [TestCase("ssh")]
        public async Task AutomaticUpdateRechecksInstalledIdentityAfterDownload(string transport)
        {
            var wsl = transport == "wsl";
            var manifest = Manifest("0.6.0", CurrentUpstream, "b556726e76ba99932a1d1b2ae91b7f9a7b324610",
                wsl ? LinuxX64 : MacArm, wsl ? "d75bd6c7e0a0c65ef889469d775d34686ec6f2be84e0ecc4b6c8951371a99006" :
                    "4be4f3885bb5b02d57932a47366edc0bb3569b2cfca6ab43af66195549babfb8");
            var fake = new FakeTarget(manifest, wsl ? LinuxX64 : MacArm);
            UnixAuthenticationHost host = wsl ? (UnixAuthenticationHost)fake.Wsl() : fake.Ssh();
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                host.RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None)).Code,
                Is.EqualTo("backend_update_available"));
            Assert.That(host.UpdateRequired, Is.True);

            var archive = FormTestDriver.Field<AuthenticationHostRelease.Archive>(host, "_automaticUpdate");
            archive.BundledPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, Guid.NewGuid().ToString("N"));
            archive.Sha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
            try
            {
                File.WriteAllBytes(archive.BundledPath, Array.Empty<byte>());
                var install = await host.PrepareAutomaticUpdateAsync(CancellationToken.None);
                manifest["sourceDirty"] = true;
                Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(async () => await install()).Code,
                    Is.EqualTo("backend_update_unsafe"));
                Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package", "mycodex-auth-package" }));
            }
            finally { File.Delete(archive.BundledPath); }
        }

        [TestCase("hash")]
        [TestCase("revision")]
        [TestCase("dirty")]
        [TestCase("target")]
        public async Task UnknownOrModifiedHostCannotBeAutomaticallyExecuted(string changed)
        {
            var target = changed == "target" ? LinuxX64 : MacArm;
            var manifest = Manifest("0.6.0", CurrentUpstream,
                changed == "revision" ? SyntheticSource : "b556726e76ba99932a1d1b2ae91b7f9a7b324610", target,
                changed == "hash" ? new string('a', 64) : "4be4f3885bb5b02d57932a47366edc0bb3569b2cfca6ab43af66195549babfb8");
            if (changed == "dirty") manifest["sourceDirty"] = true;
            var fake = new FakeTarget(manifest, target);
            var host = fake.Ssh();
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() =>
                host.RequestAsync("status", new Dictionary<string, object>(), CancellationToken.None)).Code,
                Is.EqualTo("backend_update_available"));
            Assert.That(await host.PrepareAutomaticUpdateAsync(CancellationToken.None), Is.Null);
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
        }

        [TestCase("wsl", "hash")]
        [TestCase("wsl", "source")]
        [TestCase("wsl", "dirty")]
        [TestCase("wsl", "older")]
        [TestCase("wsl", "version")]
        [TestCase("wsl", "target")]
        [TestCase("ssh", "hash")]
        [TestCase("ssh", "source")]
        [TestCase("ssh", "dirty")]
        [TestCase("ssh", "older")]
        [TestCase("ssh", "version")]
        [TestCase("ssh", "target")]
        public void ClaimingACompatibleVersionNeverRunsAnUnknownBuild(string transport, string altered)
        {
            var release = CompatibleReleases().First().Arguments;
            var manifest = Manifest(altered == "older" ? "0.3.10" : (string)release[0],
                altered == "older" ? EarlierUpstream : CurrentUpstream,
                altered == "source" ? new string('e', 40) : (string)release[1], LinuxX64,
                altered == "hash" || altered == "older" ? new string('f', 64) : (string)release[3]);
            if (altered == "dirty") manifest["sourceDirty"] = true;
            if (altered == "version") manifest["hostVersion"] = "0.6.0";
            if (altered == "target") manifest["target"] = LinuxArm;
            var fake = new FakeTarget(manifest, (string)manifest["target"]);

            var error = Assert.ThrowsAsync<AuthenticationCenterException>(() => fake.Request(transport));
            Assert.That(error.Code, Is.EqualTo("backend_update_available"));
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
        }

        [TestCase("wsl", "0.6.3", 3, CurrentUpstream)]
        [TestCase("wsl", "0.10.0", 4, "cccccccccccccccccccccccccccccccccccccccc")]
        [TestCase("ssh", "0.6.3", 3, CurrentUpstream)]
        [TestCase("ssh", "0.10.0", 4, "cccccccccccccccccccccccccccccccccccccccc")]
        public void NewerBackendIsNeitherRunNorDowngraded(string transport, string version, int protocol, string upstream)
        {
            var manifest = Manifest(version, upstream, new string('e', 40), LinuxX64, new string('f', 64));
            manifest["protocolVersion"] = protocol;

            var reading = new FakeTarget(manifest, LinuxX64);
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => reading.Request(transport)).Code,
                Is.EqualTo("backend_newer_than_app"));
            Assert.That(reading.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));

            var updating = new FakeTarget(manifest, LinuxX64);
            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => updating.Update(transport)).Code,
                Is.EqualTo("backend_newer_than_app"));
            Assert.That(updating.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
        }

        [TestCase("wsl")]
        [TestCase("ssh")]
        public void UnreadableVersionCannotBeReplaced(string transport)
        {
            var fake = new FakeTarget(Manifest("0.5.0-beta", PreviousUpstream, new string('e', 40), LinuxX64, new string('f', 64)), LinuxX64);

            Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => fake.Update(transport)).Code,
                Is.EqualTo("backend_incompatible"));
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package" }));
        }

        [TestCase("wsl", false)]
        [TestCase("wsl", true)]
        [TestCase("ssh", false)]
        [TestCase("ssh", true)]
        public async Task UnusableBackendBlocksConnectionOnlyForAnUnfinishedMigration(string transport, bool pending)
        {
            var fake = new FakeTarget(Manifest("0.6.3", CurrentUpstream, new string('e', 40), LinuxX64, new string('f', 64)), LinuxX64)
            {
                JournalExitCode = pending ? 20 : 0
            };
            AuthenticationCenterClient client;
            if (transport == "wsl")
            {
                var host = fake.Wsl();
                client = new AuthenticationCenterClient("WSL: test", host.RequestAsync) { PendingMigrationCheck = host.HasPendingMigrationAsync };
            }
            else
            {
                var host = fake.Ssh();
                client = new AuthenticationCenterClient("SSH: test", host.RequestAsync) { PendingMigrationCheck = host.HasPendingMigrationAsync };
            }
            var coordinator = new SessionProviderMigrationCoordinator(() => client,
                (cwd, token) => throw new AssertionException("config read before connection"),
                repair => throw new AssertionException("maintenance called before connection"));

            if (pending)
            {
                Assert.That(Assert.ThrowsAsync<AuthenticationCenterException>(() => coordinator.RecoverBeforeConnectAsync()).Code,
                    Is.EqualTo("provider_recovery_required"));
            }
            else await coordinator.RecoverBeforeConnectAsync();
            Assert.That(fake.Operations, Is.EqualTo(new[] { "mycodex-auth-package", "mycodex-auth-journal" }));
        }

        [Test]
        public void PinnedReleaseIsNotListedAsAnEarlierCompatibleOne()
        {
            foreach (var archive in new[] { AuthenticationHostRelease.ForTarget("Linux", "x86_64"),
                AuthenticationHostRelease.ForTarget("Linux", "aarch64"), AuthenticationHostRelease.ForTarget("Darwin", "arm64") })
            {
                var text = new JavaScriptSerializer().Serialize(Manifest("0.6.2", CurrentUpstream,
                    AuthenticationHostRelease.SourceRevision, archive.Target, archive.ExecutableSha256));
                Assert.That(AuthenticationHostRelease.IsCompatibleRelease(text, archive.ExecutableSha256), Is.False);
            }
        }

        private static Dictionary<string, object> Manifest(string version, string upstream, string source, string target, string hash)
        {
            return new Dictionary<string, object>
            {
                { "schemaVersion", 1 }, { "executable", "mycodex-auth-host" }, { "hostVersion", version },
                { "protocolVersion", 3 }, { "upstreamRevision", upstream }, { "sourceRevision", source },
                { "sourceDirty", false }, { "target", target }, { "sha256", hash }
            };
        }

        private sealed class FakeTarget : IWslCommandExecutor, IRemoteSshCommandExecutor
        {
            private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer();
            private readonly Dictionary<string, object> _manifest;
            private readonly string _system;
            private readonly string _architecture;
            private bool _ssh;

            internal FakeTarget(Dictionary<string, object> manifest, string target)
            {
                _manifest = manifest;
                _system = target == MacArm ? "Darwin" : "Linux";
                _architecture = target == LinuxX64 ? "x86_64" : target == LinuxArm ? "aarch64" : "arm64";
            }

            internal List<string> Operations { get; } = new List<string>();
            internal int PrepareExitCode { get; set; }
            internal int JournalExitCode { get; set; }

            internal WslAuthenticationHost Wsl()
            {
                _ssh = false;
                return new WslAuthenticationHost(new WslAppServerConfigSnapshot { DistributionName = "Synthetic" }, this);
            }

            internal RemoteAuthenticationHost Ssh()
            {
                _ssh = true;
                return new RemoteAuthenticationHost(new RemoteMacSshConfigSnapshot { HostName = "synthetic.invalid" }, this);
            }

            internal Task Request(string transport)
            {
                var parameters = new Dictionary<string, object>();
                return transport == "wsl"
                    ? Wsl().RequestAsync("status", parameters, CancellationToken.None)
                    : (Task)Ssh().RequestAsync("status", parameters, CancellationToken.None);
            }

            internal Task Update(string transport)
            {
                return transport == "wsl" ? Wsl().UpdateAsync(CancellationToken.None) : Ssh().UpdateAsync(CancellationToken.None);
            }

            private KeyValuePair<int, string> Run(string operation, string input)
            {
                Operations.Add(operation);
                switch (operation)
                {
                    case "mycodex-auth-package":
                        return Result(0, (_ssh ? _system + "\n" : string.Empty) + _architecture + "\n" + _manifest["sha256"] + "\n" + _serializer.Serialize(_manifest));
                    case "mycodex-auth-paths":
                        return Result(0, "{\"codexHome\":\"/h/.codex\",\"dataDir\":\"/h/data\",\"executablePath\":\"/h/host\"}");
                    case "mycodex-auth-prepare":
                        return Result(PrepareExitCode, string.Empty);
                    case "mycodex-auth-journal":
                        return Result(JournalExitCode, string.Empty);
                    case "mycodex-auth-probe":
                        return Result(19, string.Empty);
                    case "mycodex-auth-start":
                        return Result(0, _serializer.Serialize(new Dictionary<string, object>(_manifest) { { "event", "ready" } }));
                    case "mycodex-auth-rpc":
                        var request = (IDictionary<string, object>)_serializer.DeserializeObject(input);
                        var response = new Dictionary<string, object>(_manifest)
                        {
                            { "route", new Dictionary<string, object>() }, { "providers", new object[0] }
                        };
                        return Result(0, _serializer.Serialize(new Dictionary<string, object>
                        {
                            { "jsonrpc", "2.0" }, { "id", request["id"] }, { "result", response }
                        }));
                    default:
                        throw new AssertionException("Unexpected operation: " + operation);
                }
            }

            private static KeyValuePair<int, string> Result(int exitCode, string output)
            {
                return new KeyValuePair<int, string>(exitCode, output);
            }

            public Task<WslCommandExecutionResult> ExecuteWithInputAsync(WslAppServerConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, CancellationToken cancellationToken, string standardInput, params string[] arguments)
            {
                var result = Run(operationName, standardInput);
                return Task.FromResult(new WslCommandExecutionResult { ExitCode = result.Key, StandardOutput = result.Value, StandardError = string.Empty });
            }

            public Task<WslCommandExecutionResult> ExecuteAsync(WslAppServerConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, params string[] arguments)
            {
                return ExecuteWithInputAsync(config, script, operationName, timeoutMilliseconds, CancellationToken.None, null, arguments);
            }

            public Task<WslCommandExecutionResult> ExecuteAsync(WslAppServerConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, CancellationToken cancellationToken, params string[] arguments)
            {
                return ExecuteWithInputAsync(config, script, operationName, timeoutMilliseconds, cancellationToken, null, arguments);
            }

            public Task<RemoteSshCommandExecutionResult> ExecuteWithInputAsync(RemoteMacSshConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, CancellationToken cancellationToken, string standardInput, params string[] arguments)
            {
                var result = Run(operationName, standardInput);
                return Task.FromResult(new RemoteSshCommandExecutionResult { ExitCode = result.Key, StandardOutput = result.Value, StandardError = string.Empty });
            }

            public Task<RemoteSshCommandExecutionResult> ExecuteAsync(RemoteMacSshConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, params string[] arguments)
            {
                return ExecuteWithInputAsync(config, script, operationName, timeoutMilliseconds, CancellationToken.None, null, arguments);
            }

            public Task<RemoteSshCommandExecutionResult> ExecuteAsync(RemoteMacSshConfigSnapshot config, string script,
                string operationName, int timeoutMilliseconds, CancellationToken cancellationToken, params string[] arguments)
            {
                return ExecuteWithInputAsync(config, script, operationName, timeoutMilliseconds, cancellationToken, null, arguments);
            }
        }
    }
}
