using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed partial class OfficialVault
    {
        public sealed class SyncIssue
        {
            public string Name, Reason, LocalId, RemoteId, LocalVersion, LocalEndpoint, RemoteEndpoint;
            public long RemoteVersion;
            public bool CanChoose;
        }

        public sealed class SyncReport
        {
            public string VaultId, Target, CompletedUtc;
            public bool RetryPending;
            public int Uploaded, Downloaded, Removed, Unchanged;
            public List<SyncIssue> Issues = new List<SyncIssue>();
        }

        private sealed class RemoteApi
        {
            public Entry Entry;
            public string Id, Name;
        }

        private string Scope
        {
            get
            {
                var value = _cloud.VaultSyncScope(_targetDirectory, _session);
                if (value == null || !value.StartsWith(_binding, StringComparison.Ordinal)) return null;
                return _binding.Length == 0 && value.StartsWith("ssh:", StringComparison.Ordinal) ? null : value.Substring(_binding.Length);
            }
        }
        private string AllScope(string target) => Current.VaultId + "\n" + target;
        public bool AllEnabled => Current != null && Scope?.StartsWith(Current.VaultId + "\n", StringComparison.Ordinal) == true;
        private string ReportPath => Path.Combine(_targetDirectory, "vault-sync-result.json");

        public bool SyncEnabled => Scope != null;
        public void UseSelectedMode() => _cloud.SetVaultSyncScope(_targetDirectory, _session, _binding);
        public void SetSelectedSync(bool enabled)
        {
            if (!enabled || !AllEnabled) _cloud.SetVaultSyncScope(_targetDirectory, _session, enabled ? _binding : null);
        }

        public async Task EnableAllAsync(AuthenticationCenterClient auth, CancellationToken token)
        {
            if (!Trusted || ReadOnly) throw new CloudRequestException(403);
            var list = await LocalEntriesAsync(auth, token).ConfigureAwait(false);
            CheckBulkSupport(list);
            _cloud.SetVaultSyncScope(_targetDirectory, _session, _binding + AllScope(list.Target));
        }

        private static void CheckBulkSupport(LocalList list)
        {
            if (!list.SupportsSyncAll || string.IsNullOrWhiteSpace(list.Target))
                throw new AuthenticationCenterException("vault_backend_update_required");
        }

        public SyncReport LastReport()
        {
            if (!AllEnabled || !File.Exists(ReportPath)) return null;
            var report = new JavaScriptSerializer().Deserialize<SyncReport>(File.ReadAllText(ReportPath));
            return report?.VaultId == Current.VaultId && report.Target != null && Scope == AllScope(report.Target) ? report : null;
        }

        public string ReplacementId(string deletedId) => NewCloudId(deletedId, "replacement-id");

        private string NewCloudId(string providerId, string purpose = "provider-id")
        {
            // Two offline targets introducing the same provider compete on a single version-zero write.
            using (var hash = SHA256.Create())
                return new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes(VaultCrypto.Context(purpose, Current.VaultId, providerId))).Take(16).ToArray()).ToString("D");
        }

        private void RequireBulkScope(string target)
        {
            _cloud.RequireCurrentSession(_session);
            if (!Trusted || ReadOnly) throw new CloudRequestException(403);
            if (Scope != AllScope(target)) throw new CloudRequestException(409, "vault_scope_changed");
        }

        public async Task SyncAutomaticAsync(AuthenticationCenterClient auth, CancellationToken token)
        {
            var scope = Scope;
            if (scope == null) return;
            if (scope == "") { await SyncSelectedAsync(auth, token).ConfigureAwait(false); return; }
            try { await SyncAllAsync(auth, token).ConfigureAwait(false); }
            catch (Exception) when (!token.IsCancellationRequested && Scope == scope)
            {
                var parts = scope.Split('\n');
                if (parts.Length == 2)
                {
                    var previous = File.Exists(ReportPath) ? new JavaScriptSerializer().Deserialize<SyncReport>(File.ReadAllText(ReportPath)) : null;
                    var report = previous?.VaultId == parts[0] && previous.Target == parts[1] ? previous : null;
                    report = report ?? new SyncReport { VaultId = parts[0], Target = parts[1] };
                    report.RetryPending = true;
                    _cloud.RequireCurrentSession(_session);
                    AtomicFileWriter.WriteText(ReportPath, new JavaScriptSerializer().Serialize(report));
                }
                throw;
            }
        }

        public async Task<SyncReport> SyncAllAsync(AuthenticationCenterClient auth, CancellationToken token)
        {
            var snapshot = await SnapshotAsync(token).ConfigureAwait(false);
            var local = await LocalEntriesAsync(auth, token).ConfigureAwait(false);
            CheckBulkSupport(local);
            RequireBulkScope(local.Target);
            var report = new SyncReport { VaultId = Current.VaultId, Target = local.Target };
            var byId = local.Entries.ToDictionary(item => item.Id, StringComparer.Ordinal);
            var links = local.Entries.ToDictionary(item => item.Id, item => GetLink(local.Target, item), StringComparer.Ordinal);
            var known = local.Entries.Where(item => links[item.Id]?.EntryId != null)
                .ToLookup(item => links[item.Id].EntryId, StringComparer.Ordinal);
            var byCloudId = snapshot.Entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
            var remote = new List<RemoteApi>();
            bool complete = true;
            foreach (var entry in snapshot.Entries.Where(item => !item.Deleted))
            {
                token.ThrowIfCancellationRequested();
                var linked = known[entry.Id].FirstOrDefault(item => links[item.Id].Version == entry.Version);
                if (linked != null)
                    remote.Add(new RemoteApi { Entry = entry, Id = linked.Id, Name = linked.Name });
                else
                {
                    try
                    {
                        var desc = await InspectAsync(auth, local.Target, entry, false, token).ConfigureAwait(false);
                        if (Equals(desc["type"], "apiKey"))
                            remote.Add(new RemoteApi { Entry = entry, Id = (string)desc["id"], Name = (string)desc["name"] });
                    }
                    catch (Exception e) when (IsItemError(e))
                    {
                        complete = false;
                        report.Issues.Add(new SyncIssue { Name = entry.Id, Reason = "unreadable" });
                    }
                }
            }

            var remoteById = remote.ToLookup(item => item.Id, StringComparer.Ordinal);
            var names = local.Entries.Select(item => new { item.Name, item.Id })
                .Concat(remote.Select(item => new { item.Name, item.Id })).ToLookup(item => item.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var id in byId.Keys.Union(remoteById.Select(g => g.Key), StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                RequireBulkScope(local.Target);
                byId.TryGetValue(id, out var row);
                var peers = remoteById[id];
                var peer = peers.FirstOrDefault();
                var link = row != null ? links[id] : GetLink(local.Target, new LocalEntry { Type = "apiKey", Id = id });
                byCloudId.TryGetValue(link?.EntryId ?? NewCloudId(id), out var previous);
                if (previous == null && link == null && row != null && peer == null)
                    previous = PreviousDeletion(local.Target, row, byCloudId);
                if (link?.Excluded == true && (link.LocalOnly || peer == null || previous?.Deleted != true || previous.RemoveFromTargets)) continue;
                var entry = peer?.Entry ?? previous;
                if (previous?.Deleted == true && peer != null && link != null)
                {
                    if (row == null && !link.RemovedBySync) continue;
                    // Versions are relative to one cloud ID. Never compare version 1 of two generations.
                    link = new Link { EntryId = entry.Id, LocalVersion = link.LocalVersion, Endpoint = link.Endpoint,
                        Automatic = link.Automatic };
                }
                var issue = new SyncIssue { Name = row?.Name ?? peer?.Name ?? id, LocalId = id, LocalVersion = row?.Version,
                    RemoteId = entry?.Id, RemoteVersion = entry?.Version ?? 0, LocalEndpoint = row?.BaseUrl };
                try
                {
                    if (entry?.Deleted == true)
                    {
                        if (row != null && link?.EntryId == entry.Id && entry.RemoveFromTargets)
                        {
                            if (row.Version != link.LocalVersion) issue.Reason = "deletedEdited";
                            else
                            {
                                await RemoveLocalAsync(auth, local.Target, row, token).ConfigureAwait(false);
                                link.RemovedBySync = true;
                                SaveLink(local.Target, row, link);
                                report.Removed++;
                            }
                        }
                        else if (link != null && row != null && !link.Excluded) Pause(local.Target, row, true);
                        else if (row != null) issue.Reason = "deletedEdited";
                    }
                    else if (peer == null && entry != null)
                        continue; // The encrypted record could not be identified. Leave its local copy untouched.
                    else if (peers.Skip(1).Any() || (peer != null && link?.EntryId != null && link.Version > 0 && link.EntryId != peer.Entry.Id))
                        issue.Reason = "duplicate";
                    else if (link?.Version > 0 && row == null)
                        continue; // Removed on this target. Only an explicit restore should put it back.
                    else if ((link == null || link.Version == 0) && names[issue.Name].Any(other => other.Id != id))
                        issue.Reason = "sameName";
                    else if (entry == null && row != null)
                    {
                        if (!complete || link?.Version > 0) issue.Reason = "incomplete";
                        else
                        {
                            var destination = link ?? new Link { EntryId = NewCloudId(id) };
                            await PushAsync(auth, local.Target, row, destination.Automatic, token, destination: destination).ConfigureAwait(false);
                            report.Uploaded++;
                        }
                    }
                    else if (row != null && link?.Version == entry.Version && link.LocalVersion == row.Version)
                        report.Unchanged++;
                    else
                        await MergeAsync(auth, local.Target, row, entry, link, issue, report, token).ConfigureAwait(false);
                }
                catch (AuthenticationCenterException e) when (e.Code == "provider_in_use") { issue.Reason = "inUse"; }
                catch (AuthenticationCenterException e) when (e.Code == "invalid_base_url") { issue.Reason = "endpoint"; }
                catch (CloudRequestException e) when (e.Status == 413) { issue.Reason = "quota"; }
                catch (Exception e) when (IsItemError(e)) { issue.Reason = "retry"; }
                if (issue.Reason != null) report.Issues.Add(issue);
            }
            RequireBulkScope(local.Target);
            report.CompletedUtc = DateTime.UtcNow.ToString("o");
            AtomicFileWriter.WriteText(ReportPath, new JavaScriptSerializer().Serialize(report));
            return report;
        }

        private static bool IsItemError(Exception e) => e is AuthenticationCenterException || e is CryptographicException ||
            e is CloudRequestException cloud && (cloud.Status == 409 || cloud.Status == 413);

        private async Task MergeAsync(AuthenticationCenterClient auth, string target, LocalEntry row, Entry entry,
            Link link, SyncIssue issue, SyncReport report, CancellationToken token)
        {
            var preview = await InspectAsync(auth, target, entry, true, token).ConfigureAwait(false);
            var expected = (string)preview["expectedVersion"];
            issue.RemoteEndpoint = (string)preview["baseUrl"];
            if (!Equals(preview["type"], "apiKey") || !Equals(preview["id"], issue.LocalId) || expected != (row?.Version ?? ""))
            { issue.Reason = "retry"; return; }
            if (row != null && Equals(preview["matchesLocal"], true))
            {
                SaveLink(target, row, new Link { EntryId = entry.Id, Version = entry.Version, LocalVersion = row.Version,
                    Endpoint = issue.RemoteEndpoint, Automatic = link?.Automatic ?? LegacySubscription(target, row, entry.Id) });
                report.Unchanged++;
            }
            else if (row == null || link != null && row.Version == link.LocalVersion && link.Endpoint == issue.RemoteEndpoint)
            {
                await RestoreAsync(auth, target, entry, preview, link?.Automatic == true, token, true).ConfigureAwait(false);
                report.Downloaded++;
            }
            else if (link?.Version == entry.Version && row.BaseUrl == link.Endpoint && issue.RemoteEndpoint == link.Endpoint)
            {
                await PushAsync(auth, target, row, link.Automatic, token).ConfigureAwait(false);
                report.Uploaded++;
            }
            else
            {
                issue.Reason = "conflict";
                issue.CanChoose = true;
            }
        }

        public async Task ResolveAsync(AuthenticationCenterClient auth, SyncReport report, SyncIssue issue, bool keepLocal, CancellationToken token)
        {
            if (!issue.CanChoose && !(keepLocal && issue.Reason == "deletedEdited")) throw new InvalidOperationException();
            var snapshot = await SnapshotAsync(token).ConfigureAwait(false);
            var local = await LocalEntriesAsync(auth, token).ConfigureAwait(false);
            RequireBulkScope(local.Target);
            var row = local.Entries.SingleOrDefault(item => item.Id == issue.LocalId);
            var entry = snapshot.Entries.SingleOrDefault(item => item.Id == issue.RemoteId);
            if (Current.VaultId != report.VaultId || local.Target != report.Target || row == null || row.Version != issue.LocalVersion ||
                entry == null || entry.Version != issue.RemoteVersion) throw new CloudRequestException(409);
            if (entry.Deleted)
            {
                if (issue.Reason != "deletedEdited" || !keepLocal) throw new CloudRequestException(409);
                var retained = GetLink(local.Target, row) ?? new Link { EntryId = entry.Id };
                retained.Excluded = true;
                retained.LocalOnly = true;
                retained.Automatic = false;
                SaveLink(local.Target, row, retained);
                return;
            }
            var preview = await InspectAsync(auth, local.Target, entry, true, token).ConfigureAwait(false);
            if (!Equals(preview["id"], row.Id) || !Equals(preview["expectedVersion"], row.Version) || !Equals(preview["type"], "apiKey"))
                throw new CloudRequestException(409);
            var link = GetLink(local.Target, row);
            if (link?.EntryId != entry.Id || link.Version == 0) link = new Link { EntryId = entry.Id, Automatic = link?.Automatic == true };
            if (keepLocal) await PushAsync(auth, local.Target, row, link.Automatic, token, entry, link).ConfigureAwait(false);
            else await RestoreAsync(auth, local.Target, entry, preview, link.Automatic, token, true).ConfigureAwait(false);
        }
    }
}
