using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed class OfficialCloudClient
    {
        private static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
        private readonly HttpClient _http;
        private readonly string _root;
        private readonly string _environment;
        private readonly string _origin;
        private readonly string _sessionPath;

        public OfficialCloudClient(string sharedDirectory, string origin, bool development)
            : this(sharedDirectory, origin, development, Http)
        {
        }

        internal OfficialCloudClient(string sharedDirectory, string origin, bool development, HttpClient http)
        {
            _http = http;
            _environment = development ? "development" : "production";
            _origin = (origin ?? string.Empty).TrimEnd('/');
            _root = Path.Combine(sharedDirectory, "cloud-v2", _environment);
            _sessionPath = Path.Combine(_root, "session.dpapi");
        }

        public sealed class Session
        {
            public string AccountId { get; set; }
            public string DeviceId { get; set; }
            public string AccessToken { get; set; }
            public string Email { get; set; }
        }

        public sealed class Grant
        {
            public string RequestId { get; set; }
            public string State { get; set; }
            public int BindingVersion { get; set; }
            public Device Device { get; set; }
            public bool Online { get; set; }
            public bool HasLegacyAccess { get; set; }
            public override string ToString()
            {
                var label = Guid.TryParse(Device.Id, out var id) ? id.ToString("N").Substring(0, 8) : "?";
                return Device.Name + " (" + Device.Platform + ") · " + label;
            }
        }

        public sealed class Device
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string Role { get; set; }
            public string Platform { get; set; }
            public string SigningKey { get; set; }
            public string AgreementKey { get; set; }
        }

        public sealed class Ticket
        {
            public string Value { get; internal set; }
            public Uri Url { get; internal set; }
        }

        private sealed class CloudErrorBody { public string Error { get; set; } }
        private sealed class Challenge { public string ChallengeId { get; set; } }
        private sealed class Wakes { public string[] LocalIds { get; set; } }
        public FileStream TryCoordinate()
        {
            Directory.CreateDirectory(_root);
            try { return new FileStream(Path.Combine(_root,"directory.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
            catch (IOException) { return null; }
        }

        public object DescribeTarget(Session session,string localId,string name,bool enabled)
        {
            var store=new CngRemoteIdentityStore();
            var identity=store.LoadOrCreateHostIdentity(localId);
            var signingKey=identity.SigningPublicKey;
            var agreementKey=identity.AgreementPublicKey;
            var signature=Sign(store,"target",_environment,session.AccountId,session.DeviceId,localId,name,signingKey,agreementKey);
            return new {localId,name,enabled,signingKey,agreementKey,signature};
        }

        public Task PublishCatalogAsync(Session session,object[] targets,CancellationToken token)
        {
            return SendAsync<object>("PUT","/v2/computer/catalog",new {targets},session,token);
        }

        public async Task<string[]> ClaimWakesAsync(Session session,CancellationToken token)
        {
            var result=await SendAsync<Wakes>("POST","/v2/computer/wakes",new {},session,token).ConfigureAwait(false);
            return result.LocalIds ?? Array.Empty<string>();
        }
        private sealed class Target { public string TargetId { get; set; } }
        private sealed class PeersResponse { public Grant[] Peers { get; set; } }
        private sealed class GrantList { public Grant[] Requests { get; set; } }
        private sealed class TicketResponse
        {
            public string Ticket { get; set; }
            public string RelayUrl { get; set; }
        }

        public event Action AccountChanging;

        public Session ReadSession()
        {
            if (!File.Exists(_sessionPath)) return null;
            var clear = ProtectedData.Unprotect(File.ReadAllBytes(_sessionPath), Encoding.UTF8.GetBytes(_environment), DataProtectionScope.CurrentUser);
            try { return new JavaScriptSerializer().Deserialize<Session>(Encoding.UTF8.GetString(clear)); }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        private T WithInstallationLock<T>(Func<T> action)
        {
            byte[] digest;
            using (var sha = SHA256.Create()) digest = sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(_root).ToUpperInvariant()));
            using (var gate = new Mutex(false, @"Local\MyCodex.Cloud." + BitConverter.ToString(digest, 0, 16)))
            {
                try { if (!gate.WaitOne(TimeSpan.FromSeconds(8))) throw new IOException("Account storage is busy."); }
                catch (AbandonedMutexException) { }
                try { return action(); }
                finally { gate.ReleaseMutex(); }
            }
        }

        public sealed class SentEmailCode
        {
            private readonly System.Diagnostics.Stopwatch _age = System.Diagnostics.Stopwatch.StartNew();
            internal string Purpose { get; }
            internal bool Used { get; set; }
            internal string AccountId { get; }
            public string ChallengeId { get; }
            internal SentEmailCode(string purpose, string accountId, string id)
            {
                Purpose = purpose;
                AccountId = accountId;
                ChallengeId = id;
            }
            public int ResendSeconds => Math.Max(0, 60 - (int)_age.Elapsed.TotalSeconds);
            internal bool Expired => _age.Elapsed >= TimeSpan.FromMinutes(10);
        }

        // Cloud applies the resend delay to a contact, but a code only authorizes its original operation.
        private readonly Dictionary<string, SentEmailCode> _sentCodes =
            new Dictionary<string, SentEmailCode>(StringComparer.OrdinalIgnoreCase);

        private static string ContactKey(string value)
        {
            var contact = value.Trim();
            if (contact.Contains("@") || contact.Length <= 11) return contact;
            var prefix = contact.Substring(0, contact.Length - 11);
            return prefix == "+86" || prefix == "0086" || prefix == "86" ? contact.Substring(prefix.Length) : contact;
        }

        public SentEmailCode GetSentCode(string email, string purpose, Session bindingSession = null)
        {
            lock (_sentCodes)
                return _sentCodes.TryGetValue(ContactKey(email), out var code) && !code.Expired &&
                    !code.Used && code.Purpose == purpose && code.AccountId == bindingSession?.AccountId ? code : null;
        }

        private void MarkCodeUsed(string address, string challengeId)
        {
            if (string.IsNullOrEmpty(address) || string.IsNullOrEmpty(challengeId)) return;
            lock (_sentCodes)
            {
                if (_sentCodes.TryGetValue(ContactKey(address), out var sent) && sent.ChallengeId == challengeId)
                    sent.Used = true;
            }
        }

        public int ResendSeconds(string address)
        {
            lock (_sentCodes)
                return _sentCodes.TryGetValue(ContactKey(address), out var code) ? code.ResendSeconds : 0;
        }

        public async Task<string> RequestCodeAsync(string email, CancellationToken token, string purpose, Session session = null)
        {
            var binding = purpose == "bindEmail" || purpose == "bindPhone";
            if (binding) RequireCurrentSession(session);
            var response = binding
                ? await SendAsync<Challenge>("POST", "/v2/account/contacts/request", new { identifier = email }, session, token).ConfigureAwait(false)
                : await SendAsync<Challenge>("POST", "/v2/auth/request", new { identifier = email, purpose }, null, token).ConfigureAwait(false);
            if (purpose != "login")
            {
                if (string.IsNullOrWhiteSpace(response.ChallengeId)) throw new InvalidDataException("Missing email challenge.");
                lock (_sentCodes)
                {
                    foreach (var key in _sentCodes.Where(p => p.Value.Expired).Select(p => p.Key).ToArray())
                        _sentCodes.Remove(key);
                    _sentCodes[ContactKey(email)] = new SentEmailCode(purpose, binding ? session.AccountId : null, response.ChallengeId);
                }
            }
            return response.ChallengeId;
        }

        internal string VaultSyncScope(string targetDirectory, Session session)
        {
            if (targetDirectory == null || session == null) return null;
            var path = Path.Combine(targetDirectory, "vault-sync-session");
            if (!File.Exists(path)) return null;
            var value = File.ReadAllText(path);
            var marker = SessionMarker(session);
            if (value == marker) return ""; // Existing per-entry subscriptions.
            return value.StartsWith(marker + "\n", StringComparison.Ordinal) ? value.Substring(marker.Length + 1) : null;
        }

        internal void SetVaultSyncScope(string targetDirectory, Session session, string scope)
        {
            RequireCurrentSession(session);
            var path = Path.Combine(targetDirectory, "vault-sync-session");
            if (scope == null) File.Delete(path);
            else AtomicFileWriter.WriteText(path, SessionMarker(session) + (scope.Length == 0 ? "" : "\n" + scope));
        }

        public bool AutomaticVaultSync(string targetDirectory) => VaultSyncScope(targetDirectory, ReadSession()) != null;

        private static string SessionMarker(Session session)
        {
            using (var digest = SHA256.Create()) return Convert.ToBase64String(digest.ComputeHash(Encoding.UTF8.GetBytes(session.AccessToken)));
        }

        internal string EnvironmentName => _environment;
        internal string AccountDirectory(string account) => Path.Combine(_root, Guid.ParseExact(account, "D").ToString("D"));
        internal MyCodex.Application.RemoteRelay.RemoteEndpointIdentity InstallationIdentity(CngRemoteIdentityStore store)
        {
            return WithInstallationLock(() =>
            {
                var file = Path.Combine(_root, "installation.id");
                if (!File.Exists(file)) AtomicFileWriter.WriteText(file, Guid.NewGuid().ToString("D"));
                return store.LoadOrCreateHostIdentity(File.ReadAllText(file).Trim());
            });
        }

        public async Task LoginAsync(string challengeId, string code, CancellationToken token, string password = null, string email = null)
        {
            var session = await AuthenticateAsync(challengeId, code, password, email, token).ConfigureAwait(false);
            var clear = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(session));
            try
            {
                var blob = ProtectedData.Protect(clear, Encoding.UTF8.GetBytes(_environment), DataProtectionScope.CurrentUser);
                WithInstallationLock(() =>
                {
                    if (ReadSession()?.AccountId != session.AccountId) AccountChanging?.Invoke();
                    AtomicFileWriter.Write(_sessionPath, s => s.Write(blob, 0, blob.Length));
                    return true;
                });
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        internal async Task<Session> ReauthenticateAsync(Session expected, string password, string action, CancellationToken token)
        {
            RequireCurrentSession(expected);
            var challenge = await RequestCodeAsync(expected.Email, token, "login").ConfigureAwait(false);
            var fresh = await AuthenticateAsync(challenge, "", password, expected.Email, token, action).ConfigureAwait(false);
            if (fresh.AccountId != expected.AccountId || fresh.DeviceId != expected.DeviceId)
                throw new CloudRequestException(403, "session_changed");
            return fresh;
        }

        private async Task<Session> AuthenticateAsync(string challengeId, string code, string password, string email, CancellationToken token, string syncAction = null)
        {
            var store = new CngRemoteIdentityStore();
            var identity = InstallationIdentity(store);
            var name = Environment.MachineName;
            var signingKey = identity.SigningPublicKey;
            var agreementKey = identity.AgreementPublicKey;
            var proof = new[] { "login", _environment, challengeId, name, "host", "windows", signingKey, agreementKey };
            var signature = Sign(store,syncAction == null ? proof : proof.Concat(new[] {syncAction}).ToArray());
            var fields = new Dictionary<string,object>
            {
                { "challengeId",challengeId }, { "code",code }, { "password",password }, { "name",name },
                { "role","host" }, { "platform","windows" }, { "signingKey",signingKey }, { "agreementKey",agreementKey }, { "signature",signature }
            };
            if (syncAction != null) fields.Add("syncAction",syncAction);
            var session = await SendAsync<Session>("POST","/v2/auth/verify",fields,null,token).ConfigureAwait(false);
            if (!Guid.TryParseExact(session.AccountId, "D", out _) || !Guid.TryParseExact(session.DeviceId, "D", out _) ||
                string.IsNullOrEmpty(session.AccessToken)) throw new InvalidDataException("Invalid Cloud login response.");
            MarkCodeUsed(email, challengeId);
            session.Email = email;
            return session;
        }

        public bool TryForCurrentAccount(string accountId, Action action)
        {
            return WithInstallationLock(() =>
            {
                if (ReadSession()?.AccountId != accountId) return false;
                action();
                return true;
            });
        }

        public void RequireCurrentSession(Session session)
        {
            if (!IsCurrentSession(session)) throw new CloudRequestException(409, "session_changed");
        }

        private bool IsCurrentSession(Session expected)
        {
            var current = ReadSession();
            return current != null && expected != null && current.AccountId == expected.AccountId &&
                current.DeviceId == expected.DeviceId && current.AccessToken == expected.AccessToken;
        }

        public async Task SignOutAsync(Session session, CancellationToken token)
        {
            RequireCurrentSession(session);
            try { await SendAsync<object>("POST", "/v2/auth/logout", new { }, session, token).ConfigureAwait(false); }
            catch (CloudRequestException e) when (e.Status == 401) { }
            RemoveSession(session);
        }

        public async Task DeleteAccountAsync(Session session, CancellationToken token)
        {
            RequireCurrentSession(session);
            await SendAsync<object>("DELETE", "/v2/account", new { confirmAccountId = session.AccountId }, session, token).ConfigureAwait(false);
            RemoveSession(session);
        }

        private void RemoveSession(Session session)
        {
            WithInstallationLock(() =>
            {
                if (IsCurrentSession(session))
                {
                    File.Delete(_sessionPath);
                    // A window can close before the next poll, or a different account can sign in.
                    try { AccountChanging?.Invoke(); }
                    catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("Session cleanup failed ({0}).", ex.GetType().Name); }
                }
                return true;
            });
        }

        public async Task<string> RegisterTargetAsync(Session session, string localId, string name, IRemoteIdentityStore store, CancellationToken token, bool? enabled = null)
        {
            var identity = store.LoadOrCreateHostIdentity(localId);
            var signingKey = identity.SigningPublicKey;
            var agreementKey = identity.AgreementPublicKey;
            var signature = Sign(store, "target", _environment, session.AccountId, session.DeviceId, localId, name, signingKey, agreementKey);
            var target = await SendAsync<Target>("POST", "/v2/targets", new { localId, name, signingKey, agreementKey, signature, enabled }, session, token).ConfigureAwait(false);
            return Guid.ParseExact(target.TargetId, "D").ToString("D");
        }

        public async Task<Grant[]> ListPeersAsync(Session session, CancellationToken token)
        {
            var result = await SendAsync<PeersResponse>("GET", "/v2/peers", null, session, token).ConfigureAwait(false);
            return result.Peers ?? throw new InvalidDataException("Invalid peer list.");
        }

        private string PeerPinPath(Session session, string id)
        {
            return Path.Combine(_root,"paired",Guid.ParseExact(session.AccountId,"D").ToString("N"),Guid.ParseExact(id,"D").ToString("N") + ".pin");
        }

        public bool TrustsPeer(Session session, Grant peer)
        {
            if (session == null || string.IsNullOrEmpty(peer.RequestId)) return false;
            var path = PeerPinPath(session, peer.Device.Id);
            if (ReadBlock(path, peer.RequestId) != null) return false;
            var pin = ReadPeerFile(path)?.Split('\n');
            return pin != null && pin[0] == peer.Device.SigningKey + "." + peer.Device.AgreementKey &&
                (pin.Length == 1 || pin[1] == peer.RequestId);
        }

        private static string ReadBlock(string pin, string request)
        {
            var data = ReadPeerFile(pin + ".blocks");
            if (data == null || request == null) return data;
            var blocks = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(data);
            return blocks.TryGetValue(request, out var value) ? value : null;
        }

        // Called under the installation mutex. One file keeps path lengths bounded and preserves unrelated grants.
        private static void WriteBlock(string pin, string request, string value)
        {
            var path = pin + ".blocks";
            var json = new JavaScriptSerializer();
            var blocks = json.Deserialize<Dictionary<string, string>>(ReadPeerFile(path) ?? "{}");
            if (value == null) blocks.Remove(request);
            else blocks[request] = value;
            if (blocks.Count == 0) File.Delete(path);
            else AtomicFileWriter.WriteText(path, json.Serialize(blocks));
        }

        public string LocalRevocation(Session session, string deviceId, string requestId = null)
        {
            return ReadBlock(PeerPinPath(session, deviceId), requestId);
        }

        private static string ReadPeerFile(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        public Task PairAsync(Session session, Grant peer, string action, CancellationToken token)
        {
            return PairAsync(session, peer, action, token, string.IsNullOrEmpty(peer.RequestId) ? null :
                LocalRevocation(session, peer.Device.Id, peer.RequestId));
        }

        public async Task PairAsync(Session session, Grant peer, string action, CancellationToken token, string expectedRevocation)
        {
            var device = peer.Device;
            var request = action == "invite" ? "" : Guid.ParseExact(peer.RequestId, "D").ToString("D");
            var path = PeerPinPath(session, device.Id);
            var knownGrant = action == "invite" && peer.State != "approved" && peer.State != "outgoing" ? null : peer;
            var block = knownGrant?.RequestId;
            var attempt = Guid.NewGuid().ToString("N");
            string previousPin = null, previousBlock = null;
            WithInstallationLock(() =>
            {
                previousPin = ReadPeerFile(path);
                previousBlock = block == null ? null : ReadBlock(path, block);
                if (block != null && previousBlock != expectedRevocation) throw new CloudRequestException(409);
                if (action == "revoke" && previousBlock != "revoked") WriteBlock(path, block, attempt);
                return true;
            });
            if (action == "invite" && knownGrant != null)
            {
                var current = await ListPeersAsync(session, token).ConfigureAwait(false);
                if (!current.Any(p => p.State == peer.State && p.Device.Id == device.Id && p.RequestId == peer.RequestId &&
                    p.BindingVersion == peer.BindingVersion && p.Device.SigningKey == device.SigningKey && p.Device.AgreementKey == device.AgreementKey))
                    throw new CloudRequestException(409);
            }
            else
            {
                var store = new CngRemoteIdentityStore();
                InstallationIdentity(store);
                var signature = Sign(store, "pair", _environment, session.AccountId, session.DeviceId, device.Id,
                    device.SigningKey, device.AgreementKey, action, request.Length == 0 ? "-" : request);
                try
                {
                    await SendAsync<object>("POST", "/v2/peers/" + Guid.ParseExact(device.Id, "D").ToString("D"),
                        new { action, requestId = request, signature }, session, token).ConfigureAwait(false);
                }
                catch (CloudRequestException e) when (action == "revoke" && e.Status == 409)
                {
                    WithInstallationLock(() =>
                    {
                        if (ReadBlock(path, block) == attempt) WriteBlock(path, block, null);
                        return true;
                    });
                    throw;
                }
            }

            if (knownGrant == null)
            {
                Grant[] peers;
                try { peers = await ListPeersAsync(session, token).ConfigureAwait(false); }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    RequireCurrentSession(session);
                    // The invitation was accepted by Cloud. Never pin a device until its returned grant is verified.
                    throw new CloudRequestException(503, "invitation_unconfirmed");
                }
                knownGrant = peers.FirstOrDefault(p => p.Device.Id == device.Id &&
                    p.Device.SigningKey == device.SigningKey && p.Device.AgreementKey == device.AgreementKey &&
                    (p.State == "approved" || p.State == "outgoing"));
                if (knownGrant == null) throw new CloudRequestException(409, "invitation_unconfirmed");
                block = knownGrant.RequestId;
            }
            WithInstallationLock(() =>
            {
                var current = ReadPeerFile(path);
                var fields = current?.Split('\n');
                if (action == "revoke")
                {
                    WriteBlock(path, block, "revoked");
                    if (current == previousPin && fields != null && (fields.Length == 1 || fields[1] == request)) File.Delete(path);
                }
                else
                {
                    if (knownGrant.BindingVersion <= 0 || !Guid.TryParseExact(knownGrant.RequestId, "D", out _))
                        throw new InvalidDataException("Invalid pairing grant.");
                    if (ReadBlock(path, block) != previousBlock || previousBlock == "revoked" ||
                        fields?.Length >= 3 && int.TryParse(fields[2], out var version) && version > knownGrant.BindingVersion)
                        throw new CloudRequestException(409);
                    // A deliberate successful approval can override an earlier ambiguous revoke of this same request.
                    if (previousBlock != null) WriteBlock(path, block, null);
                    AtomicFileWriter.WriteText(path, device.SigningKey + "." + device.AgreementKey + "\n" + knownGrant.RequestId +
                        "\n" + knownGrant.BindingVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                return true;
            });
        }

        public sealed class MembershipInfo
        {
            public string Tier { get; set; }
            public bool Active { get; set; }
            public string ExpiresAt { get; set; }
            public bool TrialEligible { get; set; }
            public bool EnforcementEnabled { get; set; }
        }

        public sealed class AccountInfo
        {
            public string Email { get; set; }
            public string Phone { get; set; }
            public bool HasPassword { get; set; }
            public MembershipInfo Membership { get; set; }
        }

        public sealed class BillingPlan
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public long PriceFen { get; set; }
            public string PriceYuan { get; set; }
            public int DurationDays { get; set; }
            public bool OncePerUser { get; set; }
            public bool Eligible { get; set; }
        }

        public sealed class BillingPlansResponse
        {
            public BillingPlan[] Plans { get; set; }
            public MembershipInfo Membership { get; set; }
            public bool PaymentEnabled { get; set; }
            public bool WechatH5Ready { get; set; }
            public string TermsVersion { get; set; }
            public string TermsText { get; set; }
        }

        public sealed class BillingOrder
        {
            public string OutTradeNo { get; set; }
            public string PlanCode { get; set; }
            public string PlanName { get; set; }
            public long AmountFen { get; set; }
            public string AmountYuan { get; set; }
            public int DurationDays { get; set; }
            public string PayMethod { get; set; }
            public string PayChannel { get; set; }
            public string TransactionId { get; set; }
            public string Qr { get; set; }
            public string QrImgUrl { get; set; }
            public string PayInfo { get; set; }
            public string Status { get; set; }
            public string ExpiresAt { get; set; }
            public string ServerTime { get; set; }
            public string PaidAt { get; set; }
        }

        public sealed class BillingOrderStatusResponse
        {
            public BillingOrder Order { get; set; }
            public MembershipInfo Membership { get; set; }
        }

        public Task<BillingPlansResponse> GetBillingPlansAsync(Session session, CancellationToken token)
        {
            RequireCurrentSession(session);
            return SendAsync<BillingPlansResponse>("GET", "/v2/billing/plans", null, session, token);
        }

        public Task<BillingOrder> CreateBillingOrderAsync(Session session, string planCode, string payMethod, string termsVersion, CancellationToken token)
        {
            RequireCurrentSession(session);
            return SendAsync<BillingOrder>("POST", "/v2/billing/orders",
                new { planCode, clientPlatform = "windows", payMethod, termsAccepted = true, termsVersion }, session, token);
        }

        public Task<BillingOrderStatusResponse> GetBillingOrderAsync(Session session, string outTradeNo, CancellationToken token)
        {
            RequireCurrentSession(session);
            return SendAsync<BillingOrderStatusResponse>("GET", "/v2/billing/orders/" + Uri.EscapeDataString(outTradeNo), null, session, token);
        }

        public async Task ChangeContactAsync(Session session, string identifier, string password, string challengeId, string code, CancellationToken token)
        {
            RequireCurrentSession(session);
            await SendAsync<object>(challengeId == null ? "DELETE" : "PUT", "/v2/account/contacts",
                new { identifier, password, challengeId, code }, session, token).ConfigureAwait(false);
            MarkCodeUsed(identifier, challengeId);
        }

        public Task<AccountInfo> GetAccountAsync(Session session, CancellationToken token)
        {
            return SendAsync<AccountInfo>("GET", "/v2/account", null, session, token);
        }

        public async Task<Grant[]> GetGrantsAsync(Session session, string targetId, CancellationToken token)
        {
            var data = await SendAsync<GrantList>("GET", TargetPath(targetId) + "/requests", null, session, token).ConfigureAwait(false);
            return data.Requests ?? throw new InvalidDataException("Missing Cloud grant list.");
        }

        /// <summary>
        /// Reports a task reminder. <paramref name="withText"/> adds the title and text shown in the
        /// notification; Cloud versions before them reject unknown fields, so the caller retries without.
        /// </summary>
        internal Task ReportAsync(Session session, string targetId, CloudTaskOutbox.Notice notice, bool withText, CancellationToken token)
        {
            var body = new Dictionary<string, object>
            {
                { "eventId", notice.eventId }, { "sessionId", notice.sessionId }, { "kind", notice.kind },
                { "mode", notice.mode }, { "occurredAt", notice.occurredAt }
            };
            if (withText && !string.IsNullOrEmpty(notice.title)) body["title"] = notice.title;
            if (withText && !string.IsNullOrEmpty(notice.text)) body["text"] = notice.text;
            return SendAsync<object>("POST", TargetPath(targetId) + "/events", body, session, token);
        }

        public Task DecideAsync(Session session, string targetId, Grant grant, bool approve, IRemoteIdentityStore identity, CancellationToken token)
        {
            var requestId = Guid.ParseExact(grant.RequestId, "D").ToString("D");
            var device = grant.Device;
            var state = approve ? "approved" : "revoked";
            var signature = Sign(identity, "grant", _environment, session.AccountId, targetId, device.Id, requestId, device.SigningKey, device.AgreementKey, state);
            return SendAsync<object>("POST", TargetPath(targetId) + "/grants/" + Guid.ParseExact(device.Id, "D").ToString("D"),
                new { requestId, state, signature }, session, token);
        }

        public async Task<Ticket> GetTicketAsync(Session session, string targetId, CancellationToken token)
        {
            var ticket = await SendAsync<TicketResponse>("POST", "/v2/relay/tickets", new { targetId }, session, token).ConfigureAwait(false);
            if (ticket.Ticket == null || ticket.Ticket.Length != 43) throw new InvalidDataException("Invalid Cloud ticket.");
            return new Ticket { Value = ticket.Ticket, Url = ValidateEndpoint(ticket.RelayUrl, true) };
        }

        private Uri ValidateEndpoint(string value, bool socket)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != (socket ? "/v2/ws" : "/") ||
                (uri.Scheme != (socket ? "wss" : "https") && !(_environment == "development" && uri.Host == "127.0.0.1" && uri.Scheme == (socket ? "ws" : "http"))))
                throw new InvalidOperationException("The official Cloud endpoint has not been configured.");
            return uri;
        }

        internal async Task<T> SendAsync<T>(string method, string path, object body, Session session, CancellationToken token) where T : class
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            using (var request = new HttpRequestMessage(new HttpMethod(method), new Uri(ValidateEndpoint(_origin, false), path)))
            {
                request.Headers.Add("MyCodex-Protocol", "2");
                if (body != null) request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                if (session != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
                using (var response = await _http.SendAsync(request, token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        if ((int)response.StatusCode == 401 && session != null) RemoveSession(session);
                        string errorCode = null;
                        try { if (response.Content != null) errorCode = json.Deserialize<CloudErrorBody>(await response.Content.ReadAsStringAsync().ConfigureAwait(false))?.Error; }
                        catch (ArgumentException) { }
                        throw new CloudRequestException((int)response.StatusCode,errorCode);
                    }
                    if ((int)response.StatusCode == 204 || (typeof(T) == typeof(object) && (int)response.StatusCode == 201)) return null;
                    return json.Deserialize<T>(await response.Content.ReadAsStringAsync().ConfigureAwait(false))
                        ?? throw new InvalidDataException("Incomplete Cloud response.");
                }
            }
        }

        private static string TargetPath(string id) { return "/v2/targets/" + Guid.ParseExact(id, "D").ToString("D"); }

        private static string Sign(IRemoteIdentityStore store, params string[] fields)
        {
            foreach (var field in fields)
                if (string.IsNullOrEmpty(field) || field.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new InvalidDataException("Invalid Cloud signature field.");
            return SecureRemoteBase64Url.Encode(store.Sign(Encoding.UTF8.GetBytes("mycodex-cloud-v2\n" + string.Join("\n", fields))));
        }
    }

    public sealed class CloudRequestException : Exception
    {
        public CloudRequestException(int status, string code = null) : base("Cloud HTTP " + status) { Status = status; Code = code; }
        public string Code { get; private set; }
        public int Status { get; private set; }
    }
}
