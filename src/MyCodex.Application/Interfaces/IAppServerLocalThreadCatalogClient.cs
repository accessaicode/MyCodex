using System.Collections.Generic;
using System.Threading.Tasks;

namespace MyCodex.Application.Interfaces
{
    public interface IAppServerLocalThreadCatalogClient
    {
        Task<bool> ConfirmThreadMissingAsync(string threadId, string sessionPath);

        Task<IReadOnlyList<string>> ListLocalCodexHomePathsForThreadScanAsync();
    }
}
