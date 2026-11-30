using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NAudio.Wave;

namespace Win39.Core.Services.Personalization;

public static class MediaConversionHelper
{
    public static string ExtractFirstCursorFromZip(string filePath, string destDir)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("Cursor file or archive not found.", filePath);
        }

        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".cur", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".ani", StringComparison.OrdinalIgnoreCase))
        {
            return filePath;
        }

        if (!string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Unsupported cursor file '{Path.GetFileName(filePath)}'. Expected .cur, .ani, or .zip.");
        }

        Directory.CreateDirectory(destDir);
        using var archive = ZipFile.OpenRead(filePath);
        var entry = archive.Entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Name))
            .OrderByDescending(e => e.Name.EndsWith(".ani", StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(e =>
                e.Name.EndsWith(".ani", StringComparison.OrdinalIgnoreCase) ||
                e.Name.EndsWith(".cur", StringComparison.OrdinalIgnoreCase));

        if (entry is null)
        {
            throw new InvalidOperationException($"No .cur or .ani files found inside '{Path.GetFileName(filePath)}'.");
        }

        var outPath = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(filePath)}-{Path.GetFileName(entry.Name)}");
        entry.ExtractToFile(outPath, overwrite: true);
        return outPath;
    }

    public static string EnsureWavFile(string audioFilePath, string destDir)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
        {
            throw new FileNotFoundException("Audio file not found.", audioFilePath);
        }

        if (string.Equals(Path.GetExtension(audioFilePath), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            return audioFilePath;
        }

        Directory.CreateDirectory(destDir);
        var wavPath = Path.Combine(destDir, Path.GetFileNameWithoutExtension(audioFilePath) + ".wav");
        using var reader = new MediaFoundationReader(audioFilePath);
        WaveFileWriter.CreateWaveFile16(wavPath, reader.ToSampleProvider());
        return wavPath;
    }
}
