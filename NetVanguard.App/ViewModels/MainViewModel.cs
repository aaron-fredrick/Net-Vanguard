using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.Painting.Effects;
using NetVanguard.App.Helpers;
using NetVanguard.App.Services;
using NetVanguard.Core.Models;
using SkiaSharp;
using Microsoft.UI.Xaml;
using System.Diagnostics;

namespace NetVanguard.App.ViewModels
{
    public partial class MainViewModel : ObservableObject
    {
        private const int ChartPoints = 30;
        private const int GridlineCount = 4;
        private static readonly SKColor DownloadColor = new(0x2F, 0x81, 0xD6);
        private static readonly SKColor UploadColor = new(0xD9, 0x70, 0x1E);

        private readonly ITrafficClientService _trafficClient;
        private readonly ObservableCollection<ObservableValue> _downloadValues = new();
        private readonly ObservableCollection<ObservableValue> _uploadValues = new();
        
        private TrafficUpdateMessage? _lastMessage;

        private ShowcaseType _currentShowcase = ShowcaseType.Process;
        public ShowcaseType CurrentShowcase
        {
            get => _currentShowcase;
            set
            {
                bool wasAppList = IsAppListView;
                if (SetProperty(ref _currentShowcase, value))
                {
                    if (!wasAppList || !IsAppListView) SearchText = string.Empty; // An app name finds nothing among domains.
                    OnPropertyChanged(nameof(IsProcessView));
                    OnPropertyChanged(nameof(IsAppsView));
                    OnPropertyChanged(nameof(IsAppListView));
                    OnPropertyChanged(nameof(IsAdapterView));
                    OnPropertyChanged(nameof(IsDomainView));
                    OnPropertyChanged(nameof(IsSearchVisible));
                    OnPropertyChanged(nameof(SearchHint));
                    OnPropertyChanged(nameof(NameHeader));
                    refreshCurrentView();
                }
            }
        }

        public bool IsProcessView => CurrentShowcase == ShowcaseType.Process;
        public bool IsAppsView => CurrentShowcase == ShowcaseType.Apps;
        public bool IsAppListView => IsProcessView || IsAppsView;
        public bool IsAdapterView => CurrentShowcase == ShowcaseType.Adapter;
        public bool IsDomainView => CurrentShowcase == ShowcaseType.Domain;

        public bool IsSearchVisible => !IsAdapterView; // There are only a few adapters.
        public string SearchHint => IsDomainView ? "Search domain or IP" : "Search name, PID or path";

        [ObservableProperty]
        public partial string SearchText { get; set; } = string.Empty;

        partial void OnSearchTextChanged(string value) => refreshCurrentView();

        [ObservableProperty]
        public partial bool HasNoMatches { get; private set; }

        [ObservableProperty]
        public partial string SortColumn { get; set; } = "Download";

        [ObservableProperty]
        public partial bool IsSortDescending { get; set; } = true;

        /// <summary>Called from XAML, which passes the current sort so that the arrow updates with it.</summary>
        public string GetSortArrow(string column, string sortColumn, bool isDescending) =>
            column != sortColumn ? string.Empty : isDescending ? "▼" : "▲";

        public string NameHeader => CurrentShowcase switch
        {
            ShowcaseType.Adapter => "Adapter",
            ShowcaseType.Domain => "Domain / IP",
            _ => "Process"
        };

        [ObservableProperty]
        public partial ObservableCollection<NetworkApplication> ActiveApplications { get; set; } = new();

        [ObservableProperty]
        public partial ObservableCollection<AdapterTraffic> AdapterTraffic { get; set; } = new();

        [ObservableProperty]
        public partial ObservableCollection<DomainTraffic> DomainTraffic { get; set; } = new();

        [ObservableProperty]
        public partial bool IsAppStatsLoading { get; set; }

        [ObservableProperty]
        public partial bool IsDomainStatsLoading { get; set; }

        [ObservableProperty]
        public partial NetworkApplication? SelectedApplication { get; set; }

        public ApplicationActionsViewModel Actions { get; } = new();
        public BlockedSitesViewModel BlockedSites { get; } = new();

        public bool IsSelectedAddressBlocked => BlockedSites.Sites.All.Contains(DomainDetailIp);
        public string AddressBlockButtonText => IsSelectedAddressBlocked ? "Unblock address" : "Block address";

        [ObservableProperty]
        public partial DomainTraffic? SelectedDomain { get; set; }

        partial void OnSelectedApplicationChanged(NetworkApplication? value)
        {
            OnPropertyChanged(nameof(IsAppDetailVisible));
            OnPropertyChanged(nameof(IsDetailPaneVisible));
            OnPropertyChanged(nameof(AppDetailName));
            OnPropertyChanged(nameof(AppDetailPath));
            OnPropertyChanged(nameof(AppDetailProcessId));
            _ = Actions.ShowAsync(value);
            OnPropertyChanged(nameof(AppDetailDomains));

            if (value != null)
            {
                SelectedDomain = null; // Mutually exclusive
                // Trigger loading state if stats are currently empty/zero
                if (value.LifetimeTotalBytesSent == 0 && value.LifetimeTotalBytesReceived == 0)
                    IsAppStatsLoading = true;
            }
            else IsAppStatsLoading = false;
        }

        partial void OnSelectedDomainChanged(DomainTraffic? value)
        {
            OnPropertyChanged(nameof(IsDomainDetailVisible));
            OnPropertyChanged(nameof(IsDetailPaneVisible));
            OnPropertyChanged(nameof(DomainDetailName));
            OnPropertyChanged(nameof(DomainDetailIp));
            OnPropertyChanged(nameof(AddressBlockButtonText));
            OnPropertyChanged(nameof(DomainDetailApps));

            if (value != null)
            {
                SelectedApplication = null; // Mutually exclusive
                _ = BlockedSites.LoadAsync();
                if (value.LifetimeTotalBytesSent == 0 && value.LifetimeTotalBytesReceived == 0)
                    IsDomainStatsLoading = true;
            }
            else IsDomainStatsLoading = false;
        }

        public bool IsAppDetailVisible => SelectedApplication != null;
        public bool IsDomainDetailVisible => SelectedDomain != null;
        public bool IsDetailPaneVisible => IsAppDetailVisible || IsDomainDetailVisible;

        // Safe Bind Proxies for Detail Pane
        public string AppDetailName => SelectedApplication?.ProcessName ?? string.Empty;
        public string AppDetailPath => SelectedApplication?.ExecutablePath ?? string.Empty;
        public string AppDetailProcessId => $"PID {SelectedApplication?.ProcessId}";
        public List<string> AppDetailDomains => SelectedApplication?.ConnectedDomains ?? new();

        public string DomainDetailName => SelectedDomain?.DomainName ?? string.Empty;
        public string DomainDetailIp => SelectedDomain?.RemoteIp ?? string.Empty;
        public List<string> DomainDetailApps => SelectedDomain?.EngagingProcesses ?? new();
        public List<string> DomainDetailDns => SelectedDomain?.DnsRecords ?? new();

        public string AppDetailQuota => SelectedApplication is { DataQuotaBytes: { } quota } app
            ? UnitFormat.QuotaUsage(app.QuotaUsedBytes, quota)
            : "Unlimited";
            
        public string AppDetailUploadLimit => SelectedApplication?.UploadLimitBytesPerSecond.HasValue == true 
            ? UnitFormat.Speed(SelectedApplication.UploadLimitBytesPerSecond.Value) 
            : "No limit";

        public string AppLifeTotal => SelectedApplication == null ? UnitFormat.Size(0) 
            : $"↓ {UnitFormat.Size(SelectedApplication.LifetimeTotalBytesReceived)}  ↑ {UnitFormat.Size(SelectedApplication.LifetimeTotalBytesSent)}";
        
        public string AppLifePeak => SelectedApplication == null ? UnitFormat.Size(0) 
            : $"↓ {UnitFormat.Speed(SelectedApplication.LifetimeMaxBytesReceived)}  ↑ {UnitFormat.Speed(SelectedApplication.LifetimeMaxBytesSent)}";

        public string AppLifeBlocked => SelectedApplication == null ? UnitFormat.Size(0)
            : UnitFormat.Size(SelectedApplication.LifetimeTotalBytesBlocked);

        public string DomainLifeTotal => SelectedDomain == null ? UnitFormat.Size(0) 
            : $"↓ {UnitFormat.Size(SelectedDomain.LifetimeTotalBytesReceived)}  ↑ {UnitFormat.Size(SelectedDomain.LifetimeTotalBytesSent)}";
        
        public string DomainLifePeak => SelectedDomain == null ? UnitFormat.Size(0) 
            : $"↓ {UnitFormat.Speed(SelectedDomain.LifetimeMaxBytesReceived)}  ↑ {UnitFormat.Speed(SelectedDomain.LifetimeMaxBytesSent)}";

        public string DomainLifeBlocked => SelectedDomain == null ? UnitFormat.Size(0)
            : UnitFormat.Size(SelectedDomain.LifetimeTotalBytesBlocked);

        private ISeries[] _trafficSeries = Array.Empty<ISeries>();
        public ISeries[] TrafficSeries
        {
            get => _trafficSeries;
            set => SetProperty(ref _trafficSeries, value);
        }

        public MainViewModel()
        {
            _trafficClient = new TrafficClientService();

            try
            {
                // Empty points, because the speed before the app opened is unknown.
                for (int i = 0; i < ChartPoints; i++)
                {
                    _downloadValues.Add(new ObservableValue(null));
                    _uploadValues.Add(new ObservableValue(null));
                }
                UpdateSpeedAxis();

                TrafficSeries = new ISeries[]
                {
                    CreateSpeedSeries("Download", _downloadValues, DownloadColor),
                    CreateSpeedSeries("Upload", _uploadValues, UploadColor)
                };

                _trafficClient.OnMessageReceived += (s, msg) => UpdateData(msg);
                _trafficClient.StartListening();

                BlockedSites.Sites.PropertyChanged += (_, _) => OnPropertyChanged(nameof(AddressBlockButtonText));
                App.AppSettings.UnitsChanged += (_, _) => OnUnitsChanged();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in MainViewModel constructor components: {ex.Message}");
            }
        }

        private static LineSeries<ObservableValue> CreateSpeedSeries(string name, ObservableCollection<ObservableValue> values, SKColor color) => new()
        {
            Values = values,
            Name = name,
            Fill = new SolidColorPaint(color.WithAlpha(30)),
            Stroke = new SolidColorPaint(color) { StrokeThickness = 2 },
            GeometrySize = 0,
            LineSmoothness = 0, // Smoothing would draw speeds that were never measured.
            YToolTipLabelFormatter = point => App.AppSettings.Units.FormatSpeed(point.Coordinate.PrimaryValue)
        };

        private static void AddSpeed(ObservableCollection<ObservableValue> values, long bytesPerSecond)
        {
            values.Add(new ObservableValue(bytesPerSecond));
            if (values.Count > ChartPoints) values.RemoveAt(0);
        }

        private void UpdateSpeedAxis()
        {
            double step = App.AppSettings.Units.GetGridlineStep(_downloadValues.Concat(_uploadValues).Max(point => point.Value ?? 0), GridlineCount);
            YAxes[0].MinStep = step;
            YAxes[0].MaxLimit = step * GridlineCount;
        }

        // Set explicitly because the chart library follows the Windows theme, not the one chosen in Settings.
        public SolidColorPaint ChartTextPaint { get; } = new(SKColors.Gray);
        public SolidColorPaint TooltipTextPaint { get; } = new(SKColors.White);
        public SolidColorPaint TooltipBackgroundPaint { get; } = new(new SKColor(0x2B, 0x2B, 0x2B));

        public Axis[] XAxes { get; } = 
        { 
            new Axis 
            { 
                IsVisible = false,
                MinLimit = 0,
                MaxLimit = ChartPoints - 1,
                CrosshairPaint = new SolidColorPaint(SKColors.Gray.WithAlpha(100)) 
                { 
                    StrokeThickness = 2, 
                    PathEffect = new DashEffect(new float[] { 6, 6 }) 
                } 
            } 
        };
        public Axis[] YAxes { get; } = 
        { 
            new Axis 
            { 
                MinLimit = 0,
                ForceStepToMin = true,
                Labeler = speed => App.AppSettings.Units.FormatSpeed(speed),
                TextSize = 12,
                SeparatorsPaint = new SolidColorPaint(SKColors.Gray.WithAlpha(80)),
                LabelsPaint = new SolidColorPaint(SKColors.Gray),
                CrosshairPaint = new SolidColorPaint(SKColors.Gray.WithAlpha(50)) 
                { 
                    StrokeThickness = 1, 
                    PathEffect = new DashEffect(new float[] { 3, 3 }) 
                }
            } 
        };

        [RelayCommand]
        private void CloseDetail()
        {
            SelectedApplication = null;
            SelectedDomain = null;
        }

        [RelayCommand]
        private void ToggleSort(string column)
        {
            IsSortDescending = SortColumn != column || !IsSortDescending;
            SortColumn = column;
            refreshCurrentView();
        }

        private void OnUnitsChanged()
        {
            UpdateSpeedAxis();

            // The formatted text only updates when its value does, so rebuild the rows to apply the new units.
            ActiveApplications.Clear();
            AdapterTraffic.Clear();
            DomainTraffic.Clear();
            refreshCurrentView();
            RefreshDetail();
        }

        [RelayCommand]
        private void SwitchView(string viewType)
        {
            if (Enum.TryParse<ShowcaseType>(viewType, out var type))
            {
                CurrentShowcase = type;
                CloseDetail(); // Clear selection when switching categories
            }
        }

        public void UpdateData(TrafficUpdateMessage message)
        {
            _lastMessage = message;
            App.Current.MainWindow?.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    if (message.Applications == null) return;

                    AddSpeed(_downloadValues, message.DownloadBytesPerSecond);
                    AddSpeed(_uploadValues, message.UploadBytesPerSecond);
                    UpdateSpeedAxis();

                    refreshCurrentView();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error in UpdateData Dispatcher: {ex.Message}");
                }
            });
        }

        private void refreshCurrentView()
        {
            if (_lastMessage == null) return;

            try
            {
                switch (CurrentShowcase)
                {
                    case ShowcaseType.Process:
                        syncApps(_lastMessage.Applications ?? new());
                        break;
                    case ShowcaseType.Apps:
                        syncApps((_lastMessage.Applications ?? new()).Where(a => !isSystemProcess(a)));
                        break;
                    case ShowcaseType.Adapter:
                        syncAdapters(_lastMessage.Adapters ?? new());
                        break;
                    case ShowcaseType.Domain:
                        syncDomains(_lastMessage.Domains ?? new());
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in refreshCurrentView: {ex.Message}");
            }
        }

        private bool isSystemProcess(NetworkApplication app)
        {
            if (app.IsWindowsService) return true;
            string name = app.ProcessName?.ToLower() ?? string.Empty;
            return name == "svchost" || name == "rundll32" || name == "lsass" || name == "services" || name == "system" || name == "idle";
        }

        private void syncApps(IEnumerable<NetworkApplication> apps)
        {
            var all = apps.ToList();
            var query = new SearchQuery(SearchText);
            var found = all.Where(app => query.Matches(app.ProcessName, app.ProcessId.ToString(), app.ExecutablePath));
            var visible = TakeWithSelected(Sort(found, app => app.ProcessName), 30, app => SelectedApplication?.IsSameProcess(app) == true);
            syncCollection(ActiveApplications, visible, (a, b) => a.IsSameProcess(b), updateApp);
            HasNoMatches = !query.IsEmpty && visible.Count == 0;

            if (SelectedApplication is { } selected)
            {
                // The search can hide the selected row while its details stay open.
                if (!ActiveApplications.Any(selected.IsSameProcess) && all.FirstOrDefault(selected.IsSameProcess) is { } latest) updateApp(selected, latest);
                SelectedApplication = ActiveApplications.FirstOrDefault(selected.IsSameProcess) ?? selected;
                RefreshDetail();
            }
            IsAppStatsLoading = false;
        }

        private static void updateApp(NetworkApplication target, NetworkApplication source)
        {
            target.CopyTrafficFrom(source);
            target.ProcessName = source.ProcessName;
            target.ConnectedDomains = source.ConnectedDomains;
            target.DataQuotaBytes = source.DataQuotaBytes;
            target.QuotaUsedBytes = source.QuotaUsedBytes;
            target.UploadLimitBytesPerSecond = source.UploadLimitBytesPerSecond;
            target.LifetimeTotalBytesSent = source.LifetimeTotalBytesSent;
            target.LifetimeTotalBytesReceived = source.LifetimeTotalBytesReceived;
            target.LifetimeMaxBytesSent = source.LifetimeMaxBytesSent;
            target.LifetimeMaxBytesReceived = source.LifetimeMaxBytesReceived;
            target.LifetimeTotalBytesBlocked = source.LifetimeTotalBytesBlocked;
        }

        private void syncAdapters(IEnumerable<AdapterTraffic> adapters)
        {
            HasNoMatches = false;
            syncCollection(AdapterTraffic, Sort(adapters, adapter => adapter.Name).ToList(), (a, b) => a.Name == b.Name,
                (target, source) => target.CopyTrafficFrom(source));
        }

        private void syncDomains(IEnumerable<DomainTraffic> domains)
        {
            var all = domains.ToList();
            var query = new SearchQuery(SearchText);
            var found = all.Where(domain => query.Matches(domain.DomainName, domain.RemoteIp));
            var visible = TakeWithSelected(Sort(found, domain => domain.DomainName), 50, domain => domain.RemoteIp == SelectedDomain?.RemoteIp);
            syncCollection(DomainTraffic, visible, (a, b) => a.RemoteIp == b.RemoteIp, updateDomain);
            HasNoMatches = !query.IsEmpty && visible.Count == 0;

            if (SelectedDomain is { } selected)
            {
                if (!DomainTraffic.Any(domain => domain.RemoteIp == selected.RemoteIp) && all.FirstOrDefault(domain => domain.RemoteIp == selected.RemoteIp) is { } latest) updateDomain(selected, latest);
                SelectedDomain = DomainTraffic.FirstOrDefault(domain => domain.RemoteIp == selected.RemoteIp) ?? selected;
                RefreshDetail();
            }
            IsDomainStatsLoading = false;
        }

        private static void updateDomain(DomainTraffic target, DomainTraffic source)
        {
            target.CopyTrafficFrom(source);
            target.DomainName = source.DomainName;
            target.EngagingProcesses = source.EngagingProcesses;
            target.DnsRecords = source.DnsRecords;
            target.LifetimeTotalBytesSent = source.LifetimeTotalBytesSent;
            target.LifetimeTotalBytesReceived = source.LifetimeTotalBytesReceived;
            target.LifetimeMaxBytesSent = source.LifetimeMaxBytesSent;
            target.LifetimeMaxBytesReceived = source.LifetimeMaxBytesReceived;
            target.LifetimeTotalBytesBlocked = source.LifetimeTotalBytesBlocked;
        }

        private IEnumerable<T> Sort<T>(IEnumerable<T> items, Func<T, string> getName) where T : TrafficCounters
        {
            Func<T, IComparable> key = SortColumn switch
            {
                "Name" => getName,
                "DownloadSpeed" => item => item.DownloadBytesPerSecond,
                "UploadSpeed" => item => item.UploadBytesPerSecond,
                "Upload" => item => item.BytesSent,
                "Activity" when typeof(T) == typeof(NetworkApplication) => item => ((NetworkApplication)(object)item).LastSeen,
                _ => item => item.BytesReceived
            };
            return IsSortDescending ? items.OrderByDescending(key) : items.OrderBy(key);
        }

        /// <summary>The first rows, plus the selected one, so its details stay open and up to date wherever it ranks.</summary>
        private static List<T> TakeWithSelected<T>(IEnumerable<T> sorted, int count, Func<T, bool> isSelected) =>
            sorted.Where((item, index) => index < count || isSelected(item)).ToList();

        /// <summary>
        /// Updates the open details. This also selects the row again, because the list drops its selection when rows move.
        /// </summary>
        private void RefreshDetail()
        {
            string[] properties =
            [
                nameof(SelectedApplication), nameof(AppDetailQuota), nameof(AppDetailUploadLimit),
                nameof(AppLifeTotal), nameof(AppLifePeak), nameof(AppLifeBlocked), nameof(AppDetailDomains),
                nameof(SelectedDomain), nameof(AddressBlockButtonText), nameof(DomainDetailName), nameof(DomainLifeTotal), nameof(DomainLifePeak),
                nameof(DomainLifeBlocked), nameof(DomainDetailApps), nameof(DomainDetailDns)
            ];
            foreach (var property in properties) OnPropertyChanged(property);
        }

        private void syncCollection<T>(ObservableCollection<T> current, List<T> newList, Func<T, T, bool> identityMatch, Action<T, T> updateAction) where T : class
        {
            try
            {
                // 1. Remove items that no longer exist
                for (int i = current.Count - 1; i >= 0; i--)
                {
                    if (!newList.Any(n => identityMatch(n, current[i])))
                    {
                        current.RemoveAt(i);
                    }
                }

                // 2. Add or update items
                for (int i = 0; i < newList.Count; i++)
                {
                    var newItem = newList[i];
                    var existing = current.FirstOrDefault(c => identityMatch(c, newItem));

                    if (existing == null)
                    {
                        // Add if it's within bounds or just add to end (ListView will handle order if bound to sorted collection)
                        // Actually, to maintain visual order without flicker, we should insert at correct index
                        if (i < current.Count)
                            current.Insert(i, newItem);
                        else
                            current.Add(newItem);
                    }
                    else
                    {
                        // Update content
                        updateAction(existing, newItem);
                        
                        // Fix position if necessary to match sorted list
                        int currentIndex = current.IndexOf(existing);
                        if (currentIndex != i)
                        {
                            current.Move(currentIndex, i);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error in syncCollection: {ex.Message}");
                // Fallback to clear if granular sync fails
                current.Clear();
                foreach (var item in newList) current.Add(item);
            }
        }
    }
}
