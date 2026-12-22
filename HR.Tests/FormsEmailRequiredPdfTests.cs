using HR.Data.Entities;
using HR.Services.Data;

namespace HR.Tests;

public class FormsEmailRequiredPdfTests
{
    [Fact]
    public void ContactEmail_UsesTheSameEmployeeValidatorRules()
    {
        Assert.Equal("ایمیل الزامی است.", EmployeeValidator.ValidateContactEmail("  "));
        Assert.Equal("قالب ایمیل نامعتبر است.", EmployeeValidator.ValidateContactEmail("bad"));
        Assert.Null(EmployeeValidator.ValidateContactEmail(" negar@example.com "));
        Assert.Equal("negar@example.com", EmployeeValidator.NormalizeContactEmail("  negar@example.com "));
    }

    [Fact]
    public void EmployeeValidator_StillRequiresEmail_AfterContactsMove()
    {
        var employee = new Employee
        {
            FirstName = "نگار",
            LastName = "کریمی",
            FatherName = "رضا",
            NationalCode = "0499370899",
            BirthCertificateNumber = "123",
            BirthDate = new DateTime(1990, 1, 2),
            IssueDate = new DateTime(1990, 1, 3),
            Email = "",
            InsuranceNumber = "1234567890"
        };

        Assert.Equal("ایمیل الزامی است.", EmployeeValidator.Validate(employee, new DateTime(2026, 11, 17)));
        employee.Email = "negar@example.com";
        Assert.Null(EmployeeValidator.Validate(employee, new DateTime(2026, 11, 17)));
    }

    [Fact]
    public void EmailField_LivesInContacts_NotBasicInfo()
    {
        var root = FindRepoRoot();
        var basicXaml = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "BasicInfo.xaml"));
        var basicCs = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "BasicInfo.xaml.cs"));
        var phoneXaml = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "PhoneInfo.xaml"));
        var phoneCs = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "PhoneInfo.xaml.cs"));
        var mapper = File.ReadAllText(Path.Combine(root, "HR", "Services", "Data", "EmployeeMapper.cs"));

        Assert.DoesNotContain("PersonalEmailTb", basicXaml);
        Assert.DoesNotContain("PersonalEmailTb", basicCs);
        Assert.DoesNotContain("profile.Email", basicCs);
        Assert.DoesNotContain("HintAssist.Hint=\"ایمیل\"", basicXaml);

        Assert.Contains("ContactEmailTb", phoneXaml);
        Assert.Contains("HintAssist.Hint=\"ایمیل\"", phoneXaml);
        Assert.Contains("RequiredLabel Text=\"ایمیل\"", phoneXaml);
        Assert.Contains("profile.Email = CoreValidator.NormalizeContactEmail(ContactEmailTb.Text)", phoneCs);
        Assert.Contains("ContactEmailTb.Text = profile.Email", phoneCs);
        Assert.Contains("ValidateContactEmail(ContactEmailTb.Text)", phoneCs);

        Assert.Contains("Email = MapperHelpers.Required(profile.Email, \"ایمیل\")", mapper);
        Assert.Contains("Email = entity.Email", mapper);
    }

    [Fact]
    public void RequiredForms_ShowRedAsterisks_OnMandatoryLabels()
    {
        var root = FindRepoRoot();
        var files = new[]
        {
            Path.Combine("HR", "Controls", "AddEmployees", "BasicInfo.xaml"),
            Path.Combine("HR", "Controls", "AddEmployees", "PhoneInfo.xaml"),
            Path.Combine("HR", "Pages", "LoginWindow.xaml"),
            Path.Combine("HR", "Pages", "LeaveWindow.xaml"),
            Path.Combine("HR", "Pages", "UsersPage.xaml"),
            Path.Combine("HR", "Pages", "AddDepartmentPage.xaml"),
            Path.Combine("HR", "Pages", "CompetenciesPage.xaml"),
            Path.Combine("HR", "Pages", "EvaluationCyclesPage.xaml"),
            Path.Combine("HR", "Pages", "JobProfilesPage.xaml"),
            Path.Combine("HR", "Pages", "ProjectsPage.xaml"),
            Path.Combine("HR", "Pages", "CareerDevelopmentPage.xaml"),
            Path.Combine("HR", "Pages", "AssessmentEditorPage.xaml")
        };

        foreach (var relative in files)
        {
            var text = File.ReadAllText(Path.Combine(root, relative));
            var hasInlineRedAsterisk =
                text.Contains("Foreground=\"#EF4444\"", StringComparison.Ordinal) &&
                text.Contains(" *", StringComparison.Ordinal);
            var hasRequiredLabel = text.Contains("RequiredLabel", StringComparison.Ordinal);
            Assert.True(hasInlineRedAsterisk || hasRequiredLabel, relative + " is missing a red required asterisk.");
        }

        var requiredLabel = File.ReadAllText(Path.Combine(root, "HR", "Controls", "RequiredLabel.xaml"));
        Assert.Contains("Foreground=\"#EF4444\"", requiredLabel);
        Assert.Contains("FontWeight=\"Bold\"", requiredLabel);
        Assert.Contains("Text=\" *\"", requiredLabel);

        var basic = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "BasicInfo.xaml"));
        Assert.Contains("RequiredLabel Text=\"نام\"", basic);
        Assert.Contains("RequiredLabel Text=\"کد ملی\"", basic);
        Assert.Contains("RequiredLegend", File.ReadAllText(Path.Combine(root, "HR", "Pages", "AddEmployeePage.xaml")));
    }

    [Fact]
    public void DocumentCapture_SupportsPdf_WithoutBitmapPreviewCrashPath()
    {
        var root = FindRepoRoot();
        var picker = File.ReadAllText(Path.Combine(root, "HR", "Services", "ImagePicker.cs"));
        var preview = File.ReadAllText(Path.Combine(root, "HR", "Controls", "DocumentPreviewControl.xaml"));
        var previewCs = File.ReadAllText(Path.Combine(root, "HR", "Controls", "DocumentPreviewControl.xaml.cs"));
        var basic = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "BasicInfo.xaml"));
        var education = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "EducationInfo.xaml"));
        var training = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "TrainingCourse.xaml"));
        var supplementary = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "Supplementary.xaml"));

        Assert.Contains("*.pdf", picker);
        Assert.Contains("FileContentDetector.IsPdf", picker);
        Assert.Contains("return null;", picker);
        Assert.Contains("OpenStoredDocument", picker);
        Assert.Contains("WriteTempPdf", picker);

        Assert.Contains("PdfCard", preview);
        Assert.Contains("باز کردن", preview);
        Assert.Contains("جایگزینی", preview);
        Assert.Contains("حذف", preview);
        Assert.Contains("FileContentDetector.IsPdf", previewCs);

        Assert.Contains("DocumentPreviewControl", basic);
        Assert.Contains("DocumentPreviewControl", education);
        Assert.Contains("DocumentPreviewControl", training);
        Assert.Contains("DocumentPreviewControl", supplementary);
        Assert.DoesNotContain("x:Name=\"NationalCardImage\"", basic);
        Assert.DoesNotContain("x:Name=\"CVImage\"", supplementary);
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
