using Win39.Core.Services.Personalization;
using Xunit;

namespace Win39.Tests;

public sealed class WallpaperStudioColorAndAlphaTests
{
    [Theory]
    [InlineData(57, 197, 187)]   // #39C5BB Miku Teal
    [InlineData(255, 107, 157)]  // #FF6B9D Sakura Pink
    [InlineData(126, 200, 227)]  // #7EC8E3 Snow Cyan
    [InlineData(255, 255, 255)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 0, 0)]
    [InlineData(0, 255, 0)]
    [InlineData(0, 0, 255)]
    public void RgbToHsv_HsvToRgb_RoundTripsWithinOneUnit(byte r, byte g, byte b)
    {
        var (h, s, v) = ColorMath.RgbToHsv(r, g, b);
        var (rr, gg, bb) = ColorMath.HsvToRgb(h, s, v);

        Assert.InRange(Math.Abs(rr - r), 0, 1);
        Assert.InRange(Math.Abs(gg - g), 0, 1);
        Assert.InRange(Math.Abs(bb - b), 0, 1);
    }

    [Theory]
    [InlineData("#39C5BB", true, 57, 197, 187)]
    [InlineData("#fff", true, 255, 255, 255)]
    [InlineData("#FF112233", true, 17, 34, 51)]
    [InlineData("invalid", false, 0, 0, 0)]
    [InlineData("#12", false, 0, 0, 0)]
    public void TryParseHex_HandlesValidAndInvalidInputs(string input, bool expectedOk, byte expR, byte expG, byte expB)
    {
        var ok = ColorMath.TryParseHex(input, out var r, out var g, out var b);

        Assert.Equal(expectedOk, ok);
        if (expectedOk)
        {
            Assert.Equal(expR, r);
            Assert.Equal(expG, g);
            Assert.Equal(expB, b);
            Assert.Equal(ColorMath.ToHex(expR, expG, expB), ColorMath.ToHex(r, g, b));
        }
    }

    [Fact]
    public void ApplyChromaKeyAndPremultiply_RemoveBlack_StripsBlackAndPreservesSubject()
    {
        // Pixel 0: pure black opaque background (B=5, G=5, R=5, A=255)
        // Pixel 1: Miku teal opaque subject (B=187, G=197, R=57, A=255)
        byte[] bgra =
        [
            5, 5, 5, 255,
            187, 197, 57, 255
        ];

        ColorMath.ApplyChromaKeyAndPremultiply(bgra, ColorMath.ChromaModeRemoveBlack, tolerance: 36, width: 2, height: 1);

        Assert.Equal(0, bgra[3]);   // Black pixel stripped to transparent
        Assert.Equal(255, bgra[7]); // Teal pixel kept fully opaque
        Assert.Equal(57, bgra[6]);
    }

    [Fact]
    public void ApplyChromaKeyAndPremultiply_RemoveWhite_StripsWhite()
    {
        byte[] bgra =
        [
            252, 252, 252, 255,
            157, 107, 255, 255
        ];

        ColorMath.ApplyChromaKeyAndPremultiply(bgra, ColorMath.ChromaModeRemoveWhite, tolerance: 25, width: 2, height: 1);

        Assert.Equal(0, bgra[3]);
        Assert.Equal(255, bgra[7]);
    }

    [Fact]
    public void ApplyChromaKeyAndPremultiply_AutoCorner_PreservesNativeTransparentCorners()
    {
        // 2x2 image where corners are transparent (A=0) except one black foreground pixel at (1,0)?
        // Wait: with 2x2 all corners=[0,1,2,3]. Let's make a 3x3 image where all 4 corners are A=0, center is black foreground!
        byte[] bgra = new byte[9 * 4];
        // Center pixel index 4 is opaque dark ink (0,0,0,255)
        bgra[(4 * 4) + 3] = 255;

        ColorMath.ApplyChromaKeyAndPremultiply(bgra, ColorMath.ChromaModeAutoCorner, tolerance: 36, width: 3, height: 3);

        // Native alpha corners were A=0, so dark ink subject in the center MUST stay intact!
        Assert.Equal(255, bgra[(4 * 4) + 3]);
    }

    [Fact]
    public void ApplyChromaKeyAndPremultiply_None_PremultipliesSemiTransparentPixels()
    {
        // B=200, G=100, R=200, A=128 (~50% alpha)
        byte[] bgra = [200, 100, 200, 128];

        ColorMath.ApplyChromaKeyAndPremultiply(bgra, ColorMath.ChromaModeNone, tolerance: 0, width: 1, height: 1);

        Assert.Equal(128, bgra[3]);
        Assert.InRange(bgra[0], 99, 101);
        Assert.InRange(bgra[1], 49, 51);
        Assert.InRange(bgra[2], 99, 101);
    }
}
