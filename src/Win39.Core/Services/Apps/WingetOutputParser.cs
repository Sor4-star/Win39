using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Win39.Core.Models;

namespace Win39.Core.Services.Apps;

public sealed partial class WingetOutputParser
{
    private enum ColumnKind
    {
        Unknown,
        Name,
        Id,
        Version,
        Available,
        Source,
        Match
    }

    private sealed record ColumnSpec(ColumnKind Kind, int StartIndex);

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled)]
    private static partial Regex AnsiEscapeRegex();

    [GeneratedRegex(@"\S+", RegexOptions.Compiled)]
    private static partial Regex HeaderTokenRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^\d+\s+(upgrade|upgrades|atualizaç|package|pacote)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FooterSummaryRegex();

    public IReadOnlyList<WingetPackageRow> ParseTable(string rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return [];
        }

        var cleaned = AnsiEscapeRegex().Replace(rawOutput, string.Empty);
        var lines = NormalizeLines(cleaned);
        var results = new List<WingetPackageRow>();

        List<ColumnSpec>? activeColumns = null;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];

            // Detect header line immediately followed by a dashed separator line
            if (i + 1 < lines.Count && IsDashedSeparator(lines[i + 1]))
            {
                var parsedHeader = TryParseHeader(line);
                if (parsedHeader is not null)
                {
                    activeColumns = parsedHeader;
                    i++; // Skip the separator line
                    continue;
                }
            }

            if (activeColumns is null)
            {
                continue;
            }

            if (IsNoiseOrFooterLine(line))
            {
                continue;
            }

            var row = TryParseRow(line, activeColumns);
            if (row is not null)
            {
                results.Add(row);
            }
        }

        return results;
    }

    private static List<string> NormalizeLines(string text)
    {
        var rawLines = text.Split('\n');
        var normalized = new List<string>(rawLines.Length);

        foreach (var rawLine in rawLines)
        {
            if (rawLine.Contains('\r'))
            {
                // Winget overwrites spinners/progress bars using '\r'.
                // Take the last non-whitespace segment to preserve column alignment of the final rendered text.
                var segments = rawLine.Split('\r');
                var chosen = string.Empty;
                for (var s = segments.Length - 1; s >= 0; s--)
                {
                    if (!string.IsNullOrWhiteSpace(segments[s]))
                    {
                        chosen = segments[s];
                        break;
                    }
                }

                normalized.Add(chosen);
            }
            else
            {
                normalized.Add(rawLine);
            }
        }

        return normalized;
    }

    private static bool IsDashedSeparator(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 10)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (ch != '-' && ch != '─')
            {
                return false;
            }
        }

        return true;
    }

    private static List<ColumnSpec>? TryParseHeader(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var matches = HeaderTokenRegex().Matches(line);
        if (matches.Count < 3)
        {
            return null;
        }

        var columns = new List<ColumnSpec>(matches.Count);
        var hasName = false;
        var hasId = false;

        foreach (Match match in matches)
        {
            var kind = ClassifyHeader(match.Value);
            if (kind == ColumnKind.Name) hasName = true;
            if (kind == ColumnKind.Id) hasId = true;
            columns.Add(new ColumnSpec(kind, match.Index));
        }

        return hasName && hasId ? columns : null;
    }

    private static ColumnKind ClassifyHeader(string token) =>
        token.Trim().ToLowerInvariant() switch
        {
            "name" or "nome" => ColumnKind.Name,
            "id" => ColumnKind.Id,
            "version" or "versão" or "versao" => ColumnKind.Version,
            "available" or "disponível" or "disponivel" => ColumnKind.Available,
            "source" or "origem" => ColumnKind.Source,
            "match" or "correspondência" or "correspondencia" => ColumnKind.Match,
            _ => ColumnKind.Unknown
        };

    private static bool IsNoiseOrFooterLine(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return true;
        }

        if (IsDashedSeparator(trimmed))
        {
            return true;
        }

        // Progress bar characters
        if (trimmed.Contains('█') || trimmed.Contains('▒') || trimmed.Contains('░'))
        {
            return true;
        }

        // Spinner-only lines (-, \, |, /)
        if (trimmed.Length <= 3 && trimmed.All(c => c is '-' or '\\' or '|' or '/' or ' '))
        {
            return true;
        }

        // Localized summary footers
        if (FooterSummaryRegex().IsMatch(trimmed))
        {
            return true;
        }

        return false;
    }

    private static WingetPackageRow? TryParseRow(string line, List<ColumnSpec> columns)
    {
        var row = TryParseRowFixedWidth(line, columns);
        if (row is not null)
        {
            return row;
        }

        return TryParseRowByMultiSpace(line, columns);
    }

    private static WingetPackageRow? TryParseRowFixedWidth(string line, List<ColumnSpec> columns)
    {
        string? name = null;
        string? id = null;
        string? version = null;
        string? available = null;
        string? source = null;

        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            if (col.StartIndex >= line.Length)
            {
                continue;
            }

            var endIndex = i + 1 < columns.Count
                ? Math.Min(columns[i + 1].StartIndex, line.Length)
                : line.Length;

            if (endIndex <= col.StartIndex)
            {
                continue;
            }

            // If this isn't the first column and the character right before StartIndex is non-whitespace,
            // fixed-width alignment was shifted by an overflowing previous column or prose line.
            if (i > 0 && col.StartIndex > 0 && !char.IsWhiteSpace(line[col.StartIndex - 1]))
            {
                return null;
            }

            var value = line[col.StartIndex..endIndex].Trim();
            AssignColumnValue(col.Kind, value, ref name, ref id, ref version, ref available, ref source);
        }

        return ValidateAndBuildRow(name, id, version, available, source);
    }

    private static WingetPackageRow? TryParseRowByMultiSpace(string line, List<ColumnSpec> columns)
    {
        var parts = MultiSpaceRegex().Split(line.Trim());
        if (parts.Length < 3)
        {
            return null;
        }

        string? name = null;
        string? id = null;
        string? version = null;
        string? available = null;
        string? source = null;

        var count = Math.Min(parts.Length, columns.Count);
        for (var i = 0; i < count; i++)
        {
            AssignColumnValue(columns[i].Kind, parts[i].Trim(), ref name, ref id, ref version, ref available, ref source);
        }

        return ValidateAndBuildRow(name, id, version, available, source);
    }

    private static void AssignColumnValue(
        ColumnKind kind,
        string value,
        ref string? name,
        ref string? id,
        ref string? version,
        ref string? available,
        ref string? source)
    {
        switch (kind)
        {
            case ColumnKind.Name:
                name = value;
                break;
            case ColumnKind.Id:
                id = value;
                break;
            case ColumnKind.Version:
                version = value;
                break;
            case ColumnKind.Available:
                available = value;
                break;
            case ColumnKind.Source:
                source = value;
                break;
        }
    }

    private static WingetPackageRow? ValidateAndBuildRow(
        string? name,
        string? id,
        string? version,
        string? available,
        string? source)
    {
        if (string.IsNullOrWhiteSpace(name) || !IsValidPackageId(id) || !IsValidVersion(version))
        {
            return null;
        }

        var normalizedAvailable = string.IsNullOrWhiteSpace(available) ? null : available;
        var normalizedSource = string.IsNullOrWhiteSpace(source) ? null : source;

        return new WingetPackageRow(
            name,
            id!,
            version!,
            normalizedAvailable,
            normalizedSource);
    }

    private static bool IsValidPackageId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length < 2)
        {
            return false;
        }

        var isArpOrMsix = id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase) ||
                          id.StartsWith("MSIX\\", StringComparison.OrdinalIgnoreCase);

        var hasLetterOrDigit = false;
        var hasDot = false;

        foreach (var ch in id)
        {
            if (char.IsWhiteSpace(ch))
            {
                return false;
            }

            if (char.IsAsciiLetterOrDigit(ch))
            {
                hasLetterOrDigit = true;
                continue;
            }

            if (ch == '.')
            {
                hasDot = true;
                continue;
            }

            if (ch is '-' or '_' or '+')
            {
                continue;
            }

            if (ch == '\\' && isArpOrMsix)
            {
                continue;
            }

            return false;
        }

        if (!hasLetterOrDigit)
        {
            return false;
        }

        // Standard winget IDs contain a dot (Publisher.Package), or are MS Store IDs (uppercase alphanumeric >= 10 chars), or ARP/MSIX IDs.
        var isStoreId = id.Length >= 10 && id.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c));
        return hasDot || isStoreId || isArpOrMsix;
    }

    private static bool IsValidVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        if (version.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            version.Equals("Desconhecido", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Versions should not be multi-word prose sentences (allow e.g. "< 1.2.3").
        var tokens = version.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length > 2)
        {
            return false;
        }

        var first = version[0];
        return char.IsAsciiDigit(first) || first is '<' or '>' or 'v' or 'V';
    }
}
