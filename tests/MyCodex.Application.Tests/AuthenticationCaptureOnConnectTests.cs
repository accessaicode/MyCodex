using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.WinForms.Forms;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    [SetUICulture("en-US")]
    public sealed class AuthenticationCaptureOnConnectTests
    {
        [Test]
        public async Task AutomaticUpdateWaitsForSendAndSignalsCompletionAfterReleasingTransition()
        {
            var update = new AuthenticationBackendUpdate();
            using (var cancel = new CancellationTokenSource())
            using (update.BeginSend())
            {
                var waiting = update.RunWhenIdleAsync(() => true, () => true, () => true,
                    () => throw new AssertionException("Took the lease while preparing a send"),
                    () => Task.CompletedTask, cancel.Token);
                cancel.Cancel();
                try { await waiting; Assert.Fail("Expected cancellation"); }
                catch (OperationCanceledException) { }
            }

            var released = false;
            var installing = new TaskCompletionSource<bool>();
            var running = update.RunWhenIdleAsync(() => true, () => true, () => true,
                () => new DisposableAction(() => released = true), () => installing.Task, CancellationToken.None);
            var completion = update.Completion;
            Assert.That(completion.IsCompleted, Is.False);
            installing.SetResult(true);
            await completion;
            Assert.That(released, Is.True);
            Assert.That(await running, Is.True);
        }

        [TestCase("Windows")]
        [TestCase("WSL: test")]
        [TestCase("SSH: Mac")]
        [TestCase("SSH: Linux")]
        public async Task ReadyTargetCapturesOnceThroughItsExistingClient(string target)
        {
            var methods = new List<string>();
            var client = new AuthenticationCenterClient(target, (method, values, token) =>
            {
                methods.Add(method);
                return Task.FromResult<IDictionary<string, object>>(method == "status"
                    ? new Dictionary<string, object> { { "protocolVersion", 3 }, { "route", new Dictionary<string, object>() } }
                    : new Dictionary<string, object> { { "providers", new object[0] } });
            });
            await AuthenticationCaptureOnConnect.RunAsync(client, () => true,
                text => Assert.Fail("Successful capture must be silent"), CancellationToken.None);
            Assert.That(methods, Is.EqualTo(new[] { "status", "gui/provider/list" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task SlowOrMissingBackendDoesNotBlockConnectionAndLateErrorStaysOnItsTarget(bool stillCurrent)
        {
            var response = new TaskCompletionSource<IDictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var client = new AuthenticationCenterClient("target", (method, values, token) =>
            {
                entered.TrySetResult(true);
                return response.Task;
            });
            var status = new List<string>();
            var capture = AuthenticationCaptureOnConnect.RunAsync(client, () => stillCurrent, status.Add, CancellationToken.None);
            await entered.Task;
            Assert.That(capture.IsCompleted, Is.False);
            response.SetException(new AuthenticationCenterException("backend_not_found"));
            await capture;
            Assert.That(status.Count, Is.EqualTo(stillCurrent ? 1 : 0));
            if (stillCurrent) Assert.That(status[0], Does.Not.Contain("backend_not_found"));
        }

        [Test]
        public async Task CompatibleOlderBackendMentionsTheOptionalUpdate()
        {
            var client = new AuthenticationCenterClient("SSH: Linux", (method, values, token) =>
                Task.FromResult<IDictionary<string, object>>(method == "status"
                    ? new Dictionary<string, object> { { "protocolVersion", 3 }, { "route", new Dictionary<string, object>() }, { "backendUpdateAvailable", true } }
                    : new Dictionary<string, object> { { "providers", new object[0] } }));
            var shown = new List<string>();
            await AuthenticationCaptureOnConnect.RunAsync(client, () => true, shown.Add, CancellationToken.None);
            Assert.That(shown, Is.EqualTo(new[] { AuthenticationCenterUiText.BackendUpdateNote() }));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task UpdateOnceThenReadFreshState(bool alreadyChecked, bool optional)
        {
            var checks = 0;
            var updates = 0;
            var client = new AuthenticationCenterClient("SSH: Mac", (method, values, token) =>
            {
                if (method == "status")
                {
                    checks++;
                    if (!optional && updates == 0) throw new AuthenticationCenterException("backend_update_available");
                    return Task.FromResult<IDictionary<string, object>>(new Dictionary<string, object>
                    {
                        { "protocolVersion", 3 }, { "route", new Dictionary<string, object>() },
                        { "backendUpdateAvailable", updates == 0 }
                    });
                }
                return Task.FromResult<IDictionary<string, object>>(new Dictionary<string, object> { { "providers", new object[0] } });
            });
            var shown = new List<string>();
            await AuthenticationCaptureOnConnect.RunAsync(client, () => true, shown.Add, CancellationToken.None,
                () => Task.FromResult(++updates == 1), alreadyChecked);
            Assert.That(updates, Is.EqualTo(1));
            Assert.That(checks, Is.EqualTo(alreadyChecked ? 1 : 2));
            Assert.That(shown, Is.Empty);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task OnlyCurrentTargetCanAttemptUpdateAndManualFallbackRemainsAvailable(bool current)
        {
            var attempts = 0;
            var client = new AuthenticationCenterClient("WSL: test", (method, values, token) =>
                throw new AssertionException("No redundant status probe"));
            var shown = new List<string>();
            await AuthenticationCaptureOnConnect.RunAsync(client, () => current, shown.Add, CancellationToken.None,
                () => { attempts++; return Task.FromResult(false); }, true);
            Assert.That(attempts, Is.EqualTo(current ? 1 : 0));
            Assert.That(shown.Count, Is.EqualTo(current ? 1 : 0));
            if (current) Assert.That(shown[0], Does.Contain("Update backend"));
        }

        [Test]
        public async Task CancellationDoesNotPublishOrSendCapture()
        {
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                var client = new AuthenticationCenterClient("target", (method, values, token) =>
                    throw new AssertionException("No request expected"));
                await AuthenticationCaptureOnConnect.RunAsync(client, () => true,
                    text => Assert.Fail("No status expected"), cancellation.Token);
            }
        }
    }
}
