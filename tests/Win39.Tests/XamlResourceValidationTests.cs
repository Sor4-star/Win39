using System.IO;
using System.Text.RegularExpressions;
using Wpf.Ui.Controls;
using Xunit;

namespace Win39.Tests;

public sealed class XamlResourceValidationTests
{
    private static readonly Regex SymbolAttributeRegex = new(@"Symbol=""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex StaticResourceRegex = new(@"\{StaticResource\s+([^}\s,]+)\}", RegexOptions.Compiled);
    private static readonly Regex ResourceKeyDefRegex = new(@"x:Key=""([^""]+)""", RegexOptions.Compiled);

    [Fact]
    public void AllXamlStaticResources_ExistInAppDictionaries()
    {
        var repoRoot = FindRepoRoot();
        var appDir = Path.Combine(repoRoot, "src", "Win39.App");
        var xamlFiles = Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories);

        var definedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            foreach (Match m in ResourceKeyDefRegex.Matches(content))
            {
                definedKeys.Add(m.Groups[1].Value);
            }
        }

        var missing = new List<string>();
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            foreach (Match m in StaticResourceRegex.Matches(content))
            {
                var key = m.Groups[1].Value;
                if (!definedKeys.Contains(key))
                {
                    missing.Add($"{Path.GetRelativePath(repoRoot, file)}: {key}");
                }
            }
        }

        Assert.True(
            missing.Count == 0,
            "Undefined StaticResource keys referenced in XAML:" + Environment.NewLine +
            string.Join(Environment.NewLine, missing));
    }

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

    [Fact]
    public void NoViewsUseAmbiguousAncestorUserControl()
    {
        var repoRoot = FindRepoRoot();
        var viewsDir = Path.Combine(repoRoot, "src", "Win39.App", "Views");
        var xamlFiles = Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories);

        Assert.NotEmpty(xamlFiles);

        var violations = new List<string>();
        foreach (var file in xamlFiles)
        {
            var content = File.ReadAllText(file);
            if (content.Contains("AncestorType=UserControl", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(Path.GetRelativePath(repoRoot, file));
            }
        }

        Assert.True(
            violations.Count == 0,
            "Views must not use AncestorType=UserControl (GlassCard is a UserControl and shadows Page DataContext):" +
            Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void LocalizedStringDictionaries_HaveExactKeyParity()
    {
        var repoRoot = FindRepoRoot();
        var resDir = Path.Combine(repoRoot, "src", "Win39.App", "Resources");
        var ptFile = Path.Combine(resDir, "Strings.pt-BR.xaml");
        var enFile = Path.Combine(resDir, "Strings.en-US.xaml");

        var ptKeys = ResourceKeyDefRegex.Matches(File.ReadAllText(ptFile))
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        var enKeys = ResourceKeyDefRegex.Matches(File.ReadAllText(enFile))
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var missingInEn = ptKeys.Except(enKeys).ToArray();
        var missingInPt = enKeys.Except(ptKeys).ToArray();

        Assert.True(missingInEn.Length == 0, "Keys in pt-BR missing from en-US: " + string.Join(", ", missingInEn));
        Assert.True(missingInPt.Length == 0, "Keys in en-US missing from pt-BR: " + string.Join(", ", missingInPt));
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
