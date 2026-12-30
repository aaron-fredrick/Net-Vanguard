using System.ComponentModel;
using System.Diagnostics;
using NetVanguard.Core.Models;

namespace NetVanguard.Core.Services
{
    public class ProcessMapperService : IProcessMapperService
    {
        public NetworkApplication ResolveApplication(int processId)
        {
            if (processId <= 0)
                return new NetworkApplication { ProcessId = processId, ProcessName = "System", ExecutablePath = "System" };

            try
            {
                using var process = Process.GetProcessById(processId);
                return new NetworkApplication
                {
                    ProcessId = processId,
                    ProcessStartTime = process.StartTime,
                    ProcessName = process.ProcessName,
                    ExecutablePath = FindExecutablePath(process),
                    IsWindowsService = process.ProcessName.Equals("svchost", StringComparison.OrdinalIgnoreCase)
                };
            }
            catch (Exception ex) when (IsProcessUnavailable(ex))
            {
                return new NetworkApplication { ProcessId = processId, ProcessName = $"Unknown (PID {processId})" };
            }
        }

        public bool HasEnded(NetworkApplication application)
        {
            if (application.ProcessId <= 0) return false;

            try
            {
                using var process = Process.GetProcessById(application.ProcessId);
                return process.StartTime != application.ProcessStartTime;
            }
            catch (Win32Exception)
            {
                // Something is running, but Windows hides its start time. It is another process if the time was readable before.
                return application.ProcessStartTime != null;
            }
            catch (Exception ex) when (IsProcessUnavailable(ex))
            {
                return true;
            }
        }

        // Windows hides the location of some protected processes, even from administrators.
        private static string FindExecutablePath(Process process)
        {
            try
            {
                return process.MainModule?.FileName ?? string.Empty;
            }
            catch (Exception ex) when (IsProcessUnavailable(ex))
            {
                return string.Empty;
            }
        }

        // Closed before or while it was read, or protected by Windows.
        private static bool IsProcessUnavailable(Exception exception) =>
            exception is ArgumentException or InvalidOperationException or Win32Exception;
    }
}
