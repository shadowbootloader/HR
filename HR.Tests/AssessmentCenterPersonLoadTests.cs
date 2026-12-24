using HR.Services.Assessments;

namespace HR.Tests;

public class AssessmentCenterPersonLoadTests
{
    [Fact]
    public void ShouldApply_OnlyTheLatestLoadForThePersonStillSelected()
    {
        var first = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var second = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        Assert.True(AssessmentCenterPersonLoad.ShouldApply(2, 2, second, second));
        Assert.False(AssessmentCenterPersonLoad.ShouldApply(1, 2, first, second));
        Assert.False(AssessmentCenterPersonLoad.ShouldApply(2, 2, first, second));
        Assert.False(AssessmentCenterPersonLoad.ShouldApply(2, 3, second, second));
        Assert.False(AssessmentCenterPersonLoad.ShouldApply(2, 2, second, null));
    }
}
