using NetVanguard.Core.Logging;
using NetVanguard.Core.Services;
using NetVanguard.Daemon;
using NetVanguard.Daemon.Services;

// Two daemons would compete for the same pipes. Waiting briefly lets a restart overlap the old one closing.
using var singleInstance = new Mutex(initiallyOwned: false, @"Global\NetVanguard.Daemon");
if (!TryAcquire(singleInstance, TimeSpan.FromSeconds(5)))
{
    Console.Error.WriteLine("The Net-Vanguard daemon is already running.");
    return 1;
}

var builder = Host.CreateApplicationBuilder(args);

var fileLogging = new OtlpFileLoggerOptions { FileName = "daemon", ServiceName = "net-vanguard-daemon" };
builder.Configuration.GetSection("FileLogging").Bind(fileLogging);
builder.Logging.AddOtlpFile(fileLogging);

bool isCleanUp = args.Contains(WindowsCleanUp.Argument);

// Everything that changes Windows. The clean-up needs only these.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFirewallManagerService, WindowsFirewallService>();
builder.Services.AddSingleton<ApplicationBlockService>();
builder.Services.AddSingleton<IAddressResolver, AddressResolver>();
builder.Services.AddSingleton<EndpointBlockService>();
builder.Services.AddSingleton<IWindowsPowerShell>(_ => new WindowsPowerShell(isCleanUp ? WindowsCleanUp.PowerShellTimeout : WindowsPowerShell.DefaultTimeout));
builder.Services.AddSingleton<IQosThrottlingService, QosThrottlingService>();

if (isCleanUp)
{
    // Runs before the saved data is opened, because its drive can be missing.
    builder.Services.AddSingleton<WindowsCleanUp>();
    using var cleanUpHost = builder.Build();
    return cleanUpHost.Services.GetRequiredService<WindowsCleanUp>().TryRun() ? 0 : 1;
}

builder.Services.AddSingleton<IEtwMonitorService, EtwMonitorService>();
builder.Services.AddSingleton<IProcessMapperService, ProcessMapperService>();
builder.Services.AddSingleton<ITrafficAggregationService, TrafficAggregationService>();
builder.Services.AddSingleton<IPipeServerService, PipeServerService>();
builder.Services.AddSingleton<ICommandServerService, CommandServerService>();

var storage = new StorageOptions();
builder.Configuration.GetSection("Storage").Bind(storage);
string databasePath = storage.PrepareDatabase();
builder.Services.AddSingleton<IStatisticsService>(_ => new SqliteStatisticsService(databasePath));
builder.Services.AddSingleton<ILimitStore>(_ => new SqliteLimitStore(databasePath));

builder.Services.AddHostedService<QuotaTrackingEngine>();
builder.Services.AddHostedService<UploadLimitEnforcer>();
builder.Services.AddHostedService<UpdatedAppBlocker>();
builder.Services.AddHostedService<BlockedDomainRefresher>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<AppWatcher>();

var host = builder.Build();
var logger = host.Services.GetRequiredService<ILogger<Program>>();
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    logger.LogCritical(e.ExceptionObject as Exception, "The daemon is closing because of an unhandled error.");
    foreach (var provider in host.Services.GetServices<ILoggerProvider>()) provider.Dispose();
};

host.Run();
return 0;

static bool TryAcquire(Mutex mutex, TimeSpan timeout)
{
    try
    {
        return mutex.WaitOne(timeout);
    }
    catch (AbandonedMutexException)
    {
        // The previous daemon ended without releasing it, so it is ours now.
        return true;
    }
}
