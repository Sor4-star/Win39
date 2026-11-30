using System.IO;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;
using Xunit;

namespace Win39.Tests;

public sealed class XamlResourceValidationTests
{
    private static readonly Regex SymbolAttributeRegex = new(@"Symbol=""([^""]+)""", RegexOptions.Compiled);

    [Fact]
    public void AllXamlSymbolIcons_UseValidWpfUiSymbolRegularNames()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "Win39.App");
        var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories);

        Assert.NotEmpty(xamlFiles);

        var invalidSymbols = new List<string>();
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            foreach (Match match in SymbolAttributeRegex.Matches(content))
            {
                var symbolName = match.Groups[1].Value;
                if (!Enum.TryParse<SymbolRegular>(symbolName, ignoreCase: false, out _))
                {
                    var relativePath = Path.GetRelativePath(repoRoot, file);
                    invalidSymbols.Add($"{relativePath}: {symbolName}");
                }
            }
        }

        Assert.True(
            invalidSymbols.Count == 0,
            "Invalid Wpf.Ui.Controls.SymbolRegular values found in XAML:" + Environment.NewLine +
            string.Join(Environment.NewLine, invalidSymbols));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Win39.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate Win39.sln from test base directory.");
    }
}
