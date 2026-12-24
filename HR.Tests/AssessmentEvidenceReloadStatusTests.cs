using HR.Services.Assessments;

namespace HR.Tests;

/// <summary>
/// Status text after an evidence-page reload: a normal load clears it, a save
/// keeps its success message, a failed load after a save shows both, and an
/// overtaken load applies nothing.
/// </summary>
public class AssessmentEvidenceReloadStatusTests
{
    private const string Success = "شاهد ارزیابی با موفقیت ثبت شد.";
    private const string LoadError = "بارگذاری فهرست شواهد ناموفق بود.";

    [Fact]
    public void NormalLoad_ClearsThePreviousMessage_AndShowsOnlyALoadError()
    {
        Assert.Equal(string.Empty, AssessmentEvidenceReloadStatus.AtStart(null));
        Assert.Equal(string.Empty, AssessmentEvidenceReloadStatus.AtStart(string.Empty));
        Assert.Equal(
            string.Empty,
            AssessmentEvidenceReloadStatus.AfterLoad(3, 3, successMessage: null, loadError: null));
        Assert.Equal(
            LoadError,
            AssessmentEvidenceReloadStatus.AfterLoad(3, 3, successMessage: null, LoadError));
    }

    [Fact]
    public void SaveThenLoad_KeepsTheSuccessMessageThroughAndAfterTheReload()
    {
        Assert.Equal(Success, AssessmentEvidenceReloadStatus.AtStart(Success));
        Assert.Equal(
            Success,
            AssessmentEvidenceReloadStatus.AfterLoad(4, 4, Success, loadError: null));
    }

    [Fact]
    public void SaveThenFailedLoad_ShowsTheSuccessMessageThenTheLoadError()
    {
        Assert.Equal(Success, AssessmentEvidenceReloadStatus.AtStart(Success));
        Assert.Equal(
            Success + " " + LoadError,
            AssessmentEvidenceReloadStatus.AfterLoad(5, 5, Success, LoadError));
    }

    [Fact]
    public void OvertakenLoad_DoesNotRestoreTheOldSuccessMessage()
    {
        Assert.Null(AssessmentEvidenceReloadStatus.AfterLoad(6, 7, Success, loadError: null));
        Assert.Null(AssessmentEvidenceReloadStatus.AfterLoad(6, 7, Success, LoadError));
        Assert.Null(AssessmentEvidenceReloadStatus.AfterLoad(6, 7, successMessage: null, loadError: null));
        Assert.Equal(
            string.Empty,
            AssessmentEvidenceReloadStatus.AfterLoad(7, 7, successMessage: null, loadError: null));
    }
}
