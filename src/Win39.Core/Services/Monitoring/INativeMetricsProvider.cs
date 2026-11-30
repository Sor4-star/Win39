using System;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;

namespace Win39.Core.Services.Monitoring;

public interface INativeMetricsProvider : IDisposable
{
    Task<HardwareSnapshot> SampleAsync(CancellationToken ct = default);

    Task<HardwareInventory> GetInventoryAsync(CancellationToken ct = default);
}
