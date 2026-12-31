using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NetVanguard.Core.Storage;

public static class SecureDirectory
{
    /// <summary>
    /// Creates the folder. When running elevated, only administrators can write to it and only the
    /// current user can also read it, because the contents show which apps are in use.
    /// </summary>
    public static void EnsureExists(string path)
    {
        var directory = Directory.CreateDirectory(path);

        if (OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess && SupportsPermissions(directory.FullName))
            RestrictAccess(directory);
    }

    /// <summary>False on network folders and on drives formatted for sharing between systems, such as most USB sticks.</summary>
    public static bool SupportsPermissions(string path)
    {
        string root = Path.GetPathRoot(path)!;
        return !root.StartsWith(@"\\") && new DriveInfo(root).DriveFormat is "NTFS" or "ReFS";
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictAccess(DirectoryInfo directory)
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        Allow(security, administrators, FileSystemRights.FullControl);
        Allow(security, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);

        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is { } currentUser)
            Allow(security, currentUser, FileSystemRights.ReadAndExecute);

        directory.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void Allow(DirectorySecurity security, SecurityIdentifier account, FileSystemRights rights) =>
        security.AddAccessRule(new FileSystemAccessRule(
            account, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
}
