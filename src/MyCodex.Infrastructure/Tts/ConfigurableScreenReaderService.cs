using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MyCodex.Application.Interfaces;
using MyCodex.Application.Services;
using MyCodex.Domain.Entities;
using MyCodex.Domain.Enums;
using MyCodex.Infrastructure.Nvda;
using MyCodex.Infrastructure.Zdsr;
using MyCodex.Shared.Localization;

namespace MyCodex.Infrastructure.Tts
{
    public sealed partial class ConfigurableScreenReaderService : IConfigurableScreenReaderService
    {
        private readonly object _syncRoot = new object();
        private readonly object _operationQueueLock = new object();
        private readonly IScreenReaderService _baoYiWebApiService;
        private readonly IScreenReaderService _zdsrService;
        private readonly IScreenReaderService _nvdaService;
        private Task _operationQueueTail = Task.FromResult(0);
        private ScreenReaderProviderKind _preferredProvider;
        private ScreenReaderProviderKind _lastSuccessfulAutomaticProvider = ScreenReaderProviderKind.Auto;
        private bool _manualBrowseUseReaderMainChannel;
        private string _independentChannelName;
        private string _lastError;

        public ConfigurableScreenReaderService(IAppConfigStore appConfigStore)
        {
            if (appConfigStore == null)
            {
                throw new ArgumentNullException(nameof(appConfigStore));
            }

            _baoYiWebApiService = new BaoYiWebApiScreenReaderService();
            _zdsrService = new ZdsrScreenReaderService();
            _nvdaService = new NvdaScreenReaderService();
            AppConfigSnapshot snapshot;
            try
            {
                snapshot = appConfigStore.Load() ?? new AppConfigSnapshot();
            }
            catch
            {
                snapshot = new AppConfigSnapshot();
            }

            ApplyConfig(snapshot);
        }

        internal ConfigurableScreenReaderService(
            IScreenReaderService baoYiWebApiService,
            IScreenReaderService zdsrService,
            IScreenReaderService nvdaService,
            AppConfigSnapshot snapshot)
        {
            _baoYiWebApiService = baoYiWebApiService ?? throw new ArgumentNullException(nameof(baoYiWebApiService));
            _zdsrService = zdsrService ?? throw new ArgumentNullException(nameof(zdsrService));
            _nvdaService = nvdaService ?? throw new ArgumentNullException(nameof(nvdaService));
            ApplyConfig(snapshot ?? new AppConfigSnapshot());
        }

        public bool IsAvailable
        {
            get
            {
                return ResolveService() != null;
            }
        }

        public bool IsInitialized
        {
            get
            {
                var service = ResolveService();
                return service != null && service.IsInitialized;
            }
        }

        public string LastError
        {
            get
            {
                lock (_syncRoot)
                {
                    if (!string.IsNullOrWhiteSpace(_lastError))
                    {
                        return _lastError;
                    }
                }

                var service = ResolveService();
                return service != null ? service.LastError : null;
            }
        }

        public void ApplyConfig(AppConfigSnapshot snapshot)
        {
            lock (_syncRoot)
            {
                var preferredProvider = ScreenReaderProviders.Normalize(snapshot?.ScreenReaderProvider ?? ScreenReaderProviderKind.Auto);
                if (_preferredProvider != preferredProvider)
                {
                    _lastSuccessfulAutomaticProvider = ScreenReaderProviderKind.Auto;
                }

                _preferredProvider = preferredProvider;
                _manualBrowseUseReaderMainChannel = snapshot != null && snapshot.ManualBrowseUseReaderMainChannel;
                var channelName = snapshot?.ScreenReaderIndependentChannelName;
                _independentChannelName = string.IsNullOrWhiteSpace(channelName) ? "MyCodex" : channelName.Trim();
                _lastError = null;
            }
        }

        public bool EnsureInitialized()
        {
            if (_isDisposed)
            {
                return false;
            }

            ScreenReaderProviderKind provider;
            var service = ResolveService(out provider);
            if (service == null)
            {
                return false;
            }

            if (ShouldUseResponsiveOperations(provider))
            {
                return QueueScreenReaderOperation(
                    "initialize",
                    () => ExecuteScreenReaderOperation(candidate => candidate.EnsureInitialized()));
            }

            return service.EnsureInitialized();
        }

        public bool IsReaderRunning()
        {
            ScreenReaderProviderKind provider;
            var service = ResolveService(out provider);
            if (service == null)
            {
                return false;
            }

            return ShouldUseResponsiveOperations(provider) || service.IsReaderRunning();
        }

        public int GetReaderState()
        {
            ScreenReaderProviderKind provider;
            var service = ResolveService(out provider);
            if (service == null)
            {
                return 0;
            }

            return ShouldUseResponsiveOperations(provider) ? 4 : service.GetReaderState();
        }

        public bool Speak(string text, bool useSlave, bool append, bool allowBreak)
        {
            if (_isDisposed)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                SetLastError(SharedLocalization.Text("ScreenReader.Error.SpeakTextRequired", "Text to read cannot be empty."));
                return false;
            }

            ScreenReaderProviderKind provider;
            var service = ResolveService(out provider);
            if (service == null)
            {
                SetLastError(SharedLocalization.Text("ScreenReader.Error.NoAvailableService", "No available screen reader service."));
                return false;
            }

            if (ShouldUseResponsiveOperations(provider))
            {
                return QueueScreenReaderOperation(
                    "speak",
                    () => SpeakCore(text, useSlave, append, allowBreak));
            }

            return SpeakCore(text, useSlave, append, allowBreak);
        }

        public bool Stop(bool useSlave)
        {
            if (_isDisposed)
            {
                return false;
            }

            if (ShouldUseResponsiveOperations(_preferredProvider))
            {
                return QueueScreenReaderOperation(
                    "stop",
                    () => StopCore(useSlave));
            }

            return StopCore(useSlave);
        }

        public void Dispose()
        {
            Task disposal;
            lock (_operationQueueLock)
            {
                if (_isDisposed)
                {
                    return;
                }

                _isDisposed = true;
                _operationQueueTail = _operationQueueTail.ContinueWith(delegate
                {
                    StopOwnedOutputCore();
                    _baoYiWebApiService.Dispose();
                    _zdsrService.Dispose();
                    _nvdaService.Dispose();
                }, TaskScheduler.Default);
                disposal = _operationQueueTail;
            }

            disposal.GetAwaiter().GetResult();
        }

        // Availability checks stay cheap; live probing runs on the operation queue.
        private IScreenReaderService ResolveService()
        {
            ScreenReaderProviderKind ignored;
            return ResolveService(out ignored);
        }

        private IScreenReaderService ResolveService(out ScreenReaderProviderKind resolvedProvider)
        {
            foreach (var provider in GetProviderOrder())
            {
                var service = ResolveProviderService(provider);
                if (service != null && service.IsAvailable)
                {
                    resolvedProvider = provider;
                    return service;
                }
            }

            resolvedProvider = ScreenReaderProviderKind.Auto;
            return null;
        }

        private ScreenReaderProviderKind[] GetProviderOrder(bool navigation = false)
        {
            lock (_syncRoot)
            {
                if (!navigation && _preferredProvider != ScreenReaderProviderKind.Auto)
                {
                    return new[] { _preferredProvider };
                }

                var providers = BuildAutomaticProviderOrder();
                var index = Array.IndexOf(providers, _lastSuccessfulAutomaticProvider);
                if (index > 0)
                {
                    Array.Copy(providers, 0, providers, 1, index);
                    providers[0] = _lastSuccessfulAutomaticProvider;
                }

                return providers;
            }
        }

        private IScreenReaderService ResolveProviderService(ScreenReaderProviderKind provider)
        {
            switch (provider)
            {
                case ScreenReaderProviderKind.BaoYiWebApi:
                    return _baoYiWebApiService;
                case ScreenReaderProviderKind.Zdsr:
                    return _zdsrService;
                case ScreenReaderProviderKind.Nvda:
                    return _nvdaService;
                default:
                    return null;
            }
        }

        private bool MapUseSlave(IScreenReaderService service, bool useSlave)
        {
            if (!IsMultiChannelScreenReaderService(service != null ? service.GetType() : null))
            {
                return useSlave;
            }

            lock (_syncRoot)
            {
                if (!useSlave && _manualBrowseUseReaderMainChannel)
                {
                    return false;
                }
            }

            return true;
        }

        private bool SpeakCore(string text, bool useSlave, bool append, bool allowBreak)
        {
            return ExecuteScreenReaderOperation(service =>
            {
                string channelName;
                lock (_syncRoot)
                {
                    channelName = _independentChannelName;
                }

                ApplyIndependentChannelName(service, channelName);
                var mappedUseSlave = MapUseSlave(service, useSlave);
                if (!service.Speak(text, mappedUseSlave, append, allowBreak))
                {
                    return false;
                }

                RememberOutput(service, useSlave, mappedUseSlave, channelName);
                return true;
            });
        }

        private bool StopCore(bool useSlave)
        {
            return StopLastOutput(useSlave);
        }

        public Task<bool> SpeakNavigationAsync(string text, CancellationToken cancellation)
        {
            lock (_operationQueueLock)
            {
                if (_isDisposed || cancellation.IsCancellationRequested || string.IsNullOrWhiteSpace(text))
                {
                    return Task.FromResult(false);
                }

                var pending = _operationQueueTail.ContinueWith(_ =>
                    ExecuteScreenReaderOperation(service => service.Speak(text, false, false, true),
                        navigation: true, cancellation: cancellation),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                _operationQueueTail = pending;
                return pending;
            }
        }

        private static bool CanNavigate(IScreenReaderService service)
        {
            if (service is BaoYiWebApiScreenReaderService && !BaoYiWebApiScreenReaderService.HasLocalListener())
            {
                return false;
            }

            return service.IsReaderRunning();
        }

        private bool ExecuteScreenReaderOperation(
            Func<IScreenReaderService, bool> operation,
            bool navigation = false,
            CancellationToken cancellation = default)
        {
            bool automatic;
            string channelName;
            ScreenReaderProviderKind[] providers;
            lock (_syncRoot)
            {
                automatic = navigation || _preferredProvider == ScreenReaderProviderKind.Auto;
                channelName = _independentChannelName;
                providers = GetProviderOrder(navigation);
            }

            string error = null;
            foreach (var provider in providers)
            {
                if (cancellation.IsCancellationRequested || _isDisposed)
                {
                    return false;
                }

                var service = ResolveProviderService(provider);
                try
                {
                    if (service == null || !service.IsAvailable)
                    {
                        continue;
                    }

                    ApplyIndependentChannelName(service, channelName);
                    // A loaded API (or a successful no-op Stop) does not mean its reader is running.
                    var ready = !automatic || (navigation
                        ? CanNavigate(service)
                        : service.EnsureInitialized() && service.IsReaderRunning());
                    if (ready && !cancellation.IsCancellationRequested && operation(service))
                    {
                        lock (_syncRoot)
                        {
                            if (automatic && (navigation || _preferredProvider == ScreenReaderProviderKind.Auto))
                            {
                                _lastSuccessfulAutomaticProvider = provider;
                            }

                            _lastError = null;
                        }

                        return true;
                    }

                    error = service.LastError ?? error;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                lock (_syncRoot)
                {
                    if (automatic && _lastSuccessfulAutomaticProvider == provider)
                    {
                        _lastSuccessfulAutomaticProvider = ScreenReaderProviderKind.Auto;
                    }
                }
            }

            SetLastError(error ?? SharedLocalization.Text("ScreenReader.Error.NoAvailableService", "No available screen reader service."));
            return false;
        }

        private bool ShouldUseResponsiveOperations(ScreenReaderProviderKind provider)
        {
            ScreenReaderProviderKind preferredProvider;
            lock (_syncRoot)
            {
                preferredProvider = _preferredProvider;
            }

            return preferredProvider == ScreenReaderProviderKind.Auto ||
                   provider == ScreenReaderProviderKind.BaoYiWebApi ||
                   provider == ScreenReaderProviderKind.Zdsr;
        }

        private bool QueueScreenReaderOperation(string operationName, Func<bool> operation)
        {
            if (operation == null)
            {
                return false;
            }

            lock (_operationQueueLock)
            {
                if (_isDisposed)
                {
                    return false;
                }

                _operationQueueTail = _operationQueueTail.ContinueWith(
                    delegate
                    {
                        ExecuteQueuedScreenReaderOperation(operationName, operation);
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
            }

            return true;
        }

        private void ExecuteQueuedScreenReaderOperation(string operationName, Func<bool> operation)
        {
            if (_isDisposed)
            {
                return;
            }

            try
            {
                operation();
            }
            catch (Exception ex)
            {
                SetLastError(ex.Message);
                Trace.TraceWarning(
                    "Screen reader operation failed. Operation={0}; Error={1}",
                    string.IsNullOrWhiteSpace(operationName) ? "unknown" : operationName,
                    ex.Message);
            }
        }

        private static void ApplyIndependentChannelName(IScreenReaderService service, string channelName)
        {
            var baoYiWebApiService = service as BaoYiWebApiScreenReaderService;
            if (baoYiWebApiService != null)
            {
                baoYiWebApiService.ApplyIndependentChannelName(channelName);
                return;
            }

            var zdsrService = service as ZdsrScreenReaderService;
            if (zdsrService != null)
            {
                zdsrService.ApplyIndependentChannelName(channelName);
            }
        }

        private static bool IsMultiChannelScreenReaderService(Type serviceType)
        {
            return serviceType == typeof(BaoYiWebApiScreenReaderService) ||
                   serviceType == typeof(ZdsrScreenReaderService);
        }

        private static ScreenReaderProviderKind[] BuildAutomaticProviderOrder()
        {
            return new[]
            {
                ScreenReaderProviderKind.BaoYiWebApi,
                ScreenReaderProviderKind.Zdsr,
                ScreenReaderProviderKind.Nvda
            };
        }

        private void SetLastError(string error)
        {
            lock (_syncRoot)
            {
                _lastError = error;
            }
        }
    }
}
