using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.CodingRemote;
using MyCodex.Application.Interfaces;
using MyCodex.Application.RemoteRelay;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed class OfficialRelayHost : IRemoteRealtimeEventSink, IDisposable
    {
        private readonly IRemoteServiceConfigStore _settings;
        private readonly string _enabledPath;
        private readonly Func<bool?> _allowRemoteControl;
        private readonly Func<string> _targetName;
        private readonly JsonRemoteBindingStore _bindings;
        private readonly CloudTaskOutbox _outbox;
        private readonly RemoteOperationJournal _operations;
        private readonly RemoteCommandDispatcher _dispatcher;
        private readonly IRemoteConversationSnapshotInvalidator _snapshotCache;
        private readonly SemaphoreSlim _lifecycle = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, SecureRelayChannel> _peers = new Dictionary<string, SecureRelayChannel>(StringComparer.Ordinal);
        private CancellationTokenSource _lifetime;
        private Task _loop = Task.CompletedTask;
        private string _runningToken;
        private string _runningName;
        public OfficialCloudClient Cloud { get; }
        public bool Connected { get { return Volatile.Read(ref _connected) != 0; } }
        public bool MembershipRequired { get { return Volatile.Read(ref _membershipRequired) != 0; } }
        private int _connected;
        private int _membershipRequired;

        public OfficialRelayHost(OfficialCloudClient cloud, IRemoteServiceConfigStore settings, string configDirectory,
            RemoteCommandDispatcher dispatcher, IRemoteConversationSnapshotInvalidator snapshotCache, Func<bool?> allowRemoteControl = null, Func<string> targetName = null)
        {
            Cloud = cloud;
            _allowRemoteControl = allowRemoteControl;
            _targetName = targetName;
            _settings = settings;
            _dispatcher = dispatcher;
            _snapshotCache = snapshotCache;
            _outbox = new CloudTaskOutbox(configDirectory);
            _operations = new RemoteOperationJournal(configDirectory);
            _enabledPath = Path.Combine(configDirectory, "cloud-v2-remote-account");
            _bindings = new JsonRemoteBindingStore(Path.Combine(configDirectory, "cloud-v2-bindings.json"));
        }

        public bool Enabled(OfficialCloudClient.Session session)
        {
            return session != null && (_allowRemoteControl?.Invoke() ?? LegacyTargetAllowed(_enabledPath,session.AccountId));
        }

        public static bool LegacyTargetAllowed(string marker, string account)
        {
            return !File.Exists(marker) || string.Equals(File.ReadAllText(marker),account,StringComparison.Ordinal);
        }

        public async Task SetEnabledAsync(bool enable, CancellationToken token)
        {
            var session = Cloud.ReadSession() ?? throw new CloudRequestException(401);
            AtomicFileWriter.WriteText(_enabledPath, enable ? session.AccountId : string.Empty);
            await RefreshConfigurationAsync(token).ConfigureAwait(false);
        }

        private RemoteServiceConfigSnapshot Target()
        {
            var target = _settings.Load() ?? new RemoteServiceConfigSnapshot();
            var saved = target.HostId;
            RemoteServiceConfigPlanner.EnsureDefaults(target, Environment.MachineName);
            if (saved != target.HostId) _settings.Save(target);
            target.ThisPcName = _targetName?.Invoke() ?? target.ThisPcName;
            return target;
        }

        public async Task DecideAsync(OfficialCloudClient.Grant grant, bool approve, CancellationToken token)
        {
            var session = Cloud.ReadSession() ?? throw new CloudRequestException(401);
            if (!Enabled(session)) throw new InvalidOperationException("Remote access is disabled.");
            var target = Target();
            var identity = new CngRemoteIdentityStore();
            var id = await Cloud.RegisterTargetAsync(session, target.HostId, target.ThisPcName, identity, token).ConfigureAwait(false);
            // A failed approval may be retried. A failed revocation must already stop local access.
            if (!approve) _bindings.Revoke(session.AccountId, id, grant.Device.Id);
            await Cloud.DecideAsync(session, id, grant, approve, identity, token).ConfigureAwait(false);
            if (approve) _bindings.ApproveCloudGrant(session.AccountId, id, grant);
        }

        public async Task RefreshConfigurationAsync(CancellationToken token)
        {
            await _lifecycle.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var session = Cloud.ReadSession();
                var enabled = Enabled(session);
                var target = enabled ? Target() : null;
                if (enabled && _runningToken == session.AccessToken && _runningName == target.ThisPcName && !_loop.IsCompleted && !MembershipRequired) return;
                await StopLoopAsync().ConfigureAwait(false);
                Volatile.Write(ref _membershipRequired, 0);
                if (!enabled) return;
                _runningToken = session.AccessToken;
                _runningName = target.ThisPcName;
                _lifetime = new CancellationTokenSource();
                var lifetime = _lifetime.Token;
                _loop = Task.WhenAll(Task.Run(() => RunAsync(session, target, lifetime), lifetime),
                    Task.Run(() => ReportEventsAsync(session, target, lifetime), lifetime));
            }
            finally { _lifecycle.Release(); }
        }

        public async Task ShutdownAsync(CancellationToken token)
        {
            await _lifecycle.WaitAsync(token).ConfigureAwait(false);
            try { await StopLoopAsync().ConfigureAwait(false); }
            finally { _lifecycle.Release(); }
        }

        private async Task StopLoopAsync()
        {
            if (_lifetime == null) return;
            _lifetime.Cancel();
            try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { }
            _lifetime.Dispose();
            _lifetime = null;
            _runningToken = null;
            _snapshotCache?.Clear();
        }

        private async Task ReportEventsAsync(OfficialCloudClient.Session session, RemoteServiceConfigSnapshot target, CancellationToken token)
        {
            string id = null;
            // Set when Cloud accepted a reminder only without its text (a Cloud before notification
            // text); the text is tried again after this time, so a Cloud upgrade is picked up.
            var plainUntil = DateTime.MinValue;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await _outbox.DrainAsync(session.AccountId, async notice =>
                    {
                        if (id == null) id = await Cloud.RegisterTargetAsync(session, target.HostId, target.ThisPcName, new CngRemoteIdentityStore(), token).ConfigureAwait(false);
                        var hasText = notice.title != null || notice.text != null;
                        if (!hasText || DateTime.UtcNow < plainUntil)
                        {
                            await Cloud.ReportAsync(session, id, notice, false, token).ConfigureAwait(false);
                            return;
                        }
                        try { await Cloud.ReportAsync(session, id, notice, true, token).ConfigureAwait(false); }
                        // A Cloud without notification text rejects the extra fields: report the bare reminder.
                        catch (CloudRequestException e) when (e.Status == 400)
                        {
                            await Cloud.ReportAsync(session, id, notice, false, token).ConfigureAwait(false);
                            plainUntil = DateTime.UtcNow.AddMinutes(10);
                        }
                    }, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (CloudRequestException e) when (e.Status == 401) { return; }
                catch (CloudRequestException e) when (e.Status == 403 && e.Code == "membership_required")
                {
                    Volatile.Write(ref _membershipRequired, 1);
                    await Task.Delay(TimeSpan.FromSeconds(60), token).ConfigureAwait(false);
                    continue;
                }
                catch (Exception e) { Trace.TraceWarning("Task notification retry ({0}).", e.GetType().Name); }
                // A new reminder is sent as soon as it is queued; failures are retried within 5 seconds.
                await _outbox.WaitForNoticeAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            }
        }

        private async Task RunAsync(OfficialCloudClient.Session session, RemoteServiceConfigSnapshot target, CancellationToken token)
        {
            var delay = 1;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var identity = new CngRemoteIdentityStore();
                    var id = await Cloud.RegisterTargetAsync(session, target.HostId, target.ThisPcName, identity, token).ConfigureAwait(false);
                    var ticket = await Cloud.GetTicketAsync(session, id, token).ConfigureAwait(false);
                    using (var socket = new ClientWebSocket())
                    using (token.Register(socket.Abort))
                    {
                        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                        socket.Options.SetRequestHeader("Authorization", "Bearer " + ticket.Value);
                        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            deadline.CancelAfter(TimeSpan.FromSeconds(10));
                            await socket.ConnectAsync(ticket.Url, deadline.Token).ConfigureAwait(false);
                        }
                        Volatile.Write(ref _membershipRequired, 0);
                        Volatile.Write(ref _connected, 1);
                        delay = 1;
                        await ServeAsync(socket, session, id, target.HostId, identity, token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (CloudRequestException e) when (e.Status == 401) { break; }
                catch (CloudRequestException e) when (e.Status == 403 && e.Code == "membership_required")
                {
                    Volatile.Write(ref _membershipRequired, 1);
                    delay = 60;
                }
                catch (Exception e) { Trace.TraceWarning("Official relay connection ended ({0}).", e.GetType().Name); }
                finally
                {
                    Volatile.Write(ref _connected, 0);
                    lock (_peers)
                    {
                        foreach (var channel in _peers.Values) channel.Close();
                        _peers.Clear();
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(delay), token).ConfigureAwait(false);
                delay = Math.Min(delay * 2, 20);
            }
        }

        private async Task ServeAsync(ClientWebSocket socket, OfficialCloudClient.Session session, string targetId, string localId,
            IRemoteIdentityStore identity, CancellationToken token)
        {
            var sendGate = new SemaphoreSlim(1, 1);
            var codec = new SecureRelayFrameCodec();
            while (socket.State == WebSocketState.Open)
            {
                var text = await ReceiveTextAsync(socket, token).ConfigureAwait(false);
                if (text == null) return;
                var frame = codec.Deserialize(text);
                var hello = frame as SessionHello;
                var device = hello?.DeviceId ?? (frame as SessionConfirmationFrame)?.DeviceId ?? (frame as SecureRelayEnvelope)?.DeviceId;
                if (device == null) continue;
                if (!Enabled(session)) return;
                SecureRelayChannel channel;
                lock (_peers) _peers.TryGetValue(device, out channel);
                if (hello != null)
                {
                    var peer = (await Cloud.ListPeersAsync(session, token).ConfigureAwait(false)).FirstOrDefault(g => g.Device.Id == device);
                    var binding = await GetAuthorizedBindingAsync(session, targetId, peer, token).ConfigureAwait(false);
                    if (binding == null)
                    {
                        lock (_peers) { channel?.Close(); _peers.Remove(device); }
                        continue;
                    }
                    if (channel == null || !channel.IsEstablished || channel.BindingVersion != binding.BindingVersion)
                    {
                        lock (_peers)
                        {
                            channel?.Close();
                            channel = new SecureRelayChannel(socket, identity, _bindings, _dispatcher, binding, localId, sendGate, _operations,
                                () => Enabled(session) && (peer.State == "approved" ? Cloud.TrustsPeer(session, peer) :
                                    Cloud.LocalRevocation(session, device) == null));
                            _peers[device] = channel;
                        }
                    }
                }
                if (channel == null) continue;
                try
                {
                    if (channel.HandshakeDeadlineUtc < DateTime.UtcNow) throw new TimeoutException();
                    await channel.HandleFrameAsync(frame, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    Trace.TraceWarning("Controller channel ended ({0}).", e.GetType().Name);
                    lock (_peers) { _peers.Remove(device); channel.Close(); }
                }
            }
        }

        private async Task<RemoteDeviceBinding> GetAuthorizedBindingAsync(OfficialCloudClient.Session session, string targetId,
            OfficialCloudClient.Grant peer, CancellationToken token)
        {
            if (peer == null) return null;
            if (peer.State == "approved" && Cloud.TrustsPeer(session, peer))
            {
                _bindings.ApproveCloudGrant(session.AccountId, targetId, peer);
                return _bindings.FindActive(session.AccountId, targetId, peer.Device.Id);
            }
            if (!peer.HasLegacyAccess || (peer.State != "legacy" && peer.State != "incoming" && peer.State != "outgoing") ||
                Cloud.LocalRevocation(session, peer.Device.Id) != null) return null;
            var binding = _bindings.FindActive(session.AccountId, targetId, peer.Device.Id);
            if (binding == null) return null;
            var grants = await Cloud.GetGrantsAsync(session, targetId, token).ConfigureAwait(false);
            return grants.Any(g => g.State == "approved" && g.Device.Id == binding.DeviceId && g.RequestId == binding.ClaimId &&
                g.BindingVersion == binding.BindingVersion && g.Device.SigningKey == binding.DeviceSigningPublicKey &&
                g.Device.AgreementKey == binding.DeviceAgreementPublicKey) ? binding : null;
        }

        public async Task PublishAsync(RemoteRelayEvent remoteEvent, CancellationToken token)
        {
            var notice = CloudTaskOutbox.Select(remoteEvent);
            if (notice != null)
            {
                try
                {
                    var session = Cloud.ReadSession();
                    if (Enabled(session)) _outbox.Enqueue(session.AccountId, notice);
                }
                catch (Exception e) { Trace.TraceWarning("Task notice persistence failed ({0}).", e.GetType().Name); }
            }
            SecureRelayChannel[] active;
            lock (_peers) active = _peers.Values.Where(peer => peer.IsEstablished).ToArray();
            foreach (var channel in active)
            {
                try { await channel.PublishAsync(remoteEvent, token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception e) { Trace.TraceWarning("Controller event delivery failed ({0}).", e.GetType().Name); }
            }
        }

        public void Dispose() { _lifetime?.Cancel(); }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket socket, CancellationToken cancellationToken)
        {
            var buffer = new byte[8192];
            using (var stream = new MemoryStream())
            {
                while (true)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) return null;
                    if (result.MessageType != WebSocketMessageType.Text || stream.Length + result.Count > SecureRelayChannel.MaxWireFrameBytes)
                    {
                        socket.Abort();
                        throw new FormatException("The Relay WebSocket frame is invalid.");
                    }
                    stream.Write(buffer, 0, result.Count);
                    if (result.EndOfMessage) break;
                }
                return new UTF8Encoding(false, true).GetString(stream.ToArray());
            }
        }
    }
}
