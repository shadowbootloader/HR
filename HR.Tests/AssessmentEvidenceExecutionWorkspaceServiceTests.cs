using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class AssessmentEvidenceExecutionWorkspaceServiceTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private string _tempStorageRoot = string.Empty;
    private FileStorageService _fileStorage = null!;
    private AssessmentEvidenceExecutionWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _tempStorageRoot = Path.Combine(Path.GetTempPath(), "hr-evexec-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempStorageRoot);
        _fileStorage = new FileStorageService(_tempStorageRoot);
        _workspace = new AssessmentEvidenceExecutionWorkspaceService(_store.Factory(), _fileStorage);
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
        if (!string.IsNullOrWhiteSpace(_tempStorageRoot) && Directory.Exists(_tempStorageRoot))
        {
            try
            {
                Directory.Delete(_tempStorageRoot, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup races on Windows file handles.
            }
        }
    }

    [Fact]
    public void ValidateDrafts_RejectsMissingInvalidAndUnsafeInputs()
    {
        var employeeId = Guid.NewGuid();

        // Assignment draft validation
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingEmployeeMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(null));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingAssessmentCodeMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(new ExecutionAssignmentDraft
            {
                EmployeeId = employeeId,
                DueDate = DateTime.Today.AddDays(5)
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingDueDateMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(new ExecutionAssignmentDraft
            {
                EmployeeId = employeeId,
                AssessmentCode = "TEST-1"
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.InvalidExpiresAtMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(new ExecutionAssignmentDraft
            {
                EmployeeId = employeeId,
                AssessmentCode = "TEST-1",
                DueDate = DateTime.Today.AddDays(10),
                ExpiresAt = DateTime.Today.AddDays(5)
            }));
        Assert.Null(AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(new ExecutionAssignmentDraft
        {
            EmployeeId = employeeId,
            AssessmentCode = "TEST-1",
            DueDate = DateTime.Today.AddDays(10),
            ExpiresAt = DateTime.Today.AddDays(15),
            EvaluationType = EvaluationTypes.Manager
        }));

        // Evidence draft validation
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.InvalidEvidenceTypeMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateEvidenceDraft(new EvidenceFormDraft
            {
                EmployeeId = employeeId,
                EvidenceType = "Unknown",
                Title = "عنوان"
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingTitleMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateEvidenceDraft(new EvidenceFormDraft
            {
                EmployeeId = employeeId,
                EvidenceType = EvidenceTypes.WorkSample,
                Title = "   "
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.UnsafeReferenceMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateEvidenceDraft(new EvidenceFormDraft
            {
                EmployeeId = employeeId,
                EvidenceType = EvidenceTypes.WorkSample,
                Title = "نمونه کار",
                ReferencePathOrUrl = "javascript:alert(1)"
            }));

        // Barrier draft validation
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.InvalidBarrierCategoryMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateBarrierDraft(new BarrierFactorFormDraft
            {
                EmployeeId = employeeId,
                Category = "BadCat",
                Severity = 3,
                Description = "شرح"
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.InvalidBarrierSeverityMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateBarrierDraft(new BarrierFactorFormDraft
            {
                EmployeeId = employeeId,
                Category = BarrierFactorCategories.External,
                Severity = 6,
                Description = "شرح"
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingBarrierDescriptionMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateBarrierDraft(new BarrierFactorFormDraft
            {
                EmployeeId = employeeId,
                Category = BarrierFactorCategories.External,
                Severity = 4,
                Description = " "
            }));

        // Document link validation
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.MissingReferenceMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(new DocumentLinkFormDraft
            {
                EmployeeId = employeeId,
                Title = "سند",
                ReferencePathOrUrl = " "
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.UnsafeReferenceMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(new DocumentLinkFormDraft
            {
                EmployeeId = employeeId,
                Title = "سند",
                ReferencePathOrUrl = "../secret/file.pdf"
            }));
        Assert.Equal(
            AssessmentEvidenceExecutionWorkspaceService.UnsafeReferenceMessage,
            AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(new DocumentLinkFormDraft
            {
                EmployeeId = employeeId,
                Title = "سند",
                ReferencePathOrUrl = "ftp://example.com/file.pdf"
            }));
        Assert.Null(AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(new DocumentLinkFormDraft
        {
            EmployeeId = employeeId,
            Title = "گزارش رسمی",
            ReferencePathOrUrl = "https://docs.example.com/reports/q1.pdf"
        }));
        Assert.Null(AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(new DocumentLinkFormDraft
        {
            EmployeeId = employeeId,
            Title = "فایل ذخیره شده",
            ReferencePathOrUrl = "employees/abc/report.pdf"
        }));
    }

    [Fact]
    public async Task LoadSnapshot_DefaultsToActiveCycleComputesExecutionKpisAndFiltersByStatusAndEmployee()
    {
        var empA = await SeedEmployeeAsync("علی", "احمدی");
        var empB = await SeedEmployeeAsync("سارا", "محمدی");
        var activeCycle = await SeedCycleAsync("CYC-ACT", EvaluationCycleStatuses.Active);
        var plannedCycle = await SeedCycleAsync("CYC-PLN", EvaluationCycleStatuses.Planned);
        var code1 = await SeedAssessmentAsync("EXEC-A1", "آزمون اول");
        var code2 = await SeedAssessmentAsync("EXEC-A2", "آزمون دوم");

        var a1 = await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empA,
            AssessmentCode = code1,
            DueDate = DateTime.Today.AddDays(-2), // overdue
            EvaluationCycleId = activeCycle,
            EvaluationType = EvaluationTypes.Self
        });
        var a2 = await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empB,
            AssessmentCode = code2,
            DueDate = DateTime.Today.AddDays(10),
            EvaluationCycleId = activeCycle,
            EvaluationType = EvaluationTypes.Manager
        });
        await _workspace.UpdateAssignmentStatusAsync(a2.AssignmentId, AssignmentStatuses.InProgress);

        await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empA,
            AssessmentCode = code2,
            DueDate = DateTime.Today.AddDays(20),
            EvaluationCycleId = plannedCycle,
            EvaluationType = EvaluationTypes.Peer
        });

        // Default load picks active cycle automatically
        var snap = await _workspace.LoadSnapshotAsync();
        Assert.True(snap.CanManage);
        Assert.Equal(activeCycle, snap.ActiveCycleId);
        Assert.Equal(activeCycle, snap.SelectedCycleId);
        Assert.Equal(2, snap.ExecutionMetrics.Total);
        Assert.Equal(1, snap.ExecutionMetrics.Assigned);
        Assert.Equal(1, snap.ExecutionMetrics.InProgress);
        Assert.Equal(1, snap.ExecutionMetrics.Overdue);
        Assert.Equal(2, snap.Assignments.Count);

        var overdueRow = Assert.Single(snap.Assignments, row => row.AssignmentId == a1.AssignmentId);
        Assert.True(overdueRow.IsOverdue);
        Assert.True(overdueRow.CanMarkInProgress);
        Assert.True(overdueRow.CanCancel);

        // Filter by status
        var inProgressOnly = await _workspace.LoadSnapshotAsync(new ExecutionListFilter
        {
            EvaluationCycleId = activeCycle,
            Status = AssignmentStatuses.InProgress
        });
        Assert.Single(inProgressOnly.Assignments);
        Assert.Equal(a2.AssignmentId, inProgressOnly.Assignments[0].AssignmentId);

        // Filter by employee across all cycles
        var empAAll = await _workspace.LoadSnapshotAsync(new ExecutionListFilter
        {
            AllCycles = true,
            EmployeeId = empA
        });
        Assert.Equal(2, empAAll.Assignments.Count);
        Assert.All(empAAll.Assignments, row => Assert.Equal(empA, row.EmployeeId));
    }

    [Fact]
    public async Task UpdateAssignmentStatus_AndExpireOverdue_TransitionsAndGuardsCorrectly()
    {
        var emp = await SeedEmployeeAsync("رضا", "کریمی");
        var cycle = await SeedCycleAsync("CYC-ST", EvaluationCycleStatuses.Active);
        var code1 = await SeedAssessmentAsync("ST-1", "آزمون وضعیت ۱");
        var code2 = await SeedAssessmentAsync("ST-2", "آزمون وضعیت ۲");

        var open = await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = emp,
            AssessmentCode = code1,
            DueDate = DateTime.Today.AddDays(5),
            EvaluationCycleId = cycle
        });

        var inProgress = await _workspace.UpdateAssignmentStatusAsync(open.AssignmentId, AssignmentStatuses.InProgress);
        Assert.Equal(AssignmentStatuses.InProgress, inProgress.Status);

        var backToAssigned = await _workspace.UpdateAssignmentStatusAsync(open.AssignmentId, AssignmentStatuses.Assigned);
        Assert.Equal(AssignmentStatuses.Assigned, backToAssigned.Status);

        var cancelled = await _workspace.UpdateAssignmentStatusAsync(open.AssignmentId, AssignmentStatuses.Cancelled);
        Assert.Equal(AssignmentStatuses.Cancelled, cancelled.Status);

        // Terminal assignment cannot move back to InProgress
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _workspace.UpdateAssignmentStatusAsync(open.AssignmentId, AssignmentStatuses.InProgress));

        // Overdue expiration
        var expiring = await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = emp,
            AssessmentCode = code2,
            DueDate = DateTime.Today.AddDays(-3),
            ExpiresAt = DateTime.UtcNow.AddHours(-1),
            EvaluationCycleId = cycle
        });

        var expiredCount = await _workspace.ExpireOverdueAssignmentsAsync(DateTime.UtcNow);
        Assert.Equal(1, expiredCount);

        var snap = await _workspace.LoadSnapshotAsync(new ExecutionListFilter
        {
            EvaluationCycleId = cycle,
            Status = AssignmentStatuses.Expired
        });
        Assert.Single(snap.Assignments);
        Assert.Equal(expiring.AssignmentId, snap.Assignments[0].AssignmentId);
    }

    [Fact]
    public async Task EvidenceAndExternalBarriers_RecordReviewResolveAndSummarizeCorrectly()
    {
        var emp = await SeedEmployeeAsync("مینا", "راد");
        var cycle = await SeedCycleAsync("CYC-EV", EvaluationCycleStatuses.Active);

        var ev1 = await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = emp,
            EvidenceType = EvidenceTypes.BehavioralExample,
            Title = "رهبری جلسه بحران",
            Description = "هماهنگی تیم در تحویل حساس",
            ReferencePathOrUrl = "https://intranet.example.com/minutes/42"
        });
        var ev2 = await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = emp,
            EvidenceType = EvidenceTypes.WorkSample,
            Title = "گزارش تحلیل داده"
        });

        SignInReviewer();
        await _workspace.ReviewEvidenceAsync(ev1.Id, EvidenceVerificationStatuses.Verified);
        await _workspace.ReviewEvidenceAsync(ev2.Id, EvidenceVerificationStatuses.Rejected, "نمونه کار ناقص است");

        var extBarrier = await _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = emp,
            Category = BarrierFactorCategories.Resource,
            Severity = 4,
            Description = "کمبود زیرساخت سرور تست",
            EvaluationCycleId = cycle,
            ImpactNote = "تأخیر در اجرای آزمون‌های خودکار"
        });
        await _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = emp,
            Category = BarrierFactorCategories.Individual,
            Severity = 2,
            Description = "نیاز به آموزش ابزار جدید",
            EvaluationCycleId = cycle
        });

        var snap = await _workspace.LoadSnapshotAsync(
            new ExecutionListFilter { EvaluationCycleId = cycle },
            new EvidenceBarrierFilter { EmployeeId = emp, EvaluationCycleId = cycle });

        Assert.Equal(2, snap.EvidenceMetrics.TotalEvidence);
        Assert.Equal(1, snap.EvidenceMetrics.VerifiedEvidence);
        Assert.Equal(1, snap.EvidenceMetrics.RejectedEvidence);
        Assert.Equal(1, snap.EvidenceMetrics.ActiveExternalBarriers);
        Assert.Equal(1, snap.EvidenceMetrics.ActiveIndividualBarriers);
        Assert.NotNull(snap.BarrierSummary);
        Assert.True(snap.BarrierSummary!.HasActiveExternalBarriers);

        await _workspace.ResolveBarrierFactorAsync(extBarrier.Id);

        var afterResolve = await _workspace.LoadSnapshotAsync(
            new ExecutionListFilter { EvaluationCycleId = cycle },
            new EvidenceBarrierFilter
            {
                EmployeeId = emp,
                EvaluationCycleId = cycle,
                IncludeResolvedBarriers = false
            });

        Assert.Equal(0, afterResolve.EvidenceMetrics.ActiveExternalBarriers);
        Assert.Single(afterResolve.BarrierFactors);
        Assert.False(afterResolve.BarrierSummary!.HasActiveExternalBarriers);
    }

    [Fact]
    public async Task DocumentLinks_AddsValidatesSyncsWithDocumentLinkServiceAndRemovesLinks()
    {
        var emp = await SeedEmployeeAsync("نیما", "صادقی");
        var fileTypeId = await SeedFileTypeAsync("مدرک ارزیابی");

        // 1. Add URL document link
        var urlEvidence = await _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = emp,
            Title = "گزارش عملکرد فصلی",
            ReferencePathOrUrl = "https://docs.example.com/perf/q2.pdf",
            Description = "لینک گزارش رسمی"
        });
        Assert.Equal(EvidenceTypes.Document, urlEvidence.EvidenceType);

        // 2. Stage a real file and sync via DocumentLinkService
        var sourceFile = Path.Combine(_tempStorageRoot, "sample-evidence.txt");
        await File.WriteAllTextAsync(sourceFile, "evaluation evidence payload");
        var staged = _fileStorage.Stage(sourceFile, FileKind.Document);

        var syncedEvidence = await _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = emp,
            Title = "فایل پیوست رسمی",
            ReferencePathOrUrl = staged.RelativePath,
            SyncEmployeeFile = true,
            FileTypeId = fileTypeId
        });
        Assert.NotNull(syncedEvidence.ReferencePathOrUrl);
        Assert.StartsWith($"employees/{emp:N}/", syncedEvidence.ReferencePathOrUrl!, StringComparison.OrdinalIgnoreCase);

        var syncedCount = await _workspace.SyncEmployeeDocumentsAsync(emp);
        Assert.Equal(1, syncedCount);

        var snap = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = emp });
        Assert.Contains(snap.DocumentLinks, item => item.SourceKind == "Document" && item.DocumentId.HasValue);
        Assert.Contains(snap.DocumentLinks, item => item.SourceKind == "EvidenceReference" && item.EvidenceId == urlEvidence.Id);

        // 3. Remove both link types
        var docRow = snap.DocumentLinks.First(item => item.SourceKind == "Document");
        await _workspace.RemoveDocumentLinkAsync(docRow.DocumentId, null);
        await _workspace.RemoveDocumentLinkAsync(null, urlEvidence.Id);

        var afterRemove = await _workspace.LoadSnapshotAsync(
            evidenceFilter: new EvidenceBarrierFilter { EmployeeId = emp });
        Assert.DoesNotContain(afterRemove.DocumentLinks, item => item.DocumentId == docRow.DocumentId);
        Assert.DoesNotContain(afterRemove.DocumentLinks, item => item.EvidenceId == urlEvidence.Id);

        // 4. Reject invalid link input
        await Assert.ThrowsAsync<InvalidOperationException>(() => _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = emp,
            Title = "لینک ناامن",
            ReferencePathOrUrl = "javascript:void(0)"
        }));
    }

    [Fact]
    public async Task AccessGuard_EnforcesAuthViewerReadOnlyAndSelfScoping()
    {
        var empA = await SeedEmployeeAsync("پویا", "شریفی");
        var empB = await SeedEmployeeAsync("نگار", "حسینی");
        var cycle = await SeedCycleAsync("CYC-AUTH", EvaluationCycleStatuses.Active);
        var code = await SeedAssessmentAsync("AUTH-1", "آزمون مجوز");

        var assignmentA = await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empA,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(5),
            EvaluationCycleId = cycle
        });
        await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empB,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(5),
            EvaluationCycleId = cycle
        });
        var evA = await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = empA,
            EvidenceType = EvidenceTypes.Document,
            Title = "مدرک الف",
            ReferencePathOrUrl = "https://docs.example.com/a.pdf"
        });
        var barA = await _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = empA,
            Category = BarrierFactorCategories.External,
            Severity = 3,
            Description = "مانع الف",
            EvaluationCycleId = cycle
        });

        // Viewer: read allowed, CanManage == false, all mutations rejected
        SignInViewer();
        var viewerSnap = await _workspace.LoadSnapshotAsync();
        Assert.False(viewerSnap.CanManage);
        Assert.Equal(2, viewerSnap.Assignments.Count);
        Assert.All(viewerSnap.Assignments, row =>
        {
            Assert.False(row.CanMarkInProgress);
            Assert.False(row.CanCancel);
        });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = empA,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(7)
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.UpdateAssignmentStatusAsync(assignmentA.AssignmentId, AssignmentStatuses.InProgress));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ExpireOverdueAssignmentsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = empA,
            EvidenceType = EvidenceTypes.Document,
            Title = "غیرمجاز"
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ReviewEvidenceAsync(evA.Id, EvidenceVerificationStatuses.Verified));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = empA,
            Category = BarrierFactorCategories.External,
            Severity = 3,
            Description = "غیرمجاز"
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ResolveBarrierFactorAsync(barA.Id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = empA,
            Title = "غیرمجاز",
            ReferencePathOrUrl = "https://docs.example.com/x.pdf"
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.SyncEmployeeDocumentsAsync(empA));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.RemoveDocumentLinkAsync(null, evA.Id));

        // Self-scoped employee sees only own records
        SignInSelf(empA);
        var selfSnap = await _workspace.LoadSnapshotAsync();
        Assert.False(selfSnap.CanManage);
        Assert.Single(selfSnap.Employees);
        Assert.Equal(empA, selfSnap.Employees[0].Id);
        Assert.Single(selfSnap.Assignments);
        Assert.Equal(empA, selfSnap.Assignments[0].EmployeeId);

        Assert.True(selfSnap.CanAttachOwnEvidence);
        var ownEvidence = await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = empA,
            EvidenceType = EvidenceTypes.Document,
            Title = "شاهد خود"
        });
        Assert.Equal(EvidenceVerificationStatuses.Pending, ownEvidence.VerificationStatus);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = empB,
            EvidenceType = EvidenceTypes.Document,
            Title = "شاهد دیگری"
        }));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = empA,
            Title = "پیوند خود",
            ReferencePathOrUrl = "https://docs.example.com/self.pdf"
        }));

        // Unauthenticated: read & write both rejected
        AuthSession.SignOut();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadSnapshotAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.ExpireOverdueAssignmentsAsync());
    }

    [Fact]
    public async Task LoadSnapshot_DirectoryCallerWithoutAssessmentsRead_IsRefused()
    {
        var own = await SeedEmployeeAsync("سارا", "محمدی");
        var other = await SeedEmployeeAsync("رضا", "کریمی");
        await SeedOtherEmployeeWorkspaceRowsAsync(other);

        SignInDirectoryWithoutAssessmentsRead(own);
        var linked = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadSnapshotAsync());
        Assert.Equal(PermissionService.DeniedMessage, linked.Message);

        SignInDirectoryWithoutAssessmentsRead(employeeId: null);
        var unlinked = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadSnapshotAsync());
        Assert.Equal(PermissionService.DeniedMessage, unlinked.Message);
    }

    [Fact]
    public async Task LoadSnapshot_SelfScopedWithoutAssessmentsRead_SeesOnlyOwnRows()
    {
        var own = await SeedEmployeeAsync("مینا", "احمدی");
        var other = await SeedEmployeeAsync("حامد", "نوری");
        var cycle = await SeedCycleAsync("CYC-SELF", EvaluationCycleStatuses.Active);
        var code = await SeedAssessmentAsync("SELF-1", "آزمون خود");

        await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = own,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(4),
            EvaluationCycleId = cycle
        });
        await _workspace.RecordEvidenceAsync(new EvidenceFormDraft
        {
            EmployeeId = own,
            EvidenceType = EvidenceTypes.Document,
            Title = "مدرک خود",
            ReferencePathOrUrl = "https://docs.example.com/own.pdf"
        });
        await _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = own,
            Category = BarrierFactorCategories.External,
            Severity = 2,
            Description = "مانع خود",
            EvaluationCycleId = cycle
        });
        await SeedAttemptAsync(own, totalScore: 71);
        await SeedDocumentAsync(own, "own.pdf");
        await SeedOtherEmployeeWorkspaceRowsAsync(other);

        SignInSelf(own);
        var snapshot = await _workspace.LoadSnapshotAsync();
        Assert.False(snapshot.CanManage);
        Assert.Single(snapshot.Employees);
        Assert.Equal(own, snapshot.Employees[0].Id);
        Assert.All(snapshot.Assignments, row => Assert.Equal(own, row.EmployeeId));
        Assert.All(snapshot.Attempts, row => Assert.Equal(own, row.EmployeeId));
        Assert.All(snapshot.EvidenceItems, row => Assert.Equal(own, row.EmployeeId));
        Assert.All(snapshot.BarrierFactors, row => Assert.Equal(own, row.EmployeeId));
        Assert.All(snapshot.DocumentLinks, row => Assert.Equal(own, row.EmployeeId));
        Assert.DoesNotContain(snapshot.Assignments, row => row.EmployeeId == other);
        Assert.DoesNotContain(snapshot.Attempts, row => row.EmployeeId == other);
        Assert.DoesNotContain(snapshot.BarrierFactors, row => row.EmployeeId == other);
        Assert.DoesNotContain(snapshot.DocumentLinks, row => row.EmployeeId == other);
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee($"400000{seq:D4}", $"evexec-{seq}@example.com");
        employee.FirstName = firstName;
        employee.LastName = lastName;
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task<Guid> SeedCycleAsync(string code, string status)
    {
        await using var db = _store.Open();
        var cycle = new EvaluationCycle
        {
            Id = Guid.NewGuid(),
            Code = code + "-" + (++_seq),
            Title = "چرخه " + code,
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 12, 31),
            Status = status,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.EvaluationCycles.Add(cycle);
        await db.SaveChangesAsync();
        return cycle.Id;
    }

    private async Task<string> SeedAssessmentAsync(string code, string title)
    {
        await using var db = _store.Open();
        var uniqueCode = code + "-" + (++_seq);
        db.Assessments.Add(new Assessment
        {
            AssessmentId = Guid.NewGuid(),
            Code = uniqueCode,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            Status = AssessmentStatuses.Published,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return uniqueCode;
    }

    private async Task SeedOtherEmployeeWorkspaceRowsAsync(Guid employeeId)
    {
        var cycle = await SeedCycleAsync("CYC-OTH", EvaluationCycleStatuses.Active);
        var code = await SeedAssessmentAsync("OTH-1", "آزمون دیگر");
        await _workspace.AssignEvaluationAsync(new ExecutionAssignmentDraft
        {
            EmployeeId = employeeId,
            AssessmentCode = code,
            DueDate = DateTime.Today.AddDays(6),
            EvaluationCycleId = cycle
        });
        await SeedAttemptAsync(employeeId, totalScore: 88);
        await _workspace.RecordBarrierFactorAsync(new BarrierFactorFormDraft
        {
            EmployeeId = employeeId,
            Category = BarrierFactorCategories.External,
            Severity = 4,
            Description = "مانع دیگر",
            EvaluationCycleId = cycle
        });
        await _workspace.AddDocumentLinkAsync(new DocumentLinkFormDraft
        {
            EmployeeId = employeeId,
            Title = "پیوند دیگر",
            ReferencePathOrUrl = "https://docs.example.com/other.pdf"
        });
        await SeedDocumentAsync(employeeId, "other.pdf");
    }

    private async Task SeedAttemptAsync(Guid employeeId, double totalScore)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "ATT-" + (++_seq),
            Title = "آزمون ثبت‌شده",
            Category = "عمومی",
            IsActive = true,
            Status = AssessmentStatuses.Published,
            CreatedAt = DateTime.UtcNow
        });
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = Guid.NewGuid(),
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = DateTime.UtcNow.AddMinutes(-8),
            SubmittedAt = DateTime.UtcNow,
            TotalScore = totalScore
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedDocumentAsync(Guid employeeId, string fileName)
    {
        await using var db = _store.Open();
        if (!await db.DocumentTypes.AnyAsync())
        {
            db.DocumentTypes.Add(new DocumentType { DocumentTypeId = 1, Title = "سند آزمون" });
            await db.SaveChangesAsync();
        }

        var typeId = await db.DocumentTypes.Select(item => item.DocumentTypeId).FirstAsync();
        db.Documents.Add(new Document
        {
            DocumentId = Guid.NewGuid(),
            EmployeeId = employeeId,
            DocumentTypeId = typeId,
            OriginalFileName = fileName,
            StoredRelativePath = "employees/" + employeeId.ToString("N") + "/" + fileName,
            ContentType = "application/pdf",
            SizeBytes = 12,
            Sha256 = "abc",
            CreatedAt = DateTime.UtcNow,
            IsDeleted = false
        });
        await db.SaveChangesAsync();
    }

    private async Task<byte> SeedFileTypeAsync(string title)
    {
        await using var db = _store.Open();
        var existing = await db.FileTypes.FirstOrDefaultAsync(t => t.Title == title);
        if (existing != null)
            return existing.FileTypeId;

        var fileTypeIds = await db.FileTypes.Select(t => (int)t.FileTypeId).ToListAsync();
        var nextId = (byte)((fileTypeIds.Count == 0 ? 0 : fileTypeIds.Max()) + 1);
        db.FileTypes.Add(new FileType { FileTypeId = nextId, Title = title });
        if (!await db.DocumentTypes.AnyAsync(t => t.Title == title))
        {
            var docTypeIds = await db.DocumentTypes.Select(t => (int)t.DocumentTypeId).ToListAsync();
            var nextDocTypeId = (byte)((docTypeIds.Count == 0 ? 0 : docTypeIds.Max()) + 1);
            db.DocumentTypes.Add(new DocumentType { DocumentTypeId = nextDocTypeId, Title = title });
        }

        await db.SaveChangesAsync();
        return nextId;
    }

    private static void SignInHr()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evexec-hr",
            DisplayName = "مدیر منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInReviewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evexec-reviewer",
            DisplayName = "بازبین شواهد",
            Roles = new[] { AppRoles.Hr }
        });
    }

    private static void SignInViewer()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evexec-viewer",
            DisplayName = "بیننده",
            Roles = new[] { AppRoles.Viewer }
        });
    }

    private static void SignInSelf(Guid employeeId)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "evexec-self",
            DisplayName = "کاربر عادی",
            EmployeeId = employeeId,
            Roles = Array.Empty<string>()
        });
    }

    private static void SignInDirectoryWithoutAssessmentsRead(Guid? employeeId)
    {
        PermissionRuntime.Clear();
        var userId = Guid.NewGuid();
        AuthSession.SignIn(new CurrentUser
        {
            UserId = userId,
            Username = "evexec-directory",
            DisplayName = "فهرست بدون ارزیابی",
            EmployeeId = employeeId,
            Roles = new[] { AppRoles.Viewer }
        });
        PermissionRuntime.Replace(userId, new[] { PermissionKeys.EmployeesRead }, lastAdminSafety: false);
    }
}
