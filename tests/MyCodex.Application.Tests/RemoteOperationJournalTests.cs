using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.RemoteRelay;
using NUnit.Framework;

namespace MyCodex.Application.Tests
{
    [TestFixture]
    public sealed class RemoteOperationJournalTests
    {
        [TestCase("coding.session.goal.set")]
        [TestCase("office.session.goal.set")]
        [TestCase("coding.session.goal.clear")]
        [TestCase("office.session.goal.clear")]
        [TestCase(RemoteCommandTypes.CodingMessageSend)]
        [TestCase(RemoteCommandTypes.OfficeSessionCreate)]
        [TestCase(RemoteCommandTypes.ApprovalRespond)]
        [TestCase(RemoteCommandTypes.HostProviderApply)]
        public async Task LostReplyAfterExecutionIsReplayedAcrossHostRestart(string kind)
        {
            string dir=Path.Combine(TestContext.CurrentContext.WorkDirectory,Guid.NewGuid().ToString("N"));
            try
            {
                var c=new RemoteRelayCommand{CommandType=kind,DeviceId="qa",RequestId="attempt1",OperationId="v2."+DateTimeOffset.UtcNow.ToUnixTimeSeconds()+"."+Guid.NewGuid().ToString("N"),
                    Payload=new Dictionary<string,object>{{"text","synthetic request"}}};
                int runs=0;
                Func<Task<RemoteRelayEvent>> execute=()=>{runs++;return Task.FromResult(new RemoteRelayEvent{EventType="ok",OperationId=c.OperationId,RequestId=c.RequestId});};
                await new RemoteOperationJournal(dir).DispatchAsync("account",c,execute);
                c.RequestId="attempt2";
                var replay=await new RemoteOperationJournal(dir).DispatchAsync("account",c,execute);
                Assert.That(runs,Is.EqualTo(1));Assert.That(replay.RequestId,Is.EqualTo("attempt2"));Assert.That(replay.EventType,Is.EqualTo("ok"));
                c.Payload["text"]="different";
                var conflict=await new RemoteOperationJournal(dir).DispatchAsync("account",c,execute);
                Assert.That(conflict.Payload["code"],Is.EqualTo("operation_conflict"));Assert.That(runs,Is.EqualTo(1));
                c.OperationId="v2."+DateTimeOffset.UtcNow.ToUnixTimeSeconds()+"."+Guid.NewGuid().ToString("N");
                Assert.ThrowsAsync<IOException>(async()=>await new RemoteOperationJournal(dir).DispatchAsync("account",c,()=>throw new IOException("synthetic interruption")));
                var unknown=await new RemoteOperationJournal(dir).DispatchAsync("account",c,execute);
                Assert.That(unknown.Payload["code"],Is.EqualTo("operation_outcome_unknown"));Assert.That(runs,Is.EqualTo(1));
            }
            finally {if(Directory.Exists(dir))Directory.Delete(dir,true);}
        }
    }
}
