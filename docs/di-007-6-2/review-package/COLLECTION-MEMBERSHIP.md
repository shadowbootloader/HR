# عضویت collection با نام AuthSession

تعریف: `HR.Tests/EmployeeDepartmentFlowTests.cs`، `[CollectionDefinition("AuthSession")]` روی `SqlServerCollection : ICollectionFixture<SqlServerFixture>`.

## از collection قبلی، فقط نام عوض شد

| کلاس | فایل |
| --- | --- |
| `AssignmentTests` | `HR.Tests/AssignmentTests.cs` |
| `AuthFlowTests` | `HR.Tests/AuthFlowTests.cs` |
| `DashboardFlowTests` | `HR.Tests/DashboardTests.cs` |
| `DepartmentRulesTests` | `HR.Tests/DepartmentRulesTests.cs` |
| `DirectManagerTests` | `HR.Tests/DirectManagerTests.cs` |
| `EmployeeDeleteTests` | `HR.Tests/EmployeeDeleteTests.cs` |
| `EmployeeDepartmentFlowTests` | `HR.Tests/EmployeeDepartmentFlowTests.cs` |
| `EmployeeFileFlowTests` | `HR.Tests/EmployeeFileFlowTests.cs` |
| `EmployeeFormFieldFlowTests` | `HR.Tests/EmployeeFormFieldTests.cs` |
| `InterviewTests` | `HR.Tests/InterviewTests.cs` |
| `LeaveFlowTests` | `HR.Tests/LeaveTests.cs` |
| `LookupSeedTests` | `HR.Tests/LookupSeedTests.cs` |
| `PhotoSelfAssessmentUpdateTests` | `HR.Tests/PhotoSelfAssessmentUpdateTests.cs` |

`LookupSeedTests` جلسه را نمی‌نویسد. چون از قبل عضو `sqlserver` بود، با تغییر نام همان عضو می‌ماند.

## تازه وارد همین collection

| کلاس | فایل | چرا |
| --- | --- | --- |
| `AuthServiceFactoryLifetimeTests` | `HR.Tests/AuthServiceFactoryLifetimeTests.cs` | `SignIn` / `SignOut` |
| `LeaveServiceFactoryLifetimeTests` | `HR.Tests/LeaveServiceFactoryLifetimeTests.cs` | `SignIn` / `SignOut` |

سازنده این دو کلاس عوض نشد و `SqlServerFixture` را آرگومان نمی‌گیرند. xUnit به‌خاطر `ICollectionFixture` همان fixture مشترک collection را یک بار می‌سازد.

## بیرون collection ماندند

`DashboardTests`، `LeaveTests`، `EmployeeFormFieldRules`، `DashboardServiceFactoryLifetimeTests`، و بقیه کلاس‌هایی که `AuthSession.SignIn` یا `SignOut` ندارند.
