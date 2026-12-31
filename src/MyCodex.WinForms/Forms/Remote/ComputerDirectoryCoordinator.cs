using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    internal sealed class ComputerDirectoryCoordinator : IDisposable
    {
        private readonly OfficialCloudClient _cloud;
        private readonly TargetCatalogStore _catalog;
        private readonly TargetWindowLauncher _launcher;
        private readonly Form _owner;
        private readonly Action<string> _report;
        private readonly Func<OfficialCloudClient.Grant, DialogResult> _confirm;
        private readonly Func<bool> _acceptWake;
        private readonly Action _paired;
        private readonly Action<string> _accountChanged;
        private readonly Dictionary<string, (DialogResult Answer, string Revocation)> _decisions =
            new Dictionary<string, (DialogResult, string)>();
        private FileStream _directoryLock;
        private Tuple<OfficialCloudClient.Session, OfficialCloudClient.Grant[]> _latestPeers;
        private readonly HashSet<string> _invited = new HashSet<string>();
        private string _decisionSessionToken;
        private string _published;
        private string _accountId;
        private const int InitialSessionRetries = 12;
        private int _initialSessionMisses;
        private bool _deciding;

        public ComputerDirectoryCoordinator(OfficialCloudClient cloud, TargetCatalogStore catalog, TargetWindowLauncher launcher,
            Form owner, Action<string> report, Func<OfficialCloudClient.Grant, DialogResult> confirm = null,
            Func<bool> acceptWake = null, Action paired = null, Action<string> accountChanged = null)
        {
            _cloud = cloud;
            _catalog = catalog;
            _launcher = launcher;
            _owner = owner;
            _report = report;
            _confirm = confirm ?? Confirm;
            _acceptWake = acceptWake;
            _paired = paired;
            _accountChanged = accountChanged;
        }

        // Presence and target wakes must keep running while the desktop cannot dispatch window messages.
        public Task RunAsync(CancellationToken token) => Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await PollDirectoryAsync(token).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(4), token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { Dispose(); }
        });

        internal async Task PollDirectoryAsync(CancellationToken token)
        {
            try
            {
                var session = _cloud.ReadSession();
                // At Windows sign-in the helper can run before the profile is ready. Never delay a known sign-out.
                if (_owner == null && _accountId == null && session == null && ++_initialSessionMisses <= InitialSessionRetries) return;
                // Someone can sign in to another account between two rounds.
                if (_accountChanged != null && (session == null || _accountId != session.AccountId) &&
                    !_cloud.TryForCurrentAccount(session?.AccountId, () => _accountChanged(session?.AccountId))) return;
                _accountId = session?.AccountId;
                if (session == null)
                {
                    _published = null;
                    Interlocked.Exchange(ref _latestPeers, null);
                    Dispose();
                    return;
                }
                _directoryLock = _directoryLock ?? _cloud.TryCoordinate();
                if (_directoryLock == null) return;
                try
                {
                    var peers = await _cloud.ListPeersAsync(session, token).ConfigureAwait(false);
                    Interlocked.Exchange(ref _latestPeers, Tuple.Create(session, peers));
                }
                catch (Exception e) when (!token.IsCancellationRequested) { Trace.TraceWarning("Phone discovery deferred ({0}).", e.GetType().Name); }
                await SyncCatalogAndWakesAsync(session, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Trace.TraceWarning("Computer discovery deferred ({0}).", e.GetType().Name); }
        }

        public async Task CheckInvitationsAsync(CancellationToken token)
        {
            if (_deciding || token.IsCancellationRequested || _owner.IsDisposed) return;
            var latest = Interlocked.Exchange(ref _latestPeers, null);
            if (latest == null) return;
            _deciding = true;
            try
            {
                var session = latest.Item1;
                _cloud.RequireCurrentSession(session);
                if (_decisionSessionToken != session.AccessToken)
                {
                    _decisions.Clear();
                    _invited.Clear();
                    _decisionSessionToken = session.AccessToken;
                }
                await CheckPhonesAsync(session, latest.Item2, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) { Trace.TraceWarning("Pairing decision deferred ({0}).", e.GetType().Name); }
            finally { _deciding = false; }
        }

        private async Task CheckPhonesAsync(OfficialCloudClient.Session session, OfficialCloudClient.Grant[] peers, CancellationToken token)
        {
            var incoming = peers.Where(p => p.State == "incoming" || p.State == "approved" &&
                _decisions.TryGetValue(p.RequestId, out var decision) && decision.Answer == DialogResult.Yes && !_cloud.TrustsPeer(session, p))
                .ToDictionary(p => p.RequestId);
            foreach (var id in _decisions.Keys.Where(id => !incoming.ContainsKey(id)).ToArray()) _decisions.Remove(id);
            _invited.UnionWith(peers.Where(p => p.State == "outgoing").Select(p => p.RequestId));
            // The phone may accept long after Device Connections was closed.
            if (_owner.Enabled && peers.Any(p => p.State == "approved" && _cloud.TrustsPeer(session, p) && _invited.Remove(p.RequestId)))
                _paired?.Invoke();
            foreach (var peer in incoming.Values)
            {
                bool first = !_decisions.TryGetValue(peer.RequestId, out var choice);
                if (first)
                {
                    if (_owner.IsDisposed || !_owner.Enabled || Form.ActiveForm?.Modal == true) continue;
                    var revocation = _cloud.LocalRevocation(session, peer.Device.Id, peer.RequestId);
                    choice = (_confirm(peer), revocation);
                    _cloud.RequireCurrentSession(session);
                    _decisions[peer.RequestId] = choice;
                }
                if (choice.Answer == DialogResult.Cancel ||
                    choice.Answer == DialogResult.Yes && choice.Revocation != _cloud.LocalRevocation(session, peer.Device.Id, peer.RequestId)) continue;
                try
                {
                    await _cloud.PairAsync(session, peer, choice.Answer == DialogResult.Yes ? "accept" : "revoke", token, choice.Answer == DialogResult.Yes ? choice.Revocation : _cloud.LocalRevocation(session, peer.Device.Id, peer.RequestId));
                    if (choice.Answer == DialogResult.Yes && !_owner.IsDisposed) _paired?.Invoke();
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    if (first && !_owner.IsDisposed) _report(string.Format(UiLocalization.Text("Cloud.InviteDecisionFailed",
                        "Could not save your decision for {0}. MyCodex will retry. You can also retry in Device Connections."), peer));
                }
            }
        }

        private DialogResult Confirm(OfficialCloudClient.Grant peer)
        {
            var prompt = peer.HasLegacyAccess ? UiLocalization.Text("Cloud.LegacyInvitePrompt", "Allow {0} to control all shared targets on this computer? Choosing No also removes its access to previously approved targets.")
                : UiLocalization.Text("Cloud.InvitePrompt", "Allow {0} to remotely control this computer’s shared targets?");
            return MessageBox.Show(_owner, string.Format(prompt, peer), UiLocalization.Text("Cloud.DeviceConnections", "Device Connections"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
        }

        private async Task SyncCatalogAndWakesAsync(OfficialCloudClient.Session session, CancellationToken token)
        {
            var directory = await Task.Run(() => _catalog.ReadRemoteDirectory(), token);
            var fingerprint = new JavaScriptSerializer().Serialize(new { session.AccountId, session.DeviceId, directory.Targets });
            if (directory.Complete && _published != fingerprint)
            {
                try
                {
                    var targets = await Task.Run(() => directory.Targets.Select(t => _cloud.DescribeTarget(session, t.HostId, t.Name, t.Enabled)).ToArray(), token);
                    await _cloud.PublishCatalogAsync(session, targets, token);
                    _published = fingerprint;
                }
                catch (Exception e) when (!token.IsCancellationRequested) { Trace.TraceWarning("Target catalog upload deferred ({0}).", e.GetType().Name); }
            }
            // Cloud hands out a claimed request again only after 15 seconds. Leave it there until it may be answered.
            if (_acceptWake?.Invoke() == false) return;
            foreach (var wake in await _cloud.ClaimWakesAsync(session, token))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var target = directory.Targets.Find(t => t.HostId == wake && t.Enabled);
                    if (target.Id == null) continue;
                    _cloud.RequireCurrentSession(session);
                    if (_acceptWake?.Invoke() == false) return;
                    _launcher.WakeForRemoteAccess(target.Id);
                }
                catch (Exception e) { Trace.TraceWarning("Target wake failed ({0}).", e.GetType().Name); }
            }
        }

        public void Dispose()
        {
            _directoryLock?.Dispose();
            _directoryLock = null;
        }
    }
}
