using System.Threading.Tasks;
using MyCodex.Domain.Entities;

namespace MyCodex.Application.Interfaces
{
    public interface IAppStateStore
    {
        AppStateSnapshot Load();

        void Save(AppStateSnapshot snapshot);
    }

    public interface IRuntimeConfigAppStateStore : IAppStateStore
    {
        AppStateSnapshot Load(AppConfigSnapshot appConfig);

        void Save(AppStateSnapshot snapshot, AppConfigSnapshot appConfig);

        void SaveMessageActivity(ChatSession session);

        AppStateSnapshot UpdateOfficeWorkspaces(AppConfigSnapshot config, System.Func<AppStateSnapshot, bool> update);

        // Returns the newer stored state on a revision conflict, null after a successful write.
        Task<AppStateSnapshot> SaveAsync(AppStateSnapshot snapshot, AppConfigSnapshot runtime);
    }
}
