using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Domain.Entities;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed partial class OfficialVault : IDisposable
    {
        public sealed class State
        {
            public string VaultId { get; set; }
            public bool Trusted { get; set; }
            public string EscrowKey { get; set; }
            public bool ReadOnly { get; set; }
            public bool SupportsRemoveEverywhere { get; set; }
        }
        public sealed class Entry
        {
            public string Id { get; set; }
            public long Version { get; set; }
            public bool Deleted { get; set; }
            public bool RemoveFromTargets { get; set; }
            public string Ciphertext { get; set; }
            public string DeviceWrap { get; set; }
        }
        public sealed class Snapshot
        {
            public State State { get; set; }
            public Entry[] Entries { get; set; }
            public Dictionary<string,string> Members { get; set; }
        }
        private sealed class DirectoryReply { public OfficialCloudClient.Device[] Devices { get; set; } }
        private readonly OfficialCloudClient _cloud;
        private readonly OfficialCloudClient.Session _session;
        private readonly CngRemoteIdentityStore _identity = new CngRemoteIdentityStore();
        private readonly RemoteEndpointIdentity _keys;
        public State Current { get; private set; }
        public bool Trusted => Current?.Trusted == true;
        public bool ReadOnly => Current?.ReadOnly == true;
        private readonly string _targetDirectory;
        private readonly string _binding;
        private readonly Func<Func<Task<bool>>, Task> _applyLive;
        public OfficialVault(OfficialCloudClient cloud, string targetDirectory = null, RemoteMacSshConfigSnapshot ssh = null,
            Func<Func<Task<bool>>, Task> applyLive = null)
        {
            _cloud = cloud;
            _targetDirectory = targetDirectory;
            _applyLive = applyLive;
            _binding = "";
            if (ssh != null)
            {
                if (ssh.HostName == null || ssh.UserName == null || ssh.HostKeyFingerprint == null)
                    throw new CloudRequestException(409, "vault_scope_changed");
                using (var sha = SHA256.Create())
                    _binding = "ssh:" + VaultCrypto.Encode(sha.ComputeHash(VaultCrypto.Bytes(
                        new JavaScriptSerializer().Serialize(new[] { ssh.HostName.ToLowerInvariant(), VaultCrypto.Number(ssh.Port),
                            ssh.UserName, ssh.HostKeyFingerprint })))) + "\n";
            }
            _session = cloud.ReadSession() ?? throw new CloudRequestException(401);
            _keys = cloud.InstallationIdentity(_identity);
        }
        public static bool ValidPin(string pin) => pin != null && pin.Length == 6 && pin.All(c => c >= '0' && c <= '9');
        private string Context(string purpose, string id, long version, params string[] extra) =>
            VaultCrypto.Context(new[] { purpose, _cloud.EnvironmentName, _session.AccountId, Current.VaultId, id, VaultCrypto.Number(version) }.Concat(extra).ToArray());
        private Task<T> Request<T>(string action, object fields, CancellationToken token, OfficialCloudClient.Session fresh = null) where T : class
        {
            _cloud.RequireCurrentSession(_session);
            var payload = new JavaScriptSerializer().Serialize(fields);
            var nonce = Guid.NewGuid().ToString("D");
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string digest;
            using (var sha = SHA256.Create()) digest = VaultCrypto.Encode(sha.ComputeHash(VaultCrypto.Bytes(payload)));
            var transcript = string.Join("\n", "mycodex-sync-v1", _cloud.EnvironmentName, _session.AccountId, _session.DeviceId,
                _keys.AgreementPublicKey, action, VaultCrypto.Number(timestamp), nonce, digest);
            var signature = VaultCrypto.Encode(_identity.Sign(VaultCrypto.Bytes(transcript)));
            return _cloud.SendAsync<T>("POST", "/v2/credential-sync", new { action, payload, timestamp, nonce, signature }, fresh ?? _session, token);
        }
        public async Task RefreshAsync(CancellationToken token)
        {
            var state = await Request<State>("state", new { }, token).ConfigureAwait(false);
            Current = string.IsNullOrEmpty(state.VaultId) ? null : state;
        }
        public async Task CreateAsync(string pin,CancellationToken token)
        {
            if (!ValidPin(pin)) throw new ArgumentException(nameof(pin));
            await Request<object>("create", new { pin }, token).ConfigureAwait(false);
            // A committed change must stay distinguishable from a subsequent status refresh failure.
            Current = null;
        }
        public async Task<OfficialCloudClient.Device[]> ComputersAsync(CancellationToken token)
        {
            var reply = await _cloud.SendAsync<DirectoryReply>("GET","/v2/devices",null,_session,token).ConfigureAwait(false);
            return reply.Devices.Where(d=>d.Role=="host" && d.Id!=_session.DeviceId).ToArray();
        }
        public Task TrustAsync(OfficialCloudClient.Device device,CancellationToken token) =>
            Request<object>("approve",new { Current.VaultId,deviceId=device.Id,device.SigningKey,device.AgreementKey },token);
        public Task RevokeAsync(OfficialCloudClient.Device device,CancellationToken token) =>
            Request<object>("revoke",new { Current.VaultId,deviceId=device.Id },token);
        public async Task<Snapshot> SnapshotAsync(CancellationToken token)
        {
            if (Current == null) await RefreshAsync(token).ConfigureAwait(false);
            if (Current == null) throw new CloudRequestException(409);
            var snap = await Request<Snapshot>("snapshot",new { Current.VaultId },token).ConfigureAwait(false);
            if (snap.State?.VaultId != Current.VaultId || !snap.State.Trusted) throw new CloudRequestException(409);
            Current = snap.State;
            return snap;
        }
        public Task RecoverAsync(string pin,string accountPassword,CancellationToken token) => AccessAsync("recover",pin,accountPassword,token);
        public Task ChangePinAsync(string pin,string accountPassword,CancellationToken token) => AccessAsync("change",pin,accountPassword,token);
        public Task DeleteAsync(string accountPassword,CancellationToken token) => AccessAsync("reset",null,accountPassword,token);
        private async Task AccessAsync(string action,string pin,string password,CancellationToken token)
        {
            if (action != "reset" && !ValidPin(pin)) throw new ArgumentException(nameof(pin));
            var fields = new { Current.VaultId, pin, confirm=action=="reset" };
            var fresh = string.IsNullOrEmpty(password) ? null : await _cloud.ReauthenticateAsync(_session,password,action,token).ConfigureAwait(false);
            await Request<object>(action,fields,token,fresh).ConfigureAwait(false);
            Current = null;
        }
        public void Dispose() { }
    }
}
