using System;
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
}
