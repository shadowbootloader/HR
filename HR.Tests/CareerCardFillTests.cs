using HR.Services.Data;

namespace HR.Tests;

public class CareerCardFillTests
{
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
        Assert.Contains("CareerCardFill.ShouldYield", code);
        Assert.DoesNotContain("CareerShownText", xaml);
        var cardStart = xaml.IndexOf("EmployeeCardTemplate", StringComparison.Ordinal);
        var cardEnd = xaml.IndexOf("IdpActionItemTemplate", StringComparison.Ordinal);
        var card = xaml.Substring(cardStart, cardEnd - cardStart);
        Assert.DoesNotContain("ItemsControl", card);
        foreach (var binding in new[] { "BasisLabel", "UncountedAttemptsNotice", "SelfManagerDifferenceWarning" })
        {
            Assert.Contains("Text=\"{Binding " + binding + "}\"", card);
            Assert.Contains("Binding=\"{Binding " + binding + "}\" Value=\"{x:Null}\"", card);
            Assert.Contains("Binding=\"{Binding " + binding + "}\" Value=\"\"", card);
        }
        Assert.Equal(6, card.Split("Visibility\" Value=\"Collapsed\"").Length - 1);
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
