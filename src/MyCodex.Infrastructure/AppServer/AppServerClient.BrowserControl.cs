using System;
using System.Threading.Tasks;
using MyCodex.Application.Interfaces;
using MyCodex.Infrastructure.BrowserUse;

namespace MyCodex.Infrastructure.AppServer
{
    public partial class AppServerClient : IBrowserControlRuntime
    {
        public IDisposable BeginBrowserControlSetup(string marketplaceRoot)
        {
            return AppServerBrowserSetupScope.Enter(this, marketplaceRoot);
        }

        public Task RevokeBrowserControlAsync()
        {
            BrowserUseSessionManager manager;
            lock (_syncRoot) manager = _browserUse;
            return manager == null ? Task.CompletedTask : manager.RevokeBrowserAsync();
        }
    }
}
