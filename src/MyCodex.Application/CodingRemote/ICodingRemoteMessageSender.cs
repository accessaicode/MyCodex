using System.Threading;
using System.Threading.Tasks;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.CodingRemote
{
    public interface ICodingRemoteMessageSender
    {
        Task<CodingRemoteMessageSendResult> SendMessageAsync(CodingRemoteMessageSendRequest request, CancellationToken cancellationToken, AppStateSnapshot officeState = null);
    }
}
