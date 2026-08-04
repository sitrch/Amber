using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller (§1 ui-interaction-rules): индикация загрузки.
/// В LinearCut — Border loadingIndicator (DataSettingsControl.xaml) с текстом loadingText.
/// </summary>
public class UiLoadingTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));
    private static readonly string XamlPath = Path.Combine(RepoRoot, "Controls", "DataSettingsControl.xaml");
    private static readonly string CodePath = Path.Combine(RepoRoot, "Controls", "DataSettingsControl.xaml.cs");

    [Fact]
    public void LoadingIndicatorExists_AndIsManipulatedFromCode()
    {
        var xaml = File.ReadAllText(XamlPath);
        Assert.Contains("loadingIndicator", xaml);
        Assert.Contains("loadingText", xaml);
        Assert.Contains("Visibility=\"Collapsed\"", xaml);

        // Код обязан показывать/скрывать индикатор при длительных операциях
        var code = File.ReadAllText(CodePath);
        Assert.Contains("loadingIndicator.Visibility = Visibility.Visible", code);
        Assert.Contains("loadingIndicator.Visibility = Visibility.Collapsed", code);
    }
}
