using System.Linq;
using System.Reflection;
using MyCodex.Infrastructure.Persistence;
using MyCodex.Infrastructure.RemoteRelay;

namespace MyCodex.WinForms
{
    internal static class OfficialCloudOrigin
    {
        internal static OfficialCloudClient CreateClient(AppConfigService paths)
        {
            var origin = typeof(OfficialCloudOrigin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(item => item.Key == "MyCodexCloudApiOrigin")?.Value;
            if (paths.IsDevelopmentChannel && string.IsNullOrWhiteSpace(origin))
                origin = "http://127.0.0.1:2018";
            return new OfficialCloudClient(paths.GetSharedDataDirectory(), origin, paths.IsDevelopmentChannel);
        }
    }
}
