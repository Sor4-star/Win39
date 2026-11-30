using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Win39.Core.Services.System;

public sealed record CommandResult(int ExitCode, string StandardOutput, string StandardError);

public interface ICommandRunner
{
    Task<CommandResult> RunAsync(
        string fileName,
        string arguments,
        Action<string>? onOutput = null,
        CancellationToken ct = default);

    Task<CommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        Action<string>? onOutput = null,
        CancellationToken ct = default)
    {
        var joined = arguments is { Count: > 0 }
            ? string.Join(' ', arguments.Select(QuoteArgumentForDisplay))
            : string.Empty;
        return RunAsync(fileName, joined, onOutput, ct);
    }

    private static string QuoteArgumentForDisplay(string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }

        return arg.Any(char.IsWhiteSpace) || arg.Contains('"')
            ? $"\"{arg.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : arg;
    }
}
