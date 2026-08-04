using System;
using System.IO;
using System.Reflection;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// §10 ui-interaction-rules: контраст WCAG AA (>=4.5 для обычного текста).
/// Проверяет известные пары текст/фон из MainWindow.xaml.
/// </summary>
public class UiReadabilityTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));
    private static readonly string XamlPath = Path.Combine(RepoRoot, "StageFiller", "MainWindow.xaml");

    private static double Luminance(string hex)
    {
        hex = hex.TrimStart('#');
        int r = Convert.ToInt32(hex.Substring(0, 2), 16);
        int g = Convert.ToInt32(hex.Substring(2, 2), 16);
        int b = Convert.ToInt32(hex.Substring(4, 2), 16);
        double Ch(int c)
        {
            double v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Ch(r) + 0.7152 * Ch(g) + 0.0722 * Ch(b);
    }

    private static double Contrast(string fg, string bg)
    {
        double l1 = Luminance(fg);
        double l2 = Luminance(bg);
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static string CompositeOver(string fg, string bg, string alphaHex)
    {
        double a = Convert.ToInt32(alphaHex, 16) / 255.0;
        int Mix(int c1, int c2) => (int)(a * c1 + (1 - a) * c2);
        fg = fg.TrimStart('#');
        bg = bg.TrimStart('#');
        int r = Mix(Convert.ToInt32(fg.Substring(0, 2), 16),
                    Convert.ToInt32(bg.Substring(0, 2), 16));
        int g = Mix(Convert.ToInt32(fg.Substring(2, 2), 16),
                    Convert.ToInt32(bg.Substring(2, 2), 16));
        int b = Mix(Convert.ToInt32(fg.Substring(4, 2), 16),
                    Convert.ToInt32(bg.Substring(4, 2), 16));
        return $"{r:X2}{g:X2}{b:X2}";
    }

    [Theory]
    [InlineData("666666", "FFFFFF", 4.5)]
    [InlineData("000000", "CAE5FF", 4.5)]
    [InlineData("000000", "E9E9E9", 4.5)]
    public void KnownPairs_MeetWcagAa(string fg, string bg, double min)
    {
        double r = Contrast(fg, bg);
        Assert.True(r >= min, $"Контраст {fg} на {bg} = {r:F2} < {min} (WCAG AA).");
    }

    [Fact]
    public void LoadingText_WhiteOnOverlayComposite_MeetsWcagAa()
    {
        string composite = CompositeOver("000000", "FFFFFF", "99");
        double r = Contrast("FFFFFF", composite);
        Assert.True(r >= 4.5, $"Загрузка: белый на {composite} = {r:F2} < 4.5.");
    }

    [Fact]
    public void StatusBar_NotUsingLowContrastGray()
    {
        var xaml = File.ReadAllText(XamlPath);
        Assert.DoesNotContain("Foreground=\"Gray\"", xaml);
        Assert.DoesNotContain("Foreground=\"#FF808080\"", xaml);
    }
}
