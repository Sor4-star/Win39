using System;
using Microsoft.Win32;

namespace Win39.Core.Services.Monitoring;

public sealed class PawnIoDetector : IPawnIoDetector
{
    private const string PawnIoServiceKeyPath = @"SYSTEM\CurrentControlSet\Services\PawnIO";

    public bool IsInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(PawnIoServiceKeyPath, writable: false);
            return key is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
