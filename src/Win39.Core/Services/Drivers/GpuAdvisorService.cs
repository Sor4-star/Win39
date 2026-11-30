using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;

namespace Win39.Core.Services.Drivers;

public sealed class GpuAdvisorService
{
    public const string NvidiaWingetId = "TechPowerUp.NVCleanstall";
    public const string NvidiaOfficialUrl = "https://www.nvidia.com/Download/index.aspx";
    public const string AmdOfficialUrl = "https://www.amd.com/en/support/download/drivers.html";
    public const string IntelWingetId = "Intel.IntelDriverAndSupportAssistant";
    public const string IntelOfficialUrl = "https://www.intel.com/content/www/us/en/support/detect.html";

    public IReadOnlyList<GpuRecommendation> AnalyzeAdapters(IEnumerable<string> adapterNames)
    {
        ArgumentNullException.ThrowIfNull(adapterNames);

        var recommendations = new List<GpuRecommendation>();
        var seenVendors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawAdapter in adapterNames)
        {
            if (string.IsNullOrWhiteSpace(rawAdapter))
            {
                continue;
            }

            var adapter = rawAdapter.Trim();
            if (adapter.Contains("Microsoft Basic Display Adapter", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (IsNvidia(adapter))
            {
                if (seenVendors.Add("NVIDIA"))
                {
                    recommendations.Add(new GpuRecommendation(
                        Vendor: "NVIDIA",
                        DetectedAdapter: adapter,
                        TitlePt: "Drivers NVIDIA (NVCleanstall / Site Oficial)",
                        TitleEn: "NVIDIA Drivers (NVCleanstall / Official Site)",
                        WingetId: NvidiaWingetId,
                        OfficialUrl: NvidiaOfficialUrl));
                }
            }
            else if (IsAmd(adapter))
            {
                if (seenVendors.Add("AMD"))
                {
                    recommendations.Add(new GpuRecommendation(
                        Vendor: "AMD",
                        DetectedAdapter: adapter,
                        TitlePt: "Drivers AMD Radeon (Adrenalin Oficial)",
                        TitleEn: "AMD Radeon Drivers (Official Adrenalin)",
                        WingetId: null,
                        OfficialUrl: AmdOfficialUrl));
                }
            }
            else if (IsIntel(adapter))
            {
                if (seenVendors.Add("Intel"))
                {
                    recommendations.Add(new GpuRecommendation(
                        Vendor: "Intel",
                        DetectedAdapter: adapter,
                        TitlePt: "Drivers Intel (Assistente de Driver e Suporte)",
                        TitleEn: "Intel Drivers (Driver & Support Assistant)",
                        WingetId: IntelWingetId,
                        OfficialUrl: IntelOfficialUrl));
                }
            }
        }

        return recommendations;
    }

    public Task<BatchOperationResult> InstallRecommendedToolAsync(
        GpuRecommendation recommendation,
        WingetService wingetService,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(recommendation);
        ArgumentNullException.ThrowIfNull(wingetService);

        if (string.IsNullOrWhiteSpace(recommendation.WingetId))
        {
            return Task.FromResult(new BatchOperationResult(
                Succeeded: 0,
                Failed: 0,
                FailedItems: [],
                Messages: [$"No Winget package configured for {recommendation.Vendor}; open {recommendation.OfficialUrl}."]));
        }

        return wingetService.InstallBatchAsync([recommendation.WingetId], onLog: onLog, ct: ct);
    }

    private static bool IsNvidia(string adapter) =>
        adapter.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
        adapter.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ||
        adapter.Contains("Quadro", StringComparison.OrdinalIgnoreCase);

    private static bool IsAmd(string adapter) =>
        adapter.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
        adapter.Contains("Radeon", StringComparison.OrdinalIgnoreCase);

    private static bool IsIntel(string adapter) =>
        adapter.Contains("Intel", StringComparison.OrdinalIgnoreCase);
}
