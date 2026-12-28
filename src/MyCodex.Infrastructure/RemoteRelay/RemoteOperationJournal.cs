using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    internal sealed class RemoteOperationJournal
    {
        private readonly string _root;
        private DateTime _nextCleanup;
        private readonly object _gate = new object();
        public RemoteOperationJournal(string targetDirectory) { _root=Path.Combine(targetDirectory,"cloud-v2-operations"); }

        private sealed class Receipt { public string Fingerprint {get;set;} public RemoteRelayEvent Result {get;set;} }
        internal static bool IsMutation(string kind)
        {
            switch (kind) {
                case "coding.session.goal.set": case "office.session.goal.set":
                case "coding.session.goal.clear": case "office.session.goal.clear":
                case RemoteCommandTypes.CodingMessageSend: case RemoteCommandTypes.OfficeMessageSend:
                case RemoteCommandTypes.CodingSessionCreate: case RemoteCommandTypes.OfficeSessionCreate:
                case RemoteCommandTypes.ApprovalRespond: case RemoteCommandTypes.PlanExecutionRespond:
                case RemoteCommandTypes.ToolInputRespond: case RemoteCommandTypes.ToolInputCancel:
                case RemoteCommandTypes.HostProviderApply:return true;
                default:return false;
            }
        }
        private static object Sorted(object value)
        {
            if(value is IDictionary<string,object> obj)return new SortedDictionary<string,object>(obj.ToDictionary(k=>k.Key,k=>Sorted(k.Value)),StringComparer.Ordinal);
            if(value is IEnumerable list && !(value is string))return list.Cast<object>().Select(Sorted).ToArray();
            return value;
        }
        private static byte[] Digest(string value) {using(var sha=SHA256.Create())return sha.ComputeHash(Encoding.UTF8.GetBytes(value));}
        private static RemoteRelayEvent Error(RemoteRelayCommand c,string code)=>new RemoteRelayEvent{EventType=RemoteEventTypes.RemoteError,RequestId=c.RequestId,OperationId=c.OperationId,Payload=new Dictionary<string,object>{{"code",code},{"message",code}}};
        public async Task<RemoteRelayEvent> DispatchAsync(string account,RemoteRelayCommand c,Func<Task<RemoteRelayEvent>> execute)
        {
            if(!IsMutation(c.CommandType))return await execute().ConfigureAwait(false);
            var parts=(c.OperationId??"").Split('.');
            if(parts.Length!=3||parts[0]!="v2"||!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var issued)||!Guid.TryParseExact(parts[2],"N",out _))
                return Error(c,"operation_id_required");
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(issued<now-30L*86400||issued>now+300)return Error(c,"operation_expired");
            var json=new JavaScriptSerializer();
            var scope=Digest(account+"\n"+c.DeviceId+"\n"+c.OperationId);
            var path=Path.Combine(_root,SecureRemoteBase64Url.Encode(scope)+".receipt");
            var fingerprint=SecureRemoteBase64Url.Encode(Digest(c.CommandType+"\n"+json.Serialize(Sorted(c.Payload))));
            var receipt=new Receipt{Fingerprint=fingerprint};
            byte[] Protect(Receipt r)=>ProtectedData.Protect(Encoding.UTF8.GetBytes(json.Serialize(r)),scope,DataProtectionScope.CurrentUser);
            lock(_gate)
            {
                Directory.CreateDirectory(_root);
                if(DateTime.UtcNow>=_nextCleanup)
                {
                    _nextCleanup=DateTime.UtcNow.AddHours(12);
                    foreach(var old in Directory.EnumerateFiles(_root,"*.receipt"))
                        if(File.GetLastWriteTimeUtc(old)<DateTime.UtcNow.AddDays(-32))File.Delete(old);
                }
                if(File.Exists(path))
                {
                    Receipt saved;
                    try{var clear=ProtectedData.Unprotect(File.ReadAllBytes(path),scope,DataProtectionScope.CurrentUser);
                        try{saved=json.Deserialize<Receipt>(Encoding.UTF8.GetString(clear));}finally{Array.Clear(clear,0,clear.Length);}}
                    catch(CryptographicException){return Error(c,"operation_outcome_unknown");}
                    if(saved?.Fingerprint!=fingerprint)return Error(c,"operation_conflict");
                    if(saved.Result==null)return Error(c,"operation_outcome_unknown");
                    var result=saved.Result;
                    if(result.Payload!=null&&result.Payload.TryGetValue("requestId",out var oldId)&&Equals(oldId,result.RequestId))result.Payload["requestId"]=c.RequestId;
                    result.RequestId=c.RequestId;return result;
                }
                var marker=Protect(receipt);
                using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(marker,0,marker.Length);f.Flush(true);}
            }
            receipt.Result=await execute().ConfigureAwait(false);
            var bytes=Protect(receipt);
            lock(_gate){AtomicFileWriter.Write(path,f=>f.Write(bytes,0,bytes.Length));}
            return receipt.Result;
        }
    }
}
