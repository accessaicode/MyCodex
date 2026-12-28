using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Web.Script.Serialization;
using MyCodex.Application.RemoteRelay;
using MyCodex.Infrastructure.Persistence;

namespace MyCodex.Infrastructure.RemoteRelay
{
    public sealed class JsonRemoteBindingStore : IRemoteBindingStore
    {
        private const int CurrentVersion = 1;
        private readonly object _sync = new object();
        private readonly string _filePath;
        private readonly DataContractJsonSerializer _serializer =
            new DataContractJsonSerializer(typeof(BindingFile));

        public JsonRemoteBindingStore(string filePath)
        {
            _filePath = string.IsNullOrWhiteSpace(filePath)
                ? throw new ArgumentException("A binding file path is required.", nameof(filePath))
                : Path.GetFullPath(filePath);
        }

        public IReadOnlyList<RemoteDeviceBinding> ListActive(string tenantId, string hostId)
        {
            lock (_sync)
            {
                return Load().Bindings
                    .Where(item =>
                        item.State == RemoteBindingState.Active &&
                        string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                        string.Equals(item.HostId, hostId, StringComparison.Ordinal))
                    .OrderBy(item => item.DeviceId, StringComparer.Ordinal)
                    .ToList();
            }
        }

        public RemoteDeviceBinding FindActive(string tenantId, string hostId, string deviceId)
        {
            lock (_sync)
            {
                return Load().Bindings.FirstOrDefault(item =>
                    item.State == RemoteBindingState.Active &&
                    string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                    string.Equals(item.HostId, hostId, StringComparison.Ordinal) &&
                    string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal));
            }
        }

        // Persist the keys shown to the user, scoped to the specific Cloud grant.
        public void ApproveCloudGrant(string accountId, string targetId, OfficialCloudClient.Grant grant)
        {
            if (grant.BindingVersion <= 0 || grant.Device.Role != "controller") throw new InvalidDataException("Invalid Cloud grant.");
            lock (_sync)
            {
                var file = Load();
                var history = file.Bindings.Where(item => item.TenantId == accountId && item.HostId == targetId && item.DeviceId == grant.Device.Id).ToList();
                if (history.Any(item => item.DeviceSigningPublicKey != grant.Device.SigningKey ||
                    item.DeviceAgreementPublicKey != grant.Device.AgreementKey || item.BindingVersion > grant.BindingVersion))
                    throw new InvalidDataException("Device identity or grant version changed.");
                var existing = history.FirstOrDefault(item => item.ClaimId == grant.RequestId);
                if (existing != null)
                {
                    if (existing.State != RemoteBindingState.Active || existing.BindingVersion != grant.BindingVersion)
                        throw new InvalidDataException("Cloud grant was revoked.");
                    return;
                }
                foreach (var previous in history) previous.State = RemoteBindingState.Revoked;
                file.Bindings.Add(new RemoteDeviceBinding
                {
                    ClaimId = grant.RequestId, TenantId = accountId, HostId = targetId, DeviceId = grant.Device.Id,
                    DeviceName = grant.Device.Name, Platform = grant.Device.Platform, DeviceKeyVersion = 1,
                    DeviceAgreementPublicKey = grant.Device.AgreementKey, DeviceSigningPublicKey = grant.Device.SigningKey,
                    BindingVersion = grant.BindingVersion, State = RemoteBindingState.Active
                });
                Save(file);
            }
        }

        public void Revoke(string tenantId, string hostId, string deviceId)
        {
            lock (_sync)
            {
                var file = Load();
                foreach (var binding in file.Bindings.Where(item =>
                    string.Equals(item.TenantId, tenantId, StringComparison.Ordinal) &&
                    string.Equals(item.HostId, hostId, StringComparison.Ordinal) &&
                    string.Equals(item.DeviceId, deviceId, StringComparison.Ordinal)))
                {
                    binding.State = RemoteBindingState.Revoked;
                }

                Save(file);
            }
        }

        private BindingFile Load()
        {
            if (!File.Exists(_filePath))
            {
                return NewFile();
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                var root = new JavaScriptSerializer().DeserializeObject(json) as IDictionary<string, object>;
                object versionValue;
                if (root == null ||
                    !root.TryGetValue("version", out versionValue) ||
                    (!(versionValue is int) && !(versionValue is long)))
                {
                    throw new InvalidOperationException("The remote binding file is invalid.");
                }

                var storedVersion = versionValue is int ? (int)versionValue : (long)versionValue;
                if (storedVersion != CurrentVersion)
                {
                    return NewFile();
                }

                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    var file = _serializer.ReadObject(stream) as BindingFile;
                    if (file == null)
                    {
                        throw new InvalidOperationException("The remote binding file is invalid.");
                    }

                    if (file.Bindings == null)
                    {
                        throw new InvalidOperationException("The remote binding file is invalid.");
                    }

                    return file;
                }
            }
            catch (Exception ex) when (
                ex is IOException ||
                ex is SerializationException ||
                ex is UnauthorizedAccessException ||
                ex is ArgumentException)
            {
                throw new InvalidOperationException("The remote binding file could not be read safely.", ex);
            }
        }

        private void Save(BindingFile file)
        {
            AtomicFileWriter.Write(_filePath, stream => _serializer.WriteObject(stream, file));
        }

        private static BindingFile NewFile()
        {
            return new BindingFile
            {
                Version = CurrentVersion,
                Bindings = new List<RemoteDeviceBinding>()
            };
        }

        [DataContract]
        private sealed class BindingFile
        {
            [DataMember(Name = "version")]
            public int Version { get; set; }

            [DataMember(Name = "bindings")]
            public List<RemoteDeviceBinding> Bindings { get; set; }
        }
    }
}
