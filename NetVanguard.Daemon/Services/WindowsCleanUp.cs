namespace NetVanguard.Daemon.Services;

/// <summary>
/// Takes back every change made to Windows. The uninstaller runs it, because blocks would otherwise stay in place
/// with no app left to remove them.
/// </summary>
public sealed class WindowsCleanUp(
    ApplicationBlockService applications, EndpointBlockService endpoints, IQosThrottlingService throttling, ILogger<WindowsCleanUp> logger)
{
    /// <summary>Starts the service only to clean up. Without it, the service runs normally.</summary>
    public const string Argument = "--clean-up";

    /// <summary>Long, because nothing tries again after the program is removed, and a slow PC can need more than 15 seconds.</summary>
    public static readonly TimeSpan PowerShellTimeout = TimeSpan.FromMinutes(2);

    /// <summary>Returns false when something could not be removed. The rest is still removed.</summary>
    public bool TryRun()
    {
        bool succeeded = true;
        foreach (var remove in new Action[] { applications.RemoveAllBlocks, endpoints.RemoveAllBlocks, throttling.RemoveAllUploadLimits })
        {
            try
            {
                remove();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not remove all blocks and upload limits.");
                succeeded = false;
            }
        }
        return succeeded;
    }
}
