using System.Globalization;

namespace Win39.Core.Services.Personalization;

/// <summary>
/// HSV/HSB color conversion utilities and chroma-key premultiplication for BGRA bitmaps.
/// </summary>
public static class ColorMath
{
    public const string ChromaModeNone = "None";
    public const string ChromaModeRemoveBlack = "RemoveBlack";
    public const string ChromaModeRemoveWhite = "RemoveWhite";
    public const string ChromaModeAutoCorner = "AutoCorner";

    private const double FeatherRange = 24.0;

    /// <summary>
    /// Converts 8-bit RGB values into HSV/HSB where H is [0, 360) and S, V are [0, 100].
    /// </summary>
    public static (double H, double S, double V) RgbToHsv(byte r, byte g, byte b)
    {
        double rd = r / 255.0;
        double gd = g / 255.0;
        double bd = b / 255.0;

        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;

        double h = 0.0;
        if (delta > 1e-6)
        {
            if (Math.Abs(max - rd) < 1e-9)
                h = 60.0 * (((gd - bd) / delta) % 6.0);
            else if (Math.Abs(max - gd) < 1e-9)
                h = 60.0 * (((bd - rd) / delta) + 2.0);
            else
                h = 60.0 * (((rd - gd) / delta) + 4.0);

            if (h < 0.0)
                h += 360.0;
        }

        double s = max <= 1e-9 ? 0.0 : (delta / max) * 100.0;
        double v = max * 100.0;
        return (h, s, v);
    }

    /// <summary>
    /// Converts HSV/HSB (H in degrees, S and V in [0, 100]) to 8-bit RGB.
    /// </summary>
    public static (byte R, byte G, byte B) HsvToRgb(double h, double s, double v)
    {
        double hue = ((h % 360.0) + 360.0) % 360.0;
        double sat = Math.Clamp(s, 0.0, 100.0) / 100.0;
        double val = Math.Clamp(v, 0.0, 100.0) / 100.0;

        double c = val * sat;
        double x = c * (1.0 - Math.Abs(((hue / 60.0) % 2.0) - 1.0));
        double m = val - c;

        (double r1, double g1, double b1) = hue switch
        {
            < 60.0 => (c, x, 0.0),
            < 120.0 => (x, c, 0.0),
            < 180.0 => (0.0, c, x),
            < 240.0 => (0.0, x, c),
            < 300.0 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };

        byte r = (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255);
        byte g = (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255);
        byte b = (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255);
        return (r, g, b);
    }

    /// <summary>
    /// Formats RGB bytes as an uppercase #RRGGBB hex string.
    /// </summary>
    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>
    /// Parses #RGB, #RRGGBB, or #AARRGGBB hex strings into RGB bytes.
    /// </summary>
    public static bool TryParseHex(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        var clean = hex.Trim();
        if (clean.StartsWith('#'))
            clean = clean[1..];

        if (clean.Length == 3)
        {
            clean = $"{clean[0]}{clean[0]}{clean[1]}{clean[1]}{clean[2]}{clean[2]}";
        }
        else if (clean.Length == 8)
        {
            clean = clean[2..];
        }

        if (clean.Length != 6)
            return false;

        return byte.TryParse(clean[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
            && byte.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
            && byte.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }

    /// <summary>
    /// Applies optional background chroma-keying in-place on a BGRA32 buffer and premultiplies RGB channels for Pbgra32.
    /// </summary>
    public static void ApplyChromaKeyAndPremultiply(
        byte[] bgraPixels,
        string? mode,
        int tolerance,
        int width = 0,
        int height = 0)
    {
        ArgumentNullException.ThrowIfNull(bgraPixels);
        if (bgraPixels.Length < 4)
            return;

        int tol = Math.Clamp(tolerance, 0, 255);
        string effectiveMode = string.IsNullOrWhiteSpace(mode) ? ChromaModeNone : mode.Trim();

        bool applyKey = false;
        byte keyR = 0, keyG = 0, keyB = 0;

        if (string.Equals(effectiveMode, ChromaModeRemoveBlack, StringComparison.OrdinalIgnoreCase))
        {
            applyKey = true;
            keyR = keyG = keyB = 0;
        }
        else if (string.Equals(effectiveMode, ChromaModeRemoveWhite, StringComparison.OrdinalIgnoreCase))
        {
            applyKey = true;
            keyR = keyG = keyB = 255;
        }
        else if (string.Equals(effectiveMode, ChromaModeAutoCorner, StringComparison.OrdinalIgnoreCase))
        {
            applyKey = TrySampleCornerColor(bgraPixels, width, height, out keyR, out keyG, out keyB);
        }

        for (int i = 0; i + 3 < bgraPixels.Length; i += 4)
        {
            byte b = bgraPixels[i];
            byte g = bgraPixels[i + 1];
            byte r = bgraPixels[i + 2];
            byte a = bgraPixels[i + 3];

            if (applyKey && a > 0)
            {
                double dr = r - keyR;
                double dg = g - keyG;
                double db = b - keyB;
                double dist = Math.Sqrt((dr * dr) + (dg * dg) + (db * db));

                double keyFactor;
                if (dist <= tol)
                {
                    keyFactor = 0.0;
                }
                else if (dist < tol + FeatherRange)
                {
                    keyFactor = (dist - tol) / FeatherRange;
                }
                else
                {
                    keyFactor = 1.0;
                }

                a = (byte)Math.Clamp(Math.Round(a * keyFactor), 0, 255);
            }

            if (a == 0)
            {
                bgraPixels[i] = 0;
                bgraPixels[i + 1] = 0;
                bgraPixels[i + 2] = 0;
                bgraPixels[i + 3] = 0;
            }
            else if (a < 255)
            {
                double factor = a / 255.0;
                bgraPixels[i] = (byte)Math.Clamp(Math.Round(b * factor), 0, 255);
                bgraPixels[i + 1] = (byte)Math.Clamp(Math.Round(g * factor), 0, 255);
                bgraPixels[i + 2] = (byte)Math.Clamp(Math.Round(r * factor), 0, 255);
                bgraPixels[i + 3] = a;
            }
        }
    }

    private static bool TrySampleCornerColor(byte[] bgraPixels, int width, int height, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        int pixelCount = bgraPixels.Length / 4;
        if (pixelCount <= 0)
            return false;

        int[] candidateIndices = width > 1 && height > 1 && (width * height) <= pixelCount
            ? [0, width - 1, (height - 1) * width, (height * width) - 1]
            : [0];

        int sumR = 0, sumG = 0, sumB = 0, opaqueCount = 0;
        foreach (int idx in candidateIndices)
        {
            int offset = idx * 4;
            if (offset + 3 >= bgraPixels.Length)
                continue;

            if (bgraPixels[offset + 3] >= 128)
            {
                sumB += bgraPixels[offset];
                sumG += bgraPixels[offset + 1];
                sumR += bgraPixels[offset + 2];
                opaqueCount++;
            }
        }

        // If all sampled corners are already transparent, the PNG already has native alpha.
        if (opaqueCount == 0)
            return false;

        r = (byte)(sumR / opaqueCount);
        g = (byte)(sumG / opaqueCount);
        b = (byte)(sumB / opaqueCount);
        return true;
    }
}
