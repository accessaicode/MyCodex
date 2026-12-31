using System.Threading;
using System.Threading.Tasks;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.Interfaces
{
    public interface IConfigurableScreenReaderService : IScreenReaderService
    {
        void ApplyConfig(AppConfigSnapshot snapshot);

        // Returns true only after a reader has accepted the navigation announcement.
        Task<bool> SpeakNavigationAsync(string text, CancellationToken cancellation);

        // Release tracked output without stopping a channel that another target may share.
        bool StopOwnedOutput();
    }
}
