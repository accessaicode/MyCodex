using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Infrastructure.AuthenticationCenter;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed partial class OfficialVault
    {
        public sealed class LocalEntry
        {
            public string Type {get;set;}
            public string Id {get;set;}
            public string Name {get;set;}
            public string Kind {get;set;}
            public string BaseUrl {get;set;}
            public string Version {get;set;}
            public override string ToString() => Name + " (" + Kind + ")";
        }
        public sealed class LocalList { public bool SupportsSyncAll {get;set;} public string Target {get;set;} public LocalEntry[] Entries {get;set;} }
        public sealed class Link
        {
            public string EntryId {get;set;}
            public long Version {get;set;}
            public string LocalVersion {get;set;}
            public bool Automatic {get;set;}
            public bool Excluded {get;set;}
            public bool LocalOnly {get;set;}
            public bool RemovedBySync {get;set;}
            public string Endpoint {get;set;}
        }
        private sealed class WriteResult { public long Version {get;set;} }
        private static Dictionary<string,object> Fields() => new Dictionary<string,object>();
        private static T ConvertResult<T>(object value)
        {
            var json=new JavaScriptSerializer();return json.Deserialize<T>(json.Serialize(value));
        }
        public async Task<LocalList> LocalEntriesAsync(AuthenticationCenterClient auth,CancellationToken token)
        {
            var list = ConvertResult<LocalList>(await auth.VaultRequestAsync("list",Fields(),token).ConfigureAwait(false));
            // Older authentication hosts still list OAuth accounts.
            list.Entries = list.Entries.Where(item => item?.Type == "apiKey").ToArray();
            return list;
        }
        private string LinkFile(string target,LocalEntry item, bool legacy = false, bool unbound = false)
        {
            var text=VaultCrypto.Context("link",_session.AccountId,Current.VaultId,target,item.Type,item.Id);
            if (!legacy && _targetDirectory != null) text += "\n" + _targetDirectory;
            if (!legacy && !unbound && _binding.Length != 0) text += "\n" + _binding;
            using(var sha=SHA256.Create())
                return System.IO.Path.Combine(_cloud.AccountDirectory(_session.AccountId),"vault-links",
                    VaultCrypto.Encode(sha.ComputeHash(Encoding.UTF8.GetBytes(text)))+".json");
        }
        public Link GetLink(string target,LocalEntry item)
        {
            var file=LinkFile(target,item);
            if (!File.Exists(file) && !AllEnabled && _binding.Length == 0) file = LinkFile(target,item,true);
            return File.Exists(file)?new JavaScriptSerializer().Deserialize<Link>(File.ReadAllText(file)):null;
        }
        // Old links predate host isolation. They can block an upload, never authorize a local deletion.
        private Entry PreviousDeletion(string target, LocalEntry row, IDictionary<string, Entry> entries)
        {
            foreach (var file in new[] { LinkFile(target, row, true), LinkFile(target, row, unbound: true) })
            {
                if (!File.Exists(file)) continue;
                var previous = new JavaScriptSerializer().Deserialize<Link>(File.ReadAllText(file));
                if (previous?.EntryId != null && entries.TryGetValue(previous.EntryId, out var deleted) && deleted.Deleted)
                    return deleted;
            }
            return null;
        }

        private bool LegacySubscription(string target, LocalEntry item, string entryId)
        {
            if (_binding.Length != 0) return false;
            var file = LinkFile(target, item, true);
            if (!File.Exists(file)) return false;
            var saved = new JavaScriptSerializer().Deserialize<Link>(File.ReadAllText(file));
            return saved?.EntryId == entryId && saved.Automatic;
        }

        private Task RemoveLocalAsync(AuthenticationCenterClient auth, string target, LocalEntry item, CancellationToken token)
        {
            _cloud.RequireCurrentSession(_session);
            return auth.VaultRequestAsync("removeLocal", new Dictionary<string, object> {
                { "target", target }, { "providerId", item.Id }, { "expectedVersion", item.Version }
            }, token);
        }

        private void SaveLink(string target,LocalEntry item,Link link) =>
            AtomicFileWriter.WriteText(LinkFile(target,item),new JavaScriptSerializer().Serialize(link));
        private IDictionary<string,object> TransferFields(string target,string id,long version,byte[] key)
        {
            if (!Trusted) throw new CloudRequestException(403);
            return new Dictionary<string,object> { { "target",target },{ "context",Context("entry",id,version) },{ "entryKey",VaultCrypto.Encode(key) } };
        }
        private IDictionary<string,object> ReadFields(string target,Entry item)
        {
            var key = VaultCrypto.Unwrap(_identity,item.DeviceWrap,Context("item-key",item.Id,item.Version,_keys.AgreementPublicKey));
            try { return TransferFields(target,item.Id,item.Version,key); }
            finally { VaultCrypto.Clear(key); }
        }
        public void Pause(string target,LocalEntry item, bool removedFromCloud = false)
        {
            var link=GetLink(target,item);
            if(link!=null){link.Automatic=false;link.Excluded=removedFromCloud;SaveLink(target,item,link);}
        }
        public async Task PushAsync(AuthenticationCenterClient auth,string target,LocalEntry item,bool automatic,CancellationToken token,Entry confirmedRemote = null, Link destination = null)
        {
            if (item?.Type != "apiKey") throw new NotSupportedException();
            var link=destination ?? GetLink(target,item);
            if (link == null) link = new Link { EntryId = Guid.NewGuid().ToString("D") };
            if (confirmedRemote != null && (confirmedRemote.Deleted || confirmedRemote.Id != link.EntryId))
                throw new CloudRequestException(409);
            var expectedVersion = confirmedRemote?.Version ?? link.Version;
            var key = VaultCrypto.Random(32);
            IDictionary<string,object> fields;
            string wrappedKey;
            try
            {
                fields = TransferFields(target,link.EntryId,expectedVersion+1,key);
                wrappedKey = VaultCrypto.Wrap(key,Current.EscrowKey,Context("item-key",link.EntryId,expectedVersion+1,Current.EscrowKey));
            }
            finally { VaultCrypto.Clear(key); }
            fields["type"]=item.Type;fields["id"]=item.Id;fields["expectedVersion"]=item.Version;
            var result=await auth.VaultRequestAsync("export",fields,token).ConfigureAwait(false);
            if (link.Version == 0) SaveLink(target, item, link);
            var saved=await Request<WriteResult>("write",new { Current.VaultId,link.EntryId,
                expectedVersion,wrappedKey,ciphertext=(string)result["ciphertext"] },token).ConfigureAwait(false);
            link.Version=saved.Version;link.LocalVersion=item.Version;link.Automatic=automatic;link.Excluded=false;link.LocalOnly=false;link.RemovedBySync=false;
            if(result.TryGetValue("baseUrl",out var endpoint))link.Endpoint=endpoint as string;
            SaveLink(target,item,link);
        }
        public async Task<IDictionary<string,object>> InspectAsync(AuthenticationCenterClient auth,string target,Entry item,bool preflight,CancellationToken token)
        {
            var fields=ReadFields(target,item);fields["ciphertext"]=item.Ciphertext;
            return await auth.VaultRequestAsync(preflight?"preflight":"describe",fields,token).ConfigureAwait(false);
        }
        public async Task RestoreAsync(AuthenticationCenterClient auth,string target,Entry item,IDictionary<string,object> preview,bool automatic,CancellationToken token, bool backgroundSync = false)
        {
            if (!preview.TryGetValue("type", out var type) || !Equals(type, "apiKey")) throw new NotSupportedException();
            var fields=ReadFields(target,item);fields["ciphertext"]=item.Ciphertext;
            fields["expectedVersion"]=preview.TryGetValue("expectedVersion",out var version)?version:null;
            _cloud.RequireCurrentSession(_session);
            if (backgroundSync) fields["backgroundSync"] = true;
            IDictionary<string, object> result = null;
            try { result = await auth.VaultRequestAsync("import", fields, token).ConfigureAwait(false); }
            catch (MyCodex.Application.Interfaces.AuthenticationCenterException e) when (e.Code == "runtime_busy" && _applyLive != null)
            {
                await _applyLive(async () =>
                {
                    token.ThrowIfCancellationRequested();
                    _cloud.RequireCurrentSession(_session);
                    fields["allowLiveUpdate"] = true;
                    result = await auth.VaultRequestAsync("import", fields, token).ConfigureAwait(false);
                    return Equals(result["globalApplied"], true);
                }).ConfigureAwait(false);
            }
            var row=new LocalEntry{Type=(string)preview["type"],Id=(string)preview["id"]};
            SaveLink(target,row,new Link{EntryId=item.Id,Version=item.Version,LocalVersion=result.TryGetValue("version",out var after)?after as string:null,
                Endpoint=preview.TryGetValue("baseUrl",out var url)?url as string:null,Automatic=automatic});
        }
        public Task RemoveAsync(Entry item,CancellationToken token, bool everywhere = false) =>
            Request<WriteResult>(everywhere ? "removeEverywhere" : "remove",new { Current.VaultId,entryId=item.Id,expectedVersion=item.Version },token);

        // Poll only after opt-in for this target. Concurrent edits leave both versions for an explicit restore.
        public async Task SyncSelectedAsync(AuthenticationCenterClient auth,CancellationToken token)
        {
            var snap=await SnapshotAsync(token).ConfigureAwait(false);
            if (ReadOnly) return;
            var local=await LocalEntriesAsync(auth,token).ConfigureAwait(false);
            foreach(var row in local.Entries)
            {
                var link=GetLink(local.Target,row);
                if(link==null||!link.Automatic)continue;
                var remote=snap.Entries.SingleOrDefault(e=>e.Id==link.EntryId);
                while (remote?.Deleted == true && !remote.RemoveFromTargets)
                {
                    var next = ReplacementId(remote.Id);
                    var replacement = snap.Entries.SingleOrDefault(e => e.Id == next);
                    if (replacement == null) break;
                    remote = replacement;
                }
                if (remote == null || remote.Deleted)
                {
                    if (remote?.Deleted == true && !remote.RemoveFromTargets) continue;
                    if (remote?.RemoveFromTargets == true && local.SupportsSyncAll)
                    {
                        if (row.Version == link.LocalVersion && File.Exists(LinkFile(local.Target, row)))
                            try { await RemoveLocalAsync(auth,local.Target,row,token).ConfigureAwait(false); }
                            catch (MyCodex.Application.Interfaces.AuthenticationCenterException) { continue; }
                    }
                    Pause(local.Target,row,remote?.Deleted == true);
                    continue;
                }
                var edited=row.Version!=link.LocalVersion;
                if(remote.Id == link.EntryId && remote.Version==link.Version)
                {
                    if(edited)await PushAsync(auth,local.Target,row,true,token).ConfigureAwait(false);
                    continue;
                }
                if(edited)continue;
                var preview=await InspectAsync(auth,local.Target,remote,true,token).ConfigureAwait(false);
                if(!Equals(preview["id"],row.Id)||!Equals(preview["expectedVersion"],row.Version)||!preview.TryGetValue("baseUrl",out var url)||!Equals(url,link.Endpoint))continue;
                await RestoreAsync(auth,local.Target,remote,preview,true,token,true).ConfigureAwait(false);
            }
        }
    }
}
