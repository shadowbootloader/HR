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

    [Fact]
    public void HistoryError_WithNoSuccessMessage_ShowsOnlyTheError()
    {
        const string historyError = "بارگذاری تاریخچه بررسی ناموفق بود.";

        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(
                currentStatus: string.Empty,
                successMessage: null,
                historyError));
        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(
                currentStatus: null,
                successMessage: string.Empty,
                historyError));
        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(
                currentStatus: LoadError,
                successMessage: null,
                historyError));
    }

    [Fact]
    public void HistoryError_AfterAVisibleSuccess_ShowsTheSuccessThenTheError()
    {
        const string historyError = "بارگذاری تاریخچه بررسی ناموفق بود.";

        Assert.Equal(
            Success + " " + historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(Success, Success, historyError));
        Assert.Equal(
            Success + " " + historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(
                Success + " " + LoadError,
                Success,
                historyError));
        Assert.Equal(
            AssessmentEvidenceReloadStatus.AfterLoad(5, 5, Success, historyError),
            AssessmentEvidenceReloadStatus.AfterHistoryError(Success, Success, historyError));
    }

    [Fact]
    public void HistoryError_TwiceInARow_KeepsTheSuccessOnceAndOnlyTheNewestError()
    {
        const string firstError = "بارگذاری تاریخچه بررسی ناموفق بود.";
        const string secondError = "خواندن سابقه بررسی قطع شد.";

        var afterFirst = AssessmentEvidenceReloadStatus.AfterHistoryError(Success, Success, firstError);
        Assert.Equal(Success + " " + firstError, afterFirst);

        var afterSecond = AssessmentEvidenceReloadStatus.AfterHistoryError(afterFirst, Success, secondError);
        Assert.Equal(Success + " " + secondError, afterSecond);
        Assert.DoesNotContain(firstError, afterSecond);
        Assert.Equal(1, CountOccurrences(afterSecond, Success));
    }

    [Fact]
    public void HistoryError_DoesNotRestoreASuccessMessageThatIsNoLongerOnScreen()
    {
        const string historyError = "بارگذاری تاریخچه بررسی ناموفق بود.";
        const string saveError = "ثبت شاهد ناموفق بود.";

        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(
                currentStatus: string.Empty,
                Success,
                historyError));
        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(LoadError, Success, historyError));
        Assert.Equal(
            historyError,
            AssessmentEvidenceReloadStatus.AfterHistoryError(saveError, Success, historyError));
        Assert.DoesNotContain(
            Success,
            AssessmentEvidenceReloadStatus.AfterHistoryError(saveError, Success, historyError));
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
