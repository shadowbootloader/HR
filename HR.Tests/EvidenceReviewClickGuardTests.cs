using HR.Services.Assessments;

namespace HR.Tests;

public class EvidenceReviewClickGuardTests
{
    [Fact]
    public void SecondClick_IsIgnoredUntilTheFirstSaveAndReloadFinish()
    {
        var guard = new EvidenceReviewClickGuard();
        Assert.True(guard.TryBegin());
        Assert.True(guard.IsBusy);
        Assert.False(guard.ReviewButtonsEnabled);
        Assert.False(guard.TryBegin());

        guard.End();
        Assert.False(guard.IsBusy);
        Assert.True(guard.ReviewButtonsEnabled);
        Assert.True(guard.TryBegin());
        guard.End();
    }

    [Fact]
    public void FailedSave_ReleasesTheGuard_SoTheSameReviewerCanDecideAgain()
    {
        var guard = new EvidenceReviewClickGuard();
        Assert.True(guard.TryBegin());
        try
        {
            throw new InvalidOperationException("ذخیره انجام نشد.");
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            guard.End();
        }

        Assert.True(guard.ReviewButtonsEnabled);
        Assert.True(guard.TryBegin());
        guard.End();
    }
}
