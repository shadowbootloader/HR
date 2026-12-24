using HR.Services.Assessments;

namespace HR.Tests;

public class IdpCycleComboStateTests
{
    [Fact]
    public void SelectionKept_WhenCycleIsStillInTheNewList()
    {
        var keptId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        var selected = Cycle(keptId, "چرخه قبلی");
        var replacement = Cycle(keptId, "چرخه قبلی");
        var next = new[] { Cycle(otherId, "چرخه دیگر"), replacement };

        var bound = IdpCycleComboState.PreserveSelection(next, selected);

        Assert.Same(next, bound.Options);
        Assert.Same(replacement, bound.Selected);
        Assert.Equal(keptId, bound.Selected?.Id);
    }

    [Fact]
    public void NothingSelected_StaysEmpty()
    {
        var next = new[] { Cycle(Guid.NewGuid(), "چرخه"), new CareerLookupOption { Label = "همه" } };

        var bound = IdpCycleComboState.PreserveSelection(next, selected: null);

        Assert.Same(next, bound.Options);
        Assert.Null(bound.Selected);
    }

    [Fact]
    public void SelectedCycleMissingFromNewList_IsKeptSelectable()
    {
        var missing = Cycle(Guid.NewGuid(), "چرخه ذخیره‌شده");
        var remaining = Cycle(Guid.NewGuid(), "چرخه دیگر");
        var next = new[] { remaining };

        var bound = IdpCycleComboState.PreserveSelection(next, missing);

        Assert.Equal(new[] { remaining, missing }, bound.Options);
        Assert.Same(missing, bound.Selected);
        Assert.Contains(missing, bound.Options);
    }

    [Fact]
    public void ResetForm_LeavesCycleEmpty_AndPickingAPlanSelectsItsCycle()
    {
        var planCycle = Cycle(Guid.NewGuid(), "چرخه برنامه");
        var other = Cycle(Guid.NewGuid(), "چرخه دیگر");
        var bound = IdpCycleComboState.PreserveSelection(new[] { other, planCycle }, planCycle);

        var afterReset = IdpCycleComboState.PreserveSelection(bound.Options, selected: null);
        Assert.Null(afterReset.Selected);

        var picked = IdpCycleComboState.SelectForPlan(bound.Options, planCycle.Id);
        Assert.Same(planCycle, picked);
    }

    private static CareerLookupOption Cycle(Guid id, string label)
        => new() { Id = id, Label = label };
}
