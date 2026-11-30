namespace Win39.Core.Models;

public sealed class AppSettings
{
    public string SkinId { get; set; } = "classic-miku";

    public string Language { get; set; } = "pt-BR";

    public bool AutoCreateRestorePoint { get; set; } = true;

    public bool AutoRestartExplorer { get; set; } = true;

    public bool ShowLogConsole { get; set; } = false;
}
