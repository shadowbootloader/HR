using HR.Services.Data;

namespace HR.Tests;

public class CareerTabFillTests
{
    [Fact]
    public void LeavingDuringFill_ThenReturningWithUnchangedData_BindsEveryoneAgain()
    {
        var fill = new CareerTabFill();
        fill.BeginFill();
        fill.CancelFill();

        Assert.False(fill.ShouldSkipBind("same", "same", "ninebox"));
        Assert.Null(fill.CompletedKey);
    }

    [Fact]
    public void UnchangedReloadDuringFill_DoesNotCancelTheFill()
    {
        var fill = new CareerTabFill();
        fill.BeginFill();

        Assert.False(fill.ShouldCancelFillForReload(loadedDataUnchanged: true));
        Assert.True(fill.FillInProgress);
        fill.CompleteFill("ninebox");
        Assert.True(fill.ShouldSkipBind("same", "same", "ninebox"));
    }

    [Fact]
    public void ChangedReloadDuringFill_CancelsAndRequiresANewFill()
    {
        var fill = new CareerTabFill();
        fill.BeginFill();

        Assert.True(fill.ShouldCancelFillForReload(loadedDataUnchanged: false));
        fill.CancelFill();
        Assert.False(fill.ShouldSkipBind("old", "new", "ninebox"));
    }

    [Fact]
    public void ExceptionMidway_ThenUnchangedReload_BindsAgain()
    {
        var fill = new CareerTabFill();
        fill.BeginFill();
        fill.FailFill();

        Assert.False(fill.ShouldSkipBind("same", "same", "ninebox"));
    }

    [Fact]
    public void CompletedFill_StillSkipsOnReturn()
    {
        var fill = new CareerTabFill();
        fill.BeginFill();
        fill.CompleteFill("ninebox");

        Assert.True(fill.ShouldSkipBind("same", "same", "ninebox"));
        Assert.False(fill.ShouldSkipBind("same", "same", "other"));
    }

    [Fact]
    public void TimeBudget_YieldsOnlyAfterTheBudgetAndOnlyWhenCardsRemain()
    {
        Assert.False(CareerCardFill.ShouldYield(TimeSpan.FromMilliseconds(10), 4, hasMore: true));
        Assert.True(CareerCardFill.ShouldYield(TimeSpan.FromMilliseconds(40), 4, hasMore: true));
        Assert.False(CareerCardFill.ShouldYield(TimeSpan.FromMilliseconds(40), 4, hasMore: false));
        Assert.False(CareerCardFill.HasShownText(""));
        Assert.False(CareerCardFill.HasShownText(null));
        Assert.True(CareerCardFill.HasShownText("مبنای نتیجه"));
    }
}
