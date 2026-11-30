using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Win39.Core.Services.System;

internal static class ProtectedStorageAcl
{
    public static void ApplyAdminOnlyDirectoryAclIfElevated(
        string directory,
        bool isPortable,
        ILogService log,
        string logSource)
    {
        if (isPortable || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
            {
                return;
            }

            var dirInfo = new DirectoryInfo(directory);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

            security.AddAccessRule(new FileSystemAccessRule(
                admins,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                system,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));

            dirInfo.SetAccessControl(security);
        }
        catch (Exception ex)
        {
            log.Warn(logSource, $"Unable to apply admin-only ACL to '{directory}': {ex.Message}");
        }
    }
}
