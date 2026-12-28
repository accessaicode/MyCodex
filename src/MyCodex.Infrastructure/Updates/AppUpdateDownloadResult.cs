namespace MyCodex.Infrastructure.Updates
{
    public sealed class AppUpdateDownloadResult
    {
        internal AppUpdateDownloadResult(string path, string version, UpdateAssetReference asset)
        {
            InstallerPath = path;
            Version = version;
            Size = asset.Size;
            Sha256 = asset.Sha256;
        }

        public string InstallerPath { get; }
        public string Version { get; }
        internal long? Size { get; }
        internal string Sha256 { get; }
    }
}
