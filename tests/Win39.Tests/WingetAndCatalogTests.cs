using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class WingetAndCatalogTests
{
    private sealed class FakeCommandRunner : ICommandRunner
    {
        private readonly Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>> _handler;

        public List<(string FileName, string Arguments)> Invocations { get; } = [];

        public FakeCommandRunner(Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>> handler)
        {
            _handler = handler;
        }

        public Task<CommandResult> RunAsync(
            string fileName,
            string arguments,
            Action<string>? onOutput = null,
            CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            return _handler(fileName, arguments, onOutput, ct);
        }
    }

    [Fact]
    public void AppCatalogService_LoadsCuratedAppsAndPresets()
    {
        var catalog = new AppCatalogService();

        var apps = catalog.GetCuratedApps();
        var categories = catalog.GetCategories();

        Assert.True(apps.Count >= 40, $"Expected at least 40 curated apps, found {apps.Count}.");

        string[] expectedCategories =
        [
            "Browsers",
            "Development",
            "Gaming",
            "Media",
            "Utilities",
            "Communication",
            "Productivity",
            "Runtimes"
        ];

        foreach (var category in expectedCategories)
        {
            Assert.Contains(category, categories);
            Assert.Contains(apps, a => a.Category == category);
        }

        Assert.Equal(expectedCategories.Length, categories.Count);

        // Verify all apps have required metadata and unique IDs
        var uniqueIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            Assert.False(string.IsNullOrWhiteSpace(app.Id));
            Assert.DoesNotContain(' ', app.Id);
            Assert.True(uniqueIds.Add(app.Id), $"Duplicate app ID found: {app.Id}");
            Assert.False(string.IsNullOrWhiteSpace(app.Name));
            Assert.False(string.IsNullOrWhiteSpace(app.DescriptionPt));
            Assert.False(string.IsNullOrWhiteSpace(app.DescriptionEn));
            Assert.Contains(app.Category, expectedCategories);
        }

        // Verify presets
        foreach (var preset in new[] { "Essential", "Gamer", "Dev" })
        {
            var presetIds = catalog.GetPresetAppIds(preset);
            Assert.NotEmpty(presetIds);
            foreach (var id in presetIds)
            {
                Assert.Contains(id, uniqueIds);
            }
        }
    }

    [Fact]
    public void WingetOutputParser_ParsesSearchOutputWithSpinnersAndProgressNoise()
    {
        var rawOutput =
            "   - \r   \\ \r   | \r   / \r   ██████████████████████████████  100%\r\n" +
            "   -\r\n" +
            "   \\\r\n" +
            "   |\r\n" +
            "   /\r\n" +
            "  ████████████████████░░░░░░░░░░  65%\r\n" +
            "Name                                    Id                               Version        Match                Source\r\n" +
            "-------------------------------------------------------------------------------------------------------------------\r\n" +
            "Mozilla Firefox                         Mozilla.Firefox                  126.0          Tag: browser         winget\r\n" +
            "Google Chrome                           Google.Chrome                    125.0.6422.78  Tag: web-browser     winget\r\n" +
            "Visual Studio Code                      Microsoft.VisualStudioCode       1.89.1                              winget\r\n";

        var parser = new WingetOutputParser();
        var rows = parser.ParseTable(rawOutput);

        Assert.Equal(3, rows.Count);

        Assert.Equal("Mozilla Firefox", rows[0].Name);
        Assert.Equal("Mozilla.Firefox", rows[0].Id);
        Assert.Equal("126.0", rows[0].Version);
        Assert.Null(rows[0].AvailableVersion);
        Assert.Equal("winget", rows[0].Source);

        Assert.Equal("Google Chrome", rows[1].Name);
        Assert.Equal("Google.Chrome", rows[1].Id);
        Assert.Equal("125.0.6422.78", rows[1].Version);
        Assert.Equal("winget", rows[1].Source);

        Assert.Equal("Visual Studio Code", rows[2].Name);
        Assert.Equal("Microsoft.VisualStudioCode", rows[2].Id);
        Assert.Equal("1.89.1", rows[2].Version);
        Assert.Equal("winget", rows[2].Source);
    }

    [Fact]
    public void WingetOutputParser_ParsesLocalizedUpgradeTable_AndIgnoresFooterLines()
    {
        var rawOutput = """
               -
               \
               |
               /
            Nome                                  Id                           Versão          Disponível      Origem
            ---------------------------------------------------------------------------------------------------------
            7-Zip                                 7zip.7zip                    23.01           24.06           winget
            Git                                   Git.Git                      2.44.0          2.45.1          winget
            Discord                               Discord.Discord              1.0.9042        1.0.9145        winget
            3 atualizações disponíveis.

            1 pacote(s) têm números de versão que não podem ser determinados. Use --include-unknown para ver todos os resultados.
            """;

        var parser = new WingetOutputParser();
        var rows = parser.ParseTable(rawOutput);

        Assert.Equal(3, rows.Count);

        Assert.Equal("7-Zip", rows[0].Name);
        Assert.Equal("7zip.7zip", rows[0].Id);
        Assert.Equal("23.01", rows[0].Version);
        Assert.Equal("24.06", rows[0].AvailableVersion);
        Assert.Equal("winget", rows[0].Source);

        Assert.Equal("Git", rows[1].Name);
        Assert.Equal("Git.Git", rows[1].Id);
        Assert.Equal("2.44.0", rows[1].Version);
        Assert.Equal("2.45.1", rows[1].AvailableVersion);
        Assert.Equal("winget", rows[1].Source);

        Assert.Equal("Discord", rows[2].Name);
        Assert.Equal("Discord.Discord", rows[2].Id);
        Assert.Equal("1.0.9042", rows[2].Version);
        Assert.Equal("1.0.9145", rows[2].AvailableVersion);
        Assert.Equal("winget", rows[2].Source);
    }

    [Fact]
    public async Task WingetService_InstallBatchAsync_RunsSequentialWingetCommandsAndReportsProgress()
    {
        var log = new LogService();
        var receivedLogs = new List<string>();
        var progressUpdates = new List<BatchProgress>();
        var progress = new SyncProgress<BatchProgress>(p => progressUpdates.Add(p));

        var runner = new FakeCommandRunner((file, args, onOut, ct) =>
        {
            onOut?.Invoke($"Running: {file} {args}");
            if (args.Contains("Broken.Package", StringComparison.Ordinal))
            {
                return Task.FromResult(new CommandResult(1, "", "Package not found"));
            }

            return Task.FromResult(new CommandResult(0, "Successfully installed", ""));
        });

        var service = new WingetService(runner, log);
        var ids = new[] { "Mozilla.Firefox", "Broken.Package", "7zip.7zip" };

        var result = await service.InstallBatchAsync(ids, progress, msg => receivedLogs.Add(msg));

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.Single(result.FailedItems);
        Assert.Equal("Broken.Package", result.FailedItems[0]);

        Assert.Equal(3, runner.Invocations.Count);
        Assert.All(runner.Invocations, inv =>
        {
            Assert.Equal("winget", inv.FileName);
            Assert.Contains("install", inv.Arguments);
            Assert.Contains("--accept-package-agreements", inv.Arguments);
            Assert.Contains("--accept-source-agreements", inv.Arguments);
            Assert.Contains("--disable-interactivity", inv.Arguments);
        });

        Assert.Contains("Mozilla.Firefox", runner.Invocations[0].Arguments);
        Assert.Contains("Broken.Package", runner.Invocations[1].Arguments);
        Assert.Contains("7zip.7zip", runner.Invocations[2].Arguments);

        Assert.NotEmpty(progressUpdates);
        Assert.Equal(3, progressUpdates[^1].Completed);
        Assert.Equal(3, progressUpdates[^1].Total);
        Assert.NotEmpty(receivedLogs);
    }

    [Fact]
    public async Task WingetService_CheckStatusAsync_HandlesMissingWingetGracefully()
    {
        var log = new LogService();
        var runner = new FakeCommandRunner((_, _, _, _) =>
            throw new Win32Exception(2, "The system cannot find the file specified."));

        var service = new WingetService(runner, log);
        var status = await service.CheckStatusAsync();

        Assert.False(status.IsAvailable);
        Assert.Null(status.Version);
        Assert.False(string.IsNullOrWhiteSpace(status.Message));
    }

    [Theory]
    [InlineData("Mozilla.Firefox", true)]
    [InlineData("7zip.7zip", true)]
    [InlineData("Notepad++.Notepad++", true)]
    [InlineData("Microsoft.VCRedist.2015+.x64", true)]
    [InlineData("pkg\\", false)]
    [InlineData("pkg --force", false)]
    [InlineData("a", false)]
    [InlineData("", false)]
    public void WingetService_IsValidPackageId_ValidatesStrictPattern(string id, bool expected)
    {
        Assert.Equal(expected, WingetService.IsValidPackageId(id));
    }

    [Fact]
    public async Task WingetService_InstallBatchAsync_RejectsInvalidPackageIdsWithoutInvokingRunner()
    {
        var log = new LogService();
        var runner = new FakeCommandRunner((_, _, _, _) =>
            Task.FromResult(new CommandResult(0, string.Empty, string.Empty)));
        var service = new WingetService(runner, log);

        var result = await service.InstallBatchAsync(["bad\\", "bad --silent", "Mozilla.Firefox"]);

        Assert.Equal(1, result.Succeeded);
        Assert.Equal(2, result.Failed);
        Assert.Single(runner.Invocations);
        Assert.Contains("Mozilla.Firefox", runner.Invocations[0].Arguments);
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
