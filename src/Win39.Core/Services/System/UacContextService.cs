using System;
using System.Management;
using System.Security.Principal;

namespace Win39.Core.Services.System;

public sealed record UacContextInfo(
    bool IsElevated,
    string TokenUser,
    string? InteractiveUser,
    bool IsOverTheShoulderMismatch);

public sealed class UacContextService
{
    public UacContextInfo GetContextInfo()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        var isElevated = principal.IsInRole(WindowsBuiltInRole.Administrator);
        var tokenUser = identity.Name;
        var interactiveUser = TryGetInteractiveUser();

        var isMismatch = isElevated
            && !string.IsNullOrWhiteSpace(interactiveUser)
            && !string.Equals(tokenUser, interactiveUser, StringComparison.OrdinalIgnoreCase);

        return new UacContextInfo(isElevated, tokenUser, interactiveUser, isMismatch);
    }

    private static string? TryGetInteractiveUser()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT UserName FROM Win32_ComputerSystem");
            using var results = searcher.Get();
            foreach (var obj in results)
            {
                using (obj)
                {
                    var userName = obj["UserName"] as string;
                    if (!string.IsNullOrWhiteSpace(userName))
                    {
                        return userName;
                    }
                }
            }
        }
        catch
        {
            // WMI may be unavailable in restricted or headless environments.
        }

        return null;
    }
}
