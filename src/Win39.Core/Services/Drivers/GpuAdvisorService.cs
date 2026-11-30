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
    public const string AmdChipsetOfficialUrl = "https://www.amd.com/en/support/download/drivers.html#chipsets";
    public const string IntelWingetId = "Intel.IntelDriverAndSupportAssistant";
    public const string IntelOfficialUrl = "https://www.intel.com/content/www/us/en/support/detect.html";
    public const string IntelChipsetOfficialUrl = "https://www.intel.com/content/www/us/en/download/19347/chipset-inf-utility.html";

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

    public IReadOnlyList<GpuRecommendation> AnalyzeChipsetAndPlatform(
        IEnumerable<string> processorAndSystemDevices,
        string? motherboardVendor = null)
    {
        ArgumentNullException.ThrowIfNull(processorAndSystemDevices);

        var recommendations = new List<GpuRecommendation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in processorAndSystemDevices)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var name = raw.Trim();
            if ((name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase) ||
                 name.Contains("Threadripper", StringComparison.OrdinalIgnoreCase)) &&
                seen.Add("AMD-Chipset"))
            {
                recommendations.Add(new GpuRecommendation(
                    Vendor: "AMD Chipset",
                    DetectedAdapter: name,
                    TitlePt: "Drivers de Chipset AMD (AM4 / AM5 / Ryzen)",
                    TitleEn: "AMD Chipset Drivers (AM4 / AM5 / Ryzen)",
                    WingetId: null,
                    OfficialUrl: AmdChipsetOfficialUrl));
            }
            else if ((name.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
                      (name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Xeon", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Pentium", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Celeron", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Chipset", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("LPC", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("SMBus", StringComparison.OrdinalIgnoreCase))) &&
                     seen.Add("Intel-Chipset"))
            {
                recommendations.Add(new GpuRecommendation(
                    Vendor: "Intel Chipset",
                    DetectedAdapter: name,
                    TitlePt: "Drivers de Chipset Intel (Chipset INF / Assistente Oficial)",
                    TitleEn: "Intel Chipset Drivers (Chipset INF / Support Assistant)",
                    WingetId: IntelWingetId,
                    OfficialUrl: IntelChipsetOfficialUrl));
            }
        }

        if (!string.IsNullOrWhiteSpace(motherboardVendor))
        {
            var oem = ResolveOemSupport(motherboardVendor.Trim());
            if (oem is not null && seen.Add($"OEM-{oem.Vendor}"))
            {
                recommendations.Add(oem);
            }
        }

        return recommendations;
    }

    private static GpuRecommendation? ResolveOemSupport(string vendor)
    {
        if (vendor.Contains("ASUS", StringComparison.OrdinalIgnoreCase) || vendor.Contains("ASUSTeK", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("ASUS", vendor, "Suporte Oficial ASUS (Chipset / BIOS / LAN / Áudio)", "ASUS Official Support (Chipset / BIOS / LAN / Audio)", null, "https://www.asus.com/support/download-center/");
        if (vendor.Contains("MSI", StringComparison.OrdinalIgnoreCase) || vendor.Contains("Micro-Star", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("MSI", vendor, "Suporte Oficial MSI (Chipset / BIOS / Drivers)", "MSI Official Support (Chipset / BIOS / Drivers)", null, "https://www.msi.com/support/download/");
        if (vendor.Contains("Gigabyte", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("Gigabyte", vendor, "Suporte Oficial Gigabyte (Chipset / BIOS / Drivers)", "Gigabyte Official Support (Chipset / BIOS / Drivers)", null, "https://www.gigabyte.com/Support");
        if (vendor.Contains("ASRock", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("ASRock", vendor, "Suporte Oficial ASRock (Chipset / BIOS / Drivers)", "ASRock Official Support (Chipset / BIOS / Drivers)", null, "https://www.asrock.com/support/");
        if (vendor.Contains("Lenovo", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("Lenovo", vendor, "Suporte Oficial Lenovo (Chipset / Drivers)", "Lenovo Official Support (Chipset / Drivers)", "Lenovo.SystemUpdate", "https://pcsupport.lenovo.com/");
        if (vendor.Contains("Dell", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("Dell", vendor, "Suporte Oficial Dell (Chipset / Command Update)", "Dell Official Support (Chipset / Command Update)", "Dell.CommandUpdate", "https://www.dell.com/support/home/");
        if (vendor.Contains("HP", StringComparison.OrdinalIgnoreCase) || vendor.Contains("Hewlett", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("HP", vendor, "Suporte Oficial HP (Chipset / Drivers)", "HP Official Support (Chipset / Drivers)", null, "https://support.hp.com/drivers");
        if (vendor.Contains("Acer", StringComparison.OrdinalIgnoreCase))
            return new GpuRecommendation("Acer", vendor, "Suporte Oficial Acer (Chipset / Drivers)", "Acer Official Support (Chipset / Drivers)", null, "https://www.acer.com/support/drivers-and-manuals");

        return null;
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
