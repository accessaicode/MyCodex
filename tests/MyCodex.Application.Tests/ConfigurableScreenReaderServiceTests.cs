using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.Tts;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class ConfigurableScreenReaderServiceTests
    {
        [TestCase(null, "MyCodex")]
        [TestCase(" Shared replies ", "Shared replies")]
        public void TargetChannels_ShareConfiguredNameAndReleaseWithoutStoppingSharedSpeech(string name, string expected)
        {
            var firstTransport = new RecordingChannelTransport();
            var secondTransport = new RecordingChannelTransport();
            var config = new AppConfigSnapshot
            { ScreenReaderProvider = ScreenReaderProviderKind.BaoYiWebApi, ScreenReaderIndependentChannelName = name };
            var first = new ConfigurableScreenReaderService(
                new BaoYiWebApiScreenReaderService(firstTransport), new UnavailableScreenReaderService(),
                new UnavailableScreenReaderService(), config);
            var second = new ConfigurableScreenReaderService(
                new BaoYiWebApiScreenReaderService(secondTransport), new UnavailableScreenReaderService(),
                new UnavailableScreenReaderService(), config);
            try
            {
                Assert.That(first.Speak("A", true, false, true), Is.True);
                Assert.That(second.Speak("B", true, false, true), Is.True);
                Assert.That(first.StopOwnedOutput(), Is.True);
                Assert.That(firstTransport.LastChannel, Is.EqualTo(expected));
                Assert.That(firstTransport.StopCount, Is.Zero);
                DrainOperations(second);
                Assert.That(secondTransport.LastChannel, Is.EqualTo(expected));
                Assert.That(secondTransport.StopCount, Is.Zero);
                first.Dispose();
                DrainOperations(first);
                Assert.That(firstTransport.StopCount, Is.Zero);
                Assert.That(second.Speak("B still reads", true, false, true), Is.True);
                DrainOperations(second);
                Assert.That(secondTransport.SpeakCount, Is.EqualTo(2));
            }
            finally
            {
                first.Dispose();
                second.Dispose();
                DrainOperations(first);
                DrainOperations(second);
            }
        }

        [Test]
        public void ChannelRenameAndExplicitStop_UseTheUserSelectedChannelWithoutAutomaticSuffixes()
        {
            var transport = new RecordingChannelTransport();
            var config = new AppConfigSnapshot
            { ScreenReaderProvider = ScreenReaderProviderKind.BaoYiWebApi, ScreenReaderIndependentChannelName = "Shared replies" };
            using (var service = new ConfigurableScreenReaderService(
                new BaoYiWebApiScreenReaderService(transport), new UnavailableScreenReaderService(),
                new UnavailableScreenReaderService(), config))
            {
                Assert.That(service.Speak("shared", true, false, true), Is.True);
                DrainOperations(service);
                Assert.That(transport.LastChannel, Is.EqualTo("Shared replies"));
                config.ScreenReaderIndependentChannelName = "My chosen channel";
                service.ApplyConfig(config);
                Assert.That(service.Speak("custom", true, false, true), Is.True);
                DrainOperations(service);
                Assert.That(transport.LastChannel, Is.EqualTo("My chosen channel"));
                Assert.That(service.Stop(true), Is.True);
                DrainOperations(service);
                Assert.That(transport.LastChannel, Is.EqualTo("My chosen channel"));
                Assert.That(transport.StopCount, Is.EqualTo(1));
                service.Dispose();
                Assert.That(transport.StopCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void TargetCleanup_DoesNotStopNvdaGlobalOutputOrStartUnusedProvider()
        {
            var nvda = new RecordingScreenReaderService();
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Nvda,
                nvdaService: nvda))
            {
                service.Stop(true);
                Assert.That(nvda.StopCount, Is.Zero);
                Assert.That(service.Speak("reply", true, false, true), Is.True);
                Assert.That(service.StopOwnedOutput(), Is.True);
                Assert.That(nvda.StopCount, Is.Zero);
                service.Dispose();
                DrainOperations(service);
                Assert.That(nvda.StopCount, Is.Zero);
            }
        }

        [Test]
        public void TargetCleanup_DoesNotStopNativeReaderMainChannel()
        {
            var transport = new RecordingChannelTransport();
            using (var service = new ConfigurableScreenReaderService(
                new BaoYiWebApiScreenReaderService(transport), new UnavailableScreenReaderService(),
                new UnavailableScreenReaderService(), new AppConfigSnapshot
                {
                    ScreenReaderProvider = ScreenReaderProviderKind.BaoYiWebApi,
                    ManualBrowseUseReaderMainChannel = true
                }))
            {
                Assert.That(service.Speak("manual", false, false, true), Is.True);
                DrainOperations(service);
                Assert.That(transport.LastChannel, Is.Null);
                service.ApplyConfig(new AppConfigSnapshot
                {
                    ScreenReaderProvider = ScreenReaderProviderKind.BaoYiWebApi,
                    ManualBrowseUseReaderMainChannel = true,
                    EnableAutomaticChatReading = false
                });
                Assert.That(service.Speak("manual remains available", false, false, true), Is.True);
                service.StopOwnedOutput();
                Assert.That(transport.StopCount, Is.Zero);
            }
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(5)]
        public void Speak_ExplicitBaoYiUsesOnlyWebApiEvenWhenItFails(int provider)
        {
            var baoYi = new RecordingScreenReaderService { SpeakSucceeds = false };
            var other = new RecordingScreenReaderService();
            using (var service = CreateService(other, (ScreenReaderProviderKind)provider, baoYi, other))
            {
                service.Speak("explicit BaoYi", true, false, true);
                DrainOperations(service);
                Assert.That(baoYi.SpeakCount, Is.EqualTo(1));
                Assert.That(other.SpeakCount, Is.Zero);
            }
        }

        [Test]
        public void AutomaticReading_TriesBaoYiWebApiThenZdsrThenNvda()
        {
            var baoYi = new RecordingScreenReaderService();
            var zdsr = new RecordingScreenReaderService();
            var nvda = new RecordingScreenReaderService();
            using (var service = CreateService(zdsr, ScreenReaderProviderKind.Auto, baoYi, nvda))
            {
                service.Speak("first", true, false, true);
                DrainOperations(service);
                baoYi.Running = false;
                service.Speak("second", true, false, true);
                DrainOperations(service);
                zdsr.Running = false;
                service.Speak("third", true, false, true);
                DrainOperations(service);
                Assert.That(baoYi.LastSpokenText, Is.EqualTo("first"));
                Assert.That(zdsr.LastSpokenText, Is.EqualTo("second"));
                Assert.That(nvda.LastSpokenText, Is.EqualTo("third"));
            }
        }

        [Test]
        public void MapUseSlave_TreatsZdsrAsMultiChannelProvider()
        {
            var method = typeof(ConfigurableScreenReaderService).GetMethod(
                "IsMultiChannelScreenReaderService",
                BindingFlags.Static | BindingFlags.NonPublic);

            Assert.That(method, Is.Not.Null);

            var result = (bool)method.Invoke(
                null,
                new object[] { typeof(MyCodex.Infrastructure.Zdsr.ZdsrScreenReaderService) });

            Assert.That(result, Is.True);
        }

        [Test]
        public void Constructor_ConfigLoadFailureDefersRecoveryToMainForm()
        {
            Assert.DoesNotThrow(() =>
            {
                using (new ConfigurableScreenReaderService(new ThrowingAppConfigStore()))
                {
                }
            });
        }

        [TestCase(ScreenReaderProviderKind.Auto)]
        [TestCase(ScreenReaderProviderKind.BaoYiWebApi)]
        public void Speak_ReturnsBeforeUnderlyingProviderCompletes(ScreenReaderProviderKind provider)
        {
            var reader = new BlockingScreenReaderService();
            using (var service = provider == ScreenReaderProviderKind.BaoYiWebApi
                ? CreateService(new UnavailableScreenReaderService(), provider, reader)
                : CreateService(reader, provider))
            {
                var stopwatch = Stopwatch.StartNew();

                var result = service.Speak("hello", true, false, true);

                stopwatch.Stop();
                reader.Release.Set();
                Assert.That(result, Is.True);
                Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(250));
                Assert.That(reader.SpeakStarted.WaitOne(1000), Is.True);
            }
        }

        [TestCase(ScreenReaderProviderKind.Zdsr)]
        [TestCase(ScreenReaderProviderKind.BaoYiWebApi)]
        public void EnsureInitialized_ReturnsBeforeUnderlyingProviderCompletes(ScreenReaderProviderKind provider)
        {
            var reader = new BlockingScreenReaderService();
            using (var service = provider == ScreenReaderProviderKind.BaoYiWebApi
                ? CreateService(new UnavailableScreenReaderService(), provider, reader)
                : CreateService(reader, provider))
            {
                var stopwatch = Stopwatch.StartNew();

                var result = service.EnsureInitialized();

                stopwatch.Stop();
                reader.Release.Set();
                Assert.That(result, Is.True);
                Assert.That(stopwatch.ElapsedMilliseconds, Is.LessThan(250));
                Assert.That(reader.InitializeStarted.WaitOne(1000), Is.True);
            }
        }

        [Test]
        public void Speak_WithAutoProvider_ReusesLastSuccessfulProviderForLaterSpeech()
        {
            var baoYiWebApi = new SlowUnavailableScreenReaderService();
            var zdsr = new RecordingScreenReaderService();
            using (var service = CreateService(
                zdsr,
                ScreenReaderProviderKind.Auto,
                baoYiWebApiService: baoYiWebApi))
            {
                Assert.That(service.Speak("first", true, false, true), Is.True);
                Assert.That(zdsr.FirstSpeakStarted.WaitOne(2000), Is.True);
                Assert.That(baoYiWebApi.EnsureInitializedCalls, Is.EqualTo(1));

                Assert.That(service.Speak("second", true, false, true), Is.True);

                Assert.That(zdsr.SecondSpeakStarted.WaitOne(400), Is.True);
                Assert.That(baoYiWebApi.EnsureInitializedCalls, Is.EqualTo(1));
            }
        }

        [TestCase(ScreenReaderProviderKind.Nvda)]
        [TestCase(ScreenReaderProviderKind.Zdsr)]
        public void Speak_AfterBaoYiExits_SwitchesToRunningReader(ScreenReaderProviderKind nextProvider)
        {
            var baoYi = new RecordingScreenReaderService();
            var next = new RecordingScreenReaderService { Running = false };
            using (var service = CreateService(
                nextProvider == ScreenReaderProviderKind.Zdsr ? next : new UnavailableScreenReaderService(),
                ScreenReaderProviderKind.Auto,
                baoYiWebApiService: baoYi,
                nvdaService: nextProvider == ScreenReaderProviderKind.Nvda ? next : null))
            {
                Assert.That(service.Speak("before switch", true, false, true), Is.True);
                DrainOperations(service);
                Assert.That(baoYi.SpeakCount, Is.EqualTo(1));

                baoYi.Running = false;
                next.Running = true;
                Assert.That(service.EnsureInitialized(), Is.True);
                Assert.That(service.Stop(true), Is.True);
                Assert.That(service.Speak("after switch", true, false, true), Is.True);
                DrainOperations(service);

                Assert.That(next.SpeakCount, Is.EqualTo(1), "The first message after switching must reach the running reader.");
                Assert.That(baoYi.SpeakCount, Is.EqualTo(1), "An available API is not evidence that its reader is still running.");
            }
        }

        [Test]
        public void Speak_WithBaoYiWebApi_HandlesIdleExitAndRestartWithoutRecreatingService()
        {
            var transport = new SwitchingBaoYiTransport();
            var nvda = new RecordingScreenReaderService { Running = false };
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Auto,
                baoYiWebApiService: new BaoYiWebApiScreenReaderService(transport), nvdaService: nvda))
            {
                service.Speak("idle baoyi", true, false, true);
                DrainOperations(service);
                Assert.That(transport.SpeakCount, Is.EqualTo(1));

                transport.Online = false;
                nvda.Running = true;
                service.EnsureInitialized();
                service.Stop(true);
                service.Speak("nvda", true, false, true);
                DrainOperations(service);
                Assert.That(nvda.SpeakCount, Is.EqualTo(1));

                nvda.Running = false;
                transport.Online = true;
                service.Speak("baoyi restarted", true, false, true);
                DrainOperations(service);
                Assert.That(transport.SpeakCount, Is.EqualTo(2));
            }
        }

        [Test]
        public void Speak_WithExplicitProvider_DoesNotFallBackToAnotherReader()
        {
            var baoYi = new RecordingScreenReaderService();
            var nvda = new RecordingScreenReaderService { SpeakSucceeds = false };
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Nvda,
                baoYiWebApiService: baoYi, nvdaService: nvda))
            {
                Assert.That(service.Speak("explicit nvda", true, false, true), Is.False);
                Assert.That(nvda.SpeakCount, Is.EqualTo(1));
                Assert.That(baoYi.SpeakCount, Is.Zero);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Speak_WhenCachedReaderFails_RetriesSameMessageOnNextReader(bool throws)
        {
            var baoYi = new RecordingScreenReaderService();
            var nvda = new RecordingScreenReaderService();
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Auto,
                baoYiWebApiService: baoYi, nvdaService: nvda))
            {
                service.Speak("first", true, false, true);
                DrainOperations(service);
                baoYi.SpeakSucceeds = false;
                baoYi.ThrowOnSpeak = throws;
                service.Speak("switch during dispatch", true, false, true);
                DrainOperations(service);
                Assert.That(nvda.SpeakCount, Is.EqualTo(1));
                Assert.That(nvda.LastSpokenText, Is.EqualTo("switch during dispatch"));
                Assert.That(service.LastError, Is.Null);
            }
        }

        [Test]
        public void Speak_WhenNoReaderIsRunning_DoesNotDispatchAndDetectsLaterStartup()
        {
            var baoYi = new RecordingScreenReaderService { Running = false };
            var nvda = new RecordingScreenReaderService { Running = false };
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Auto,
                baoYiWebApiService: baoYi, nvdaService: nvda))
            {
                service.EnsureInitialized();
                service.Stop(true);
                service.Speak("no reader", true, false, true);
                DrainOperations(service);
                Assert.That(baoYi.SpeakCount, Is.Zero);
                Assert.That(nvda.SpeakCount, Is.Zero);
                Assert.That(service.LastError, Is.Not.Null.And.Not.Empty);

                nvda.Running = true;
                service.Speak("reader started", true, false, true);
                DrainOperations(service);
                Assert.That(nvda.SpeakCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void Speak_AfterNvdaExits_CanSwitchToPreviouslyUnavailableBaoYiAndBack()
        {
            var baoYi = new RecordingScreenReaderService { Running = false };
            var nvda = new RecordingScreenReaderService();
            using (var service = CreateService(new UnavailableScreenReaderService(), ScreenReaderProviderKind.Auto,
                baoYiWebApiService: baoYi, nvdaService: nvda))
            {
                service.Speak("nvda", true, false, true);
                DrainOperations(service);
                nvda.Running = false;
                baoYi.Running = true;
                service.Speak("baoyi", true, false, true);
                DrainOperations(service);
                Assert.That(baoYi.SpeakCount, Is.EqualTo(1));

                baoYi.Running = false;
                nvda.Running = true;
                service.Speak("nvda again", true, false, true);
                DrainOperations(service);
                Assert.That(nvda.SpeakCount, Is.EqualTo(2));
            }
        }

        [Test]
        public async System.Threading.Tasks.Task NavigationWaitsForRealSpeechAndSwitchesOnlyOnFailure()
        {
            var baoYi = new RecordingScreenReaderService();
            var zdsr = new RecordingScreenReaderService();
            var nvda = new RecordingScreenReaderService();
            using (var service = CreateService(zdsr, ScreenReaderProviderKind.Nvda, baoYi, nvda))
            {
                Assert.That(await service.SpeakNavigationAsync("1", default), Is.True);
                Assert.That(baoYi.LastSpokenText, Is.EqualTo("1"));
                baoYi.ThrowOnSpeak = true;
                Assert.That(await service.SpeakNavigationAsync("2", default), Is.True);
                Assert.That(zdsr.LastSpokenText, Is.EqualTo("2"));
                baoYi.ThrowOnSpeak = false;
                Assert.That(await service.SpeakNavigationAsync("3", default), Is.True);
                Assert.That(zdsr.LastSpokenText, Is.EqualTo("3"));
                Assert.That(nvda.SpeakCount, Is.Zero);
                baoYi.Running = false;
                zdsr.SpeakSucceeds = false;
                Assert.That(await service.SpeakNavigationAsync("4", default), Is.True);
                Assert.That(nvda.LastSpokenText, Is.EqualTo("4"));
                nvda.Running = false;
                Assert.That(await service.SpeakNavigationAsync("5", default), Is.False);
                nvda.Running = true;
                Assert.That(await service.SpeakNavigationAsync("stale", new CancellationToken(true)), Is.False);
                Assert.That(nvda.SpeakCount, Is.EqualTo(1));
            }
        }

        private static void DrainOperations(ConfigurableScreenReaderService service)
        {
            var field = typeof(ConfigurableScreenReaderService).GetField("_operationQueueTail", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(((System.Threading.Tasks.Task)field.GetValue(service)).Wait(5000), Is.True);
        }

        private static ConfigurableScreenReaderService CreateService(
            IScreenReaderService zdsrService,
            ScreenReaderProviderKind provider,
            IScreenReaderService baoYiWebApiService = null,
            IScreenReaderService nvdaService = null)
        {
            return new ConfigurableScreenReaderService(
                baoYiWebApiService ?? new UnavailableScreenReaderService(),
                zdsrService,
                nvdaService ?? new UnavailableScreenReaderService(),
                new AppConfigSnapshot { ScreenReaderProvider = provider });
        }

        private sealed class SwitchingBaoYiTransport : IBaoYiWebApiScreenReaderTransport
        {
            public bool Online { get; set; } = true;

            public int SpeakCount { get; private set; }

            public string Send(string requestJson, TimeSpan timeout)
            {
                if (!Online)
                {
                    throw new TimeoutException("reader exited");
                }

                var payload = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string, object>>(requestJson);
                if (Equals(payload["action"], "speech.speak"))
                {
                    SpeakCount++;
                }

                return @"{""error"":""OK"",""status"":0}";
            }

            public void Dispose()
            {
            }
        }

        private sealed class BlockingScreenReaderService : IScreenReaderService
        {
            public ManualResetEvent InitializeStarted { get; } = new ManualResetEvent(false);

            public ManualResetEvent SpeakStarted { get; } = new ManualResetEvent(false);

            // The provider stays busy until the test has measured the caller; the timeout only bounds a failing test.
            public ManualResetEvent Release { get; } = new ManualResetEvent(false);

            public bool IsAvailable
            {
                get { return true; }
            }

            public bool IsInitialized
            {
                get { return false; }
            }

            public string LastError
            {
                get { return null; }
            }

            public bool EnsureInitialized()
            {
                InitializeStarted.Set();
                Release.WaitOne(750);
                return true;
            }

            public bool IsReaderRunning()
            {
                return true;
            }

            public int GetReaderState()
            {
                return 4;
            }

            public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
            {
                SpeakStarted.Set();
                Release.WaitOne(750);
                return true;
            }

            public bool Stop(bool useSlave)
            {
                return true;
            }

            public void Dispose()
            {
            }
        }

        private sealed class ThrowingAppConfigStore : IAppConfigStore
        {
            public AppConfigSnapshot Load()
            {
                throw new System.IO.IOException("config unavailable");
            }

            public void Save(AppConfigSnapshot snapshot)
            {
                throw new System.NotSupportedException();
            }
        }

        private sealed class RecordingScreenReaderService : IScreenReaderService
        {
            private int _speakCalls;

            public bool Running { get; set; } = true;

            public bool SpeakSucceeds { get; set; } = true;

            public bool ThrowOnSpeak { get; set; }

            public string LastSpokenText { get; private set; }

            public int StopCount { get; private set; }

            public ManualResetEvent FirstSpeakStarted { get; } = new ManualResetEvent(false);

            public ManualResetEvent SecondSpeakStarted { get; } = new ManualResetEvent(false);

            public int SpeakCount
            {
                get { return _speakCalls; }
            }

            public bool IsAvailable
            {
                get { return true; }
            }

            public bool IsInitialized
            {
                get { return true; }
            }

            public string LastError
            {
                get { return null; }
            }

            public bool EnsureInitialized()
            {
                return true;
            }

            public bool IsReaderRunning()
            {
                return Running;
            }

            public int GetReaderState()
            {
                return 4;
            }

            public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
            {
                if (ThrowOnSpeak)
                {
                    throw new InvalidOperationException("reader disconnected during speech");
                }

                LastSpokenText = text;
                var callNumber = Interlocked.Increment(ref _speakCalls);
                if (callNumber == 1)
                {
                    FirstSpeakStarted.Set();
                }
                else if (callNumber == 2)
                {
                    SecondSpeakStarted.Set();
                }

                return SpeakSucceeds;
            }

            public bool WaitForSpeakCount(int expectedCount, int timeoutMilliseconds)
            {
                var stopwatch = Stopwatch.StartNew();
                while (stopwatch.ElapsedMilliseconds < timeoutMilliseconds)
                {
                    if (SpeakCount >= expectedCount)
                    {
                        return true;
                    }

                    Thread.Sleep(10);
                }

                return SpeakCount >= expectedCount;
            }

            public bool Stop(bool useSlave)
            {
                StopCount++;
                return true;
            }

            public void Dispose()
            {
            }
        }

        private sealed class RecordingChannelTransport : IBaoYiWebApiScreenReaderTransport
        {
            public string LastChannel { get; private set; }
            public int StopCount { get; private set; }
            public int SpeakCount { get; private set; }

            public string Send(string requestJson, TimeSpan timeout)
            {
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var request = serializer.Deserialize<Dictionary<string, object>>(requestJson);
                var action = (string)request["action"];
                object name;
                LastChannel = request.TryGetValue("slave_name", out name) ? (string)name : null;
                if (action == "speech.speak")
                {
                    SpeakCount++;
                }
                if (action == "speech.stop")
                {
                    StopCount++;
                }
                return serializer.Serialize(new Dictionary<string, object>
                {
                    { "action", action }, { "error", "OK" }, { "status", 0 }
                });
            }

            public void Dispose() { }
        }

        private sealed class SlowUnavailableScreenReaderService : IScreenReaderService
        {
            private int _ensureInitializedCalls;

            public int EnsureInitializedCalls
            {
                get { return _ensureInitializedCalls; }
            }

            public bool IsAvailable
            {
                get { return true; }
            }

            public bool IsInitialized
            {
                get { return false; }
            }

            public string LastError
            {
                get { return null; }
            }

            public bool EnsureInitialized()
            {
                Interlocked.Increment(ref _ensureInitializedCalls);
                Thread.Sleep(1000);
                return false;
            }

            public bool IsReaderRunning()
            {
                return false;
            }

            public int GetReaderState()
            {
                return 0;
            }

            public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
            {
                return false;
            }

            public bool Stop(bool useSlave)
            {
                return false;
            }

            public void Dispose()
            {
            }
        }

        private sealed class UnavailableScreenReaderService : IScreenReaderService
        {
            public bool IsAvailable
            {
                get { return false; }
            }

            public bool IsInitialized
            {
                get { return false; }
            }

            public string LastError
            {
                get { return null; }
            }

            public bool EnsureInitialized()
            {
                return false;
            }

            public bool IsReaderRunning()
            {
                return false;
            }

            public int GetReaderState()
            {
                return 0;
            }

            public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
            {
                return false;
            }

            public bool Stop(bool useSlave)
            {
                return false;
            }

            public void Dispose()
            {
            }
        }
    }
}
