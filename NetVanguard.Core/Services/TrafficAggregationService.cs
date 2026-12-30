using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;
using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    public class TrafficAggregationService : ITrafficAggregationService, IDisposable
    {
        // Long enough that a pause does not restart the totals shown, short enough that memory use stays level.
        private static readonly TimeSpan InactiveTimeout = TimeSpan.FromHours(1);
        private const int MaxTrackedDomains = 1000;

        private readonly IEtwMonitorService _etwMonitor;
        private readonly IProcessMapperService _processMapper;
        private readonly ConcurrentQueue<NetworkTrafficEventArgs> _trafficBuffer = new();
        private readonly ConcurrentDictionary<int, NetworkApplication> _trackedApplications = new();
        private readonly ConcurrentDictionary<string, AdapterTraffic> _trackedAdapters = new();
        private readonly ConcurrentDictionary<string, DomainTraffic> _trackedDomains = new();
        private readonly Dictionary<IPAddress, string> _ipToAdapterMap = new();
        private readonly ConcurrentDictionary<string, TrafficLimitConfiguration> _activeLimits = new();
        private readonly IStatisticsService _statsService;
        private readonly ILogger<TrafficAggregationService> _logger;
        private readonly TimeProvider _timeProvider;
        private long _lastDrainTimestamp;
        private readonly ILimitStore _limitStore;
        private readonly object _limitsLock = new();
        private readonly HashSet<TrafficLimitConfiguration> _limitsToSave = new();
        
        private string GetLimitKey(LimitTargetType type, string targetName) => $"{type}:{targetName.ToLowerInvariant()}";
        
        private CancellationTokenSource? _cancellationTokenSource;

        public event EventHandler<TrafficUpdateMessage> OnTrafficUpdated = delegate { };

        public TrafficAggregationService(IEtwMonitorService etwMonitor, IProcessMapperService processMapper, IStatisticsService statsService, ILimitStore limitStore, ILogger<TrafficAggregationService> logger, TimeProvider timeProvider)
        {
            _etwMonitor = etwMonitor;
            _processMapper = processMapper;
            _statsService = statsService;
            _logger = logger;
            _timeProvider = timeProvider;
            _limitStore = limitStore;
            foreach (var limit in limitStore.Load()) _activeLimits[GetLimitKey(limit.TargetType, limit.TargetName)] = limit;
            _lastDrainTimestamp = timeProvider.GetTimestamp();
            _etwMonitor.OnTrafficCaptured += OnTrafficCaptured;
            RefreshAdapterMap();
        }

        private void RefreshAdapterMap()
        {
            _ipToAdapterMap.Clear();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                
                var props = ni.GetIPProperties();
                foreach (var addr in props.UnicastAddresses)
                {
                    _ipToAdapterMap[Normalize(addr.Address)] = ni.Name;
                }
            }
        }

        /// <summary>
        /// Finds this PC's side by its address, because Windows does not document which side a receive event lists first.
        /// </summary>
        private (IPAddress? Local, IPAddress? Remote) GetEndpoints(NetworkTrafficEventArgs traffic)
        {
            var source = Parse(traffic.SourceIp);
            var destination = Parse(traffic.DestinationIp);

            bool sourceIsLocal = source != null && _ipToAdapterMap.ContainsKey(source);
            bool destinationIsLocal = destination != null && _ipToAdapterMap.ContainsKey(destination);
            if (sourceIsLocal == destinationIsLocal) sourceIsLocal = !traffic.IsReceive;

            return sourceIsLocal ? (source, destination) : (destination, source);
        }

        private static IPAddress? Parse(string? address) => IPAddress.TryParse(address, out var parsed) ? Normalize(parsed) : null;

        // Drops the "%12" that Windows adds to some local IPv6 addresses, which captured traffic does not have.
        private static IPAddress Normalize(IPAddress address) =>
            address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : new IPAddress(address.GetAddressBytes());

        public void StartAggregating()
        {
            _cancellationTokenSource = new CancellationTokenSource();
            _etwMonitor.StartMonitoring();
            Task.Run(() => RunAggregationLoop(_cancellationTokenSource.Token));
        }

        public void StopAggregating()
        {
            _cancellationTokenSource?.Cancel();
            _etwMonitor.StopMonitoring();
        }

        public void SetLimit(TrafficLimitConfiguration config)
        {
            lock (_limitsLock)
            {
                var limit = new TrafficLimitConfiguration
                {
                    TargetType = config.TargetType,
                    TargetName = NormalizeTargetName(config.TargetType, config.TargetName),
                    DataQuotaBytes = config.DataQuotaBytes,
                    UploadLimitBytesPerSecond = config.UploadLimitBytesPerSecond
                };
                var key = GetLimitKey(limit.TargetType, limit.TargetName);

                // Changing a quota keeps what was already used. A new quota starts from zero.
                if (limit.DataQuotaBytes != null && _activeLimits.TryGetValue(key, out var existing)) limit.QuotaUsedBytes = existing.QuotaUsedBytes;

                _limitStore.Save(limit); // First, so a limit that cannot be saved is reported instead of vanishing later.
                _activeLimits[key] = limit;
                ApplyLimitsToApplications();
            }
        }

        public IEnumerable<TrafficLimitConfiguration> GetLimits() => _activeLimits.Values;

        public void DeleteLimit(LimitTargetType type, string targetName)
        {
            lock (_limitsLock)
            {
                targetName = NormalizeTargetName(type, targetName);
                _limitStore.Delete(type, targetName);
                _activeLimits.TryRemove(GetLimitKey(type, targetName), out _);
                ApplyLimitsToApplications();
            }
        }

        public void RestartExceededQuota(string processName)
        {
            lock (_limitsLock)
            {
                if (FindProcessLimit(processName) is not { IsQuotaExceeded: true } limit) return;
                limit.QuotaUsedBytes = 0;
                _limitStore.Save(limit);
                ApplyLimitsToApplications();
            }
        }

        private void AddQuotaUsage(Dictionary<string, (long Sent, long Received)> usage)
        {
            lock (_limitsLock)
            {
                foreach (var (processName, bytes) in usage)
                {
                    if (FindProcessLimit(processName) is not { DataQuotaBytes: not null } limit) continue;
                    limit.QuotaUsedBytes += bytes.Sent + bytes.Received;
                    _limitsToSave.Add(limit);
                }
                ApplyLimitsToApplications();
            }
        }

        private void SaveQuotaUsage()
        {
            lock (_limitsLock)
            {
                // A limit replaced or deleted since then must not be written back.
                foreach (var limit in _limitsToSave.Where(limit => _activeLimits.Values.Contains(limit))) _limitStore.Save(limit);
                _limitsToSave.Clear();
            }
        }

        private void ApplyLimitsToApplications()
        {
            foreach (var application in _trackedApplications.Values)
            {
                var limit = FindProcessLimit(application.ProcessName);
                application.DataQuotaBytes = limit?.DataQuotaBytes;
                application.QuotaUsedBytes = limit?.QuotaUsedBytes ?? 0;
                application.UploadLimitBytesPerSecond = limit?.UploadLimitBytesPerSecond;
            }
        }

        private TrafficLimitConfiguration? FindProcessLimit(string processName) =>
            _activeLimits.GetValueOrDefault(GetLimitKey(LimitTargetType.Process, processName));

        // Windows reports process names without the extension, but people type it.
        private static string NormalizeTargetName(LimitTargetType type, string name)
        {
            name = name.Trim();
            return type == LimitTargetType.Process && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        }

        public void ReportEnforcementProblem(LimitTargetType type, string targetName, string problem)
        {
            if (_activeLimits.TryGetValue(GetLimitKey(type, targetName), out var limit))
                limit.EnforcementProblem = problem;
        }

        private void OnTrafficCaptured(object? sender, NetworkTrafficEventArgs e)
        {
            _trafficBuffer.Enqueue(e);
        }

        private async Task RunAggregationLoop(CancellationToken token)
        {
            int refreshCounter = 0;
            bool isFailing = false;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token);
                    
                    // Periodically refresh adapter map in case of network changes
                    if (++refreshCounter >= 30)
                    {
                        RefreshAdapterMap();
                        refreshCounter = 0;
                    }

                    DrainBufferAndPublish();

                    if (isFailing) _logger.LogInformation("Traffic updates have recovered.");
                    isFailing = false;
                }
                catch (TaskCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // One failed update must not end monitoring. Updates run every second, so log only the first failure.
                    if (!isFailing) _logger.LogError(ex, "A traffic update failed. Trying again every second.");
                    isFailing = true;
                }
            }
        }

        private void DrainBufferAndPublish()
        {
            bool hasUpdates = false;
            long totalSent = 0, totalReceived = 0;

            long now = _timeProvider.GetTimestamp();
            double elapsedSeconds = _timeProvider.GetElapsedTime(_lastDrainTimestamp, now).TotalSeconds;
            _lastDrainTimestamp = now;

            var intervalBytes = new Dictionary<TrafficCounters, (long Sent, long Received)>();
            var appDeltas = new Dictionary<string, (long Sent, long Received)>();
            var domainDeltas = new Dictionary<string, (long Sent, long Recv)>();
            var checkedProcessIds = new HashSet<int>();
            var localTime = _timeProvider.GetLocalNow().LocalDateTime;

            while (_trafficBuffer.TryDequeue(out var trafficEvent))
            {
                hasUpdates = true;

                // 1. Process Aggregation
                var app = GetApplication(trafficEvent.ProcessId, checkedProcessIds);

                long size = trafficEvent.Size;

                void Count(TrafficCounters counters)
                {
                    var (sent, received) = intervalBytes.GetValueOrDefault(counters);
                    if (trafficEvent.IsReceive)
                    {
                        counters.BytesReceived += size;
                        received += size;
                    }
                    else
                    {
                        counters.BytesSent += size;
                        sent += size;
                    }
                    intervalBytes[counters] = (sent, received);
                    counters.LastSeen = localTime;
                }

                Count(app);
                if (trafficEvent.IsReceive) totalReceived += size;
                else totalSent += size;

                // Track 1s delta for BPS/Peak detection
                if (!appDeltas.ContainsKey(app.ProcessName)) appDeltas[app.ProcessName] = (0, 0);
                var ad = appDeltas[app.ProcessName];
                appDeltas[app.ProcessName] = trafficEvent.IsReceive ? (ad.Sent, ad.Received + size) : (ad.Sent + size, ad.Received);

                // 2. Adapter Aggregation
                var (localAddress, remoteAddress) = GetEndpoints(trafficEvent);
                if (localAddress != null && _ipToAdapterMap.TryGetValue(localAddress, out var adapterName))
                {
                    var adapter = _trackedAdapters.GetOrAdd(adapterName, name => new AdapterTraffic { Name = name });
                    Count(adapter);
                }

                // 3. Domain/Remote IP Aggregation
                string? remoteIp = remoteAddress?.ToString();
                if (!string.IsNullOrEmpty(remoteIp))
                {
                    var domain = _trackedDomains.GetOrAdd(remoteIp, ip => {
                        var d = new DomainTraffic { RemoteIp = ip };
                        Task.Run(async () => {
                            try {
                                var host = await Dns.GetHostEntryAsync(ip);
                                d.DomainName = host.HostName;
                                // Capture reversed DNS records
                                d.DnsRecords.Clear();
                                if (host.Aliases.Length > 0) d.DnsRecords.AddRange(host.Aliases);
                                foreach (var address in host.AddressList) d.DnsRecords.Add($"IP: {address}");
                            } catch { 
                                d.DomainName = ip;
                            }
                        });
                        return d;
                    });
                    
                    Count(domain);

                    if (!domainDeltas.ContainsKey(domain.RemoteIp)) domainDeltas[domain.RemoteIp] = (0, 0);
                    var dd = domainDeltas[domain.RemoteIp];
                    domainDeltas[domain.RemoteIp] = trafficEvent.IsReceive ? (dd.Sent, dd.Recv + size) : (dd.Sent + size, dd.Recv);

                    // Cross-Relational Linkage
                    string linkId = domain.DomainName != "Resolving..." ? domain.DomainName : domain.RemoteIp;
                    if (!app.ConnectedDomains.Contains(linkId)) app.ConnectedDomains.Add(linkId);
                    if (!domain.EngagingProcesses.Contains(app.ProcessName)) domain.EngagingProcesses.Add(app.ProcessName);
                }
            }

            ForgetInactive(localTime);
            AddQuotaUsage(appDeltas);

            if (hasUpdates)
            {
                // Push deltas to persistence for totals and peak tracking
                foreach (var kvp in appDeltas)
                    _statsService.UpdateProcessStats(kvp.Key, kvp.Value.Sent, kvp.Value.Received, kvp.Value.Sent, kvp.Value.Received, 0); // TODO: Add blocked telemetry
                
                foreach (var kvp in domainDeltas)
                    _statsService.UpdateDomainStats(kvp.Key, kvp.Value.Sent, kvp.Value.Recv, kvp.Value.Sent, kvp.Value.Recv, 0);

                // Assign Lifetime Stats before publishing
                foreach (var app in _trackedApplications.Values)
                {
                    var (ts, tr, ms, mr, tb) = _statsService.GetProcessLifetimeStats(app.ProcessName);
                    app.LifetimeTotalBytesSent = ts;
                    app.LifetimeTotalBytesReceived = tr;
                    app.LifetimeMaxBytesSent = ms;
                    app.LifetimeMaxBytesReceived = mr;
                    app.LifetimeTotalBytesBlocked = tb;
                }

                foreach (var domain in _trackedDomains.Values)
                {
                    var (ts, tr, ms, mr, tb) = _statsService.GetDomainLifetimeStats(domain.RemoteIp);
                    domain.LifetimeTotalBytesSent = ts;
                    domain.LifetimeTotalBytesReceived = tr;
                    domain.LifetimeMaxBytesSent = ms;
                    domain.LifetimeMaxBytesReceived = mr;
                    domain.LifetimeTotalBytesBlocked = tb;
                }
            }

            foreach (var counters in _trackedApplications.Values.Concat<TrafficCounters>(_trackedAdapters.Values).Concat(_trackedDomains.Values))
            {
                var (sent, received) = intervalBytes.GetValueOrDefault(counters);
                counters.UploadBytesPerSecond = GetSpeed(sent, elapsedSeconds);
                counters.DownloadBytesPerSecond = GetSpeed(received, elapsedSeconds);
            }

            // Published even without traffic, so the app shows the speed dropping to zero.
            OnTrafficUpdated.Invoke(this, new TrafficUpdateMessage
            {
                Applications = _trackedApplications.Values.ToList(),
                Adapters = _trackedAdapters.Values.ToList(),
                Domains = _trackedDomains.Values.ToList(),
                DownloadBytesPerSecond = GetSpeed(totalReceived, elapsedSeconds),
                UploadBytesPerSecond = GetSpeed(totalSent, elapsedSeconds)
            });

            SaveQuotaUsage();
            if (hasUpdates) _statsService.Save();
        }

        /// <summary>
        /// Finds the app behind a process number. A tracked number is checked once per update, so that a new process
        /// is never counted as the closed one that had its number before.
        /// </summary>
        private NetworkApplication GetApplication(int processId, HashSet<int> checkedProcessIds)
        {
            bool isFirstCheck = checkedProcessIds.Add(processId);
            if (_trackedApplications.TryGetValue(processId, out var tracked))
            {
                if (!isFirstCheck || !_processMapper.HasEnded(tracked)) return tracked;

                var successor = _processMapper.ResolveApplication(processId);
                // Nothing has the number now, so this is the last traffic of a process that just closed.
                if (successor.ProcessStartTime == null && _processMapper.HasEnded(successor)) return tracked;
                return _trackedApplications[processId] = successor;
            }

            return _trackedApplications[processId] = _processMapper.ResolveApplication(processId);
        }

        /// <summary>Lifetime totals are kept by the statistics service, so only the totals of this session are dropped.</summary>
        private void ForgetInactive(DateTime localTime)
        {
            var oldest = localTime - InactiveTimeout;

            foreach (var (processId, app) in _trackedApplications)
                if (app.LastSeen < oldest && _processMapper.HasEnded(app)) _trackedApplications.TryRemove(processId, out _);

            var forgotten = _trackedDomains.Values
                .OrderByDescending(domain => domain.LastSeen)
                .Where((domain, position) => position >= MaxTrackedDomains || domain.LastSeen < oldest)
                .ToList();
            if (forgotten.Count == 0) return;

            foreach (var domain in forgotten) _trackedDomains.TryRemove(domain.RemoteIp, out _);

            var forgottenNames = forgotten.SelectMany(domain => new[] { domain.DomainName, domain.RemoteIp }).ToHashSet();
            foreach (var app in _trackedApplications.Values)
                app.ConnectedDomains = app.ConnectedDomains.Where(name => !forgottenNames.Contains(name)).ToList();
        }

        private static long GetSpeed(long bytes, double elapsedSeconds) =>
            elapsedSeconds > 0 ? (long)(bytes / elapsedSeconds) : 0;

        public void Dispose()
        {
            _etwMonitor.OnTrafficCaptured -= OnTrafficCaptured;
            StopAggregating();
            _cancellationTokenSource?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
