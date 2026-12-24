using HR.Services.Data;

namespace HR.Tests;

public class CareerCardFillTests
{
    [Fact]
    public void Batches_CoverEveryPersonOnceAndInOrder()
    {
        var batches = CareerCardFill.Batches(2000, 16);
        Assert.True(CareerCardFill.CoversEveryIndex(2000, batches));
        Assert.Equal(2000, batches.Sum(batch => batch.Count));
        Assert.Equal(0, batches[0].Start);
        Assert.Equal(1999, batches[^1].Start + batches[^1].Count - 1);
    }

    [Fact]
    public void Batches_KeepAnEmptyListEmpty()
    {
        Assert.Empty(CareerCardFill.Batches(0));
        Assert.True(CareerCardFill.CoversEveryIndex(0, CareerCardFill.Batches(0)));
    }

    [Fact]
    public void CareerPage_VirtualizesThePlanListAndDoesNotBuildHiddenTabs()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Pages", "CareerDevelopmentPage.xaml.cs"));

        var idpStart = xaml.IndexOf("x:Name=\"IdpItems\"", StringComparison.Ordinal);
        Assert.True(idpStart > 0);
        var idpBlock = xaml.Substring(idpStart, 700);
        Assert.Contains("VirtualizingStackPanel", idpBlock);
        Assert.Contains("VirtualizationMode=\"Recycling\"", idpBlock);
        Assert.Contains("CanContentScroll=\"True\"", idpBlock);
        Assert.DoesNotContain("<ScrollViewer", xaml.Substring(Math.Max(0, idpStart - 180), 180));

        Assert.Contains("x:Name=\"NineBoxScroll\"", xaml);
        Assert.Contains("Box1Items", xaml);
        Assert.Contains("BindVisibleTabAsync", code);
        Assert.Contains("DispatcherPriority.Background", code);
        Assert.Contains("CareerCardFill.Batches", code);
        Assert.DoesNotContain("BindNineBox();\n                BindIdps();\n                BindAppeals();", code.Replace("\r\n", "\n"));
        Assert.Contains("cell?.CountLabel", code);
        Assert.Contains("IdpPanel.Visibility = tab == \"idp\"", code);
        Assert.Contains("AppealsPanel.Visibility = tab == \"appeals\"", code);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }
}
