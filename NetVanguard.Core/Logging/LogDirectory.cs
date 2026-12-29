using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NetVanguard.Core.Logging
{
    public static class LogDirectory
    {
        public static string DefaultPath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NetVanguard", "logs");
    }

    public static class SecureDirectory
    {
        /// <summary>
        /// Creates the folder. When running elevated, only administrators can write to it and only the
        /// current user can also read it, because the contents show which apps are in use.
        /// </summary>
        public static void EnsureExists(string path)
        {
            var directory = Directory.CreateDirectory(path);

            if (OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess)
                RestrictAccess(directory);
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
}
