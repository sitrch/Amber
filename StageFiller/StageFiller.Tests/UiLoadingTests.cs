using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// §1 ui-interaction-rules: индикация загрузки. В StageFiller — LoadingOverlay
/// (Border с полупрозрачным фоном + текст), видимая при IsLoading=True.
/// </summary>
public class UiLoadingTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(Assembly.GetExecutingAssembly().Location,
            "..", "..", "..", "..", ".."));
    private static readonly string XamlPath = Path.Combine(RepoRoot, "StageFiller", "MainWindow.xaml");

    [Fact]
    public void LoadingIndicatorExists_AndBoundToIsLoading()
    {
        var xaml = File.ReadAllText(XamlPath);
        Assert.Contains("LoadingOverlay", xaml);
        Assert.Contains("IsLoading", xaml);
        // DataTrigger переключает Visibility по IsLoading
        Assert.Contains("Binding IsLoading", xaml);
    }

    [Fact]
    public void ViewModel_HasIsLoadingFlag()
    {
        var vmType = typeof(MainViewModel);
        var prop = vmType.GetProperty("IsLoading");
        Assert.NotNull(prop);
        Assert.Equal(typeof(bool), prop!.PropertyType);
    }
}
