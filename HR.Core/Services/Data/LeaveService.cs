using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    public sealed class LeaveService : IDisposable
    {
        public static readonly string[] Types = { "استحقاقی", "استعلاجی", "بدون حقوق", "زایمان" };

        public const string InvalidTypeMessage = "نوع مرخصی معتبر نیست.";
        public const string InvalidRangeMessage = "تاریخ پایان نمی‌تواند قبل از شروع باشد.";
        public const string MissingDateMessage = "تاریخ شروع و پایان لازم است.";
        public const string InvalidDateMessage = "تاریخ شروع یا پایان معتبر نیست.";
        public const string OverlapMessage = "بازه مرخصی با مرخصی دیگری برای این کارمند هم‌پوشانی دارد.";
        public const string OpenLeaveMessage = "این کارمند هم‌اکنون مرخصی باز دارد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingLeaveMessage = "مرخصی یافت نشد.";
        public const string CancelledLeaveEditMessage = "مرخصی لغو شده قابل ویرایش نیست.";

        private readonly PersonnelDbContext? _db;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;

        public LeaveService(PersonnelDbContext? db = null)
        {
            if (db == null)
            {
                _db = new PersonnelDbContext();
                _ownsContext = true;
            }
            else
            {
                _db = db;
            }
        }

        public LeaveService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static DateTime NormalizeDate(DateTime value) => value.Date;

        /// <summary>
        /// A usable leave date is a real calendar day. Default/MinValue and
        /// MaxValue are treated as missing or unusable input.
        /// </summary>
        public static bool IsUsableDate(DateTime value)
        {
            var date = NormalizeDate(value);
            return date > DateTime.MinValue.Date && date < DateTime.MaxValue.Date;
        }

        public static bool IsValidRange(DateTime start, DateTime end)
            => NormalizeDate(end) >= NormalizeDate(start);

        /// <summary>
        /// UI date entry: a null selection with empty text is missing; typed
        /// text that did not become a usable date is unparseable/invalid.
        /// </summary>
        public static string? DescribeDateInput(DateTime? selected, string? text)
        {
            if (selected is DateTime value && IsUsableDate(value))
                return null;
            if (string.IsNullOrWhiteSpace(text) && selected is null)
                return MissingDateMessage;
            return InvalidDateMessage;
        }

        public static string? ValidateUiRange(DateTime? start, DateTime? end, string? startText = null, string? endText = null)
        {
            var startError = DescribeDateInput(start, startText ?? (start.HasValue ? start.Value.ToString("yyyy/MM/dd") : null));
            var endError = DescribeDateInput(end, endText ?? (end.HasValue ? end.Value.ToString("yyyy/MM/dd") : null));
            if (startError == MissingDateMessage || endError == MissingDateMessage)
                return MissingDateMessage;
            if (startError != null)
                return startError;
            if (endError != null)
                return endError;
            if (!IsValidRange(start!.Value, end!.Value))
                return InvalidRangeMessage;
            return null;
        }

        /// <summary>
        /// Inclusive calendar-day overlap: [startA, endA] intersects [startB, endB]
        /// when each range starts on or before the other range's end.
        /// Adjacent ranges (endA + 1 day == startB) do not overlap.
        /// </summary>
        public static bool Overlaps(DateTime startA, DateTime endA, DateTime startB, DateTime endB)
        {
            var a0 = NormalizeDate(startA);
            var a1 = NormalizeDate(endA);
            var b0 = NormalizeDate(startB);
            var b1 = NormalizeDate(endB);
            return a0 <= b1 && b0 <= a1;
        }

        /// <summary>
        /// A stored leave blocks a new or edited range only when it is not cancelled
        /// and its inclusive dates overlap the candidate range. The leave being edited
        /// is excluded by <paramref name="excludeLeaveId"/>.
        /// </summary>
        public static bool BlocksOverlap(LeaveRecord leave, DateTime start, DateTime end, Guid? excludeLeaveId = null)
        {
            if (leave.IsCancelled) return false;
            if (excludeLeaveId is Guid id && leave.LeaveId == id) return false;
            return Overlaps(leave.StartDate, leave.EndDate, start, end);
        }

        public static bool Covers(LeaveRecord leave, DateTime today)
            => !leave.IsCancelled && leave.StartDate.Date <= today.Date && leave.EndDate.Date >= today.Date;

        public static (DateTime EndDate, bool IsCancelled) Close(DateTime start, DateTime end, DateTime today)
        {
            if (start.Date >= today.Date)
                return (end.Date, true);

            var closed = today.Date.AddDays(-1);
            return (closed < start.Date ? start.Date : closed, false);
        }

        /// <summary>
        /// Ending is a no-op when the leave is already cancelled or already
        /// finished before <paramref name="today"/>. Future and currently
        /// covering leaves still close through <see cref="Close"/>.
        /// </summary>
        public static bool IsAlreadyClosed(LeaveRecord leave, DateTime today)
            => leave.IsCancelled || leave.EndDate.Date < today.Date;

        public async Task<LeaveRecord> RegisterAsync(Guid employeeId, string leaveType, DateTime start, DateTime end)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            ValidateTypeAndRange(leaveType, start, end);
            return await UseAsync(db => RegisterCoreAsync(db, employeeId, leaveType, start, end));
        }

        public async Task<LeaveRecord> UpdateAsync(Guid leaveId, string leaveType, DateTime start, DateTime end)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            ValidateTypeAndRange(leaveType, start, end);
            return await UseAsync(db => UpdateCoreAsync(db, leaveId, leaveType, start, end));
        }

        public Task EndAsync(Guid leaveId, DateTime? today = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            return UseAsync(db => EndCoreAsync(db, leaveId, today));
        }

        public Task<LeaveRecord?> OpenAsync(Guid employeeId, DateTime today)
            => UseAsync(db => FindOpenAsync(db, employeeId, today));

        public void Dispose()
        {
            if (_ownsContext) _db?.Dispose();
        }

        private static void ValidateTypeAndRange(string leaveType, DateTime start, DateTime end)
        {
            if (!Types.Contains(leaveType))
                throw new InvalidOperationException(InvalidTypeMessage);
            if (!IsUsableDate(start) || !IsUsableDate(end))
                throw new InvalidOperationException(InvalidDateMessage);
            if (!IsValidRange(start, end))
                throw new InvalidOperationException(InvalidRangeMessage);
        }

        private static Task<LeaveRecord> RegisterCoreAsync(PersonnelDbContext db, Guid employeeId, string leaveType, DateTime start, DateTime end)
        {
            return LeaveEmployeeCoordinator.ExecuteAsync(db, employeeId, async () =>
            {
                if (!await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId && !employee.IsDeleted))
                    throw new InvalidOperationException(MissingEmployeeMessage);

                var startDate = NormalizeDate(start);
                var endDate = NormalizeDate(end);
                await EnsureNoOverlapAsync(db, employeeId, startDate, endDate, excludeLeaveId: null);

                var open = await FindOpenAsync(db, employeeId, DateTime.Today);
                if (open != null)
                    throw new InvalidOperationException(OpenLeaveMessage);

                AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);

                var leave = new LeaveRecord
                {
                    LeaveId = Guid.NewGuid(),
                    EmployeeId = employeeId,
                    LeaveType = leaveType,
                    StartDate = startDate,
                    EndDate = endDate,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = AuthSession.ActorName
                };
                db.LeaveRecords.Add(leave);
                await db.SaveChangesAsync();
                return leave;
            });
        }

        private static async Task<LeaveRecord> UpdateCoreAsync(PersonnelDbContext db, Guid leaveId, string leaveType, DateTime start, DateTime end)
        {
            var employeeId = await db.LeaveRecords.AsNoTracking()
                .Where(item => item.LeaveId == leaveId)
                .Select(item => (Guid?)item.EmployeeId)
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException(MissingLeaveMessage);

            return await LeaveEmployeeCoordinator.ExecuteAsync(db, employeeId, async () =>
            {
                var leave = await db.LeaveRecords.FirstOrDefaultAsync(item => item.LeaveId == leaveId)
                    ?? throw new InvalidOperationException(MissingLeaveMessage);
                if (leave.IsCancelled)
                    throw new InvalidOperationException(CancelledLeaveEditMessage);

                var startDate = NormalizeDate(start);
                var endDate = NormalizeDate(end);
                await EnsureNoOverlapAsync(db, leave.EmployeeId, startDate, endDate, leave.LeaveId);

                AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);

                leave.LeaveType = leaveType;
                leave.StartDate = startDate;
                leave.EndDate = endDate;
                await db.SaveChangesAsync();
                return leave;
            });
        }

        private static async Task EndCoreAsync(PersonnelDbContext db, Guid leaveId, DateTime? today)
        {
            var employeeId = await db.LeaveRecords.AsNoTracking()
                .Where(item => item.LeaveId == leaveId)
                .Select(item => (Guid?)item.EmployeeId)
                .FirstOrDefaultAsync();
            if (employeeId is not Guid lockedEmployeeId)
                return;

            await LeaveEmployeeCoordinator.ExecuteAsync(db, lockedEmployeeId, async () =>
            {
                var leave = await db.LeaveRecords.FirstOrDefaultAsync(item => item.LeaveId == leaveId);
                if (leave == null)
                    return;

                var day = (today ?? DateTime.Today).Date;
                if (IsAlreadyClosed(leave, day))
                    return;

                AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);

                var closed = Close(leave.StartDate, leave.EndDate, day);
                leave.EndDate = closed.EndDate;
                leave.IsCancelled = closed.IsCancelled;
                await db.SaveChangesAsync();
            });
        }

        private static async Task EnsureNoOverlapAsync(
            PersonnelDbContext db,
            Guid employeeId,
            DateTime startDate,
            DateTime endDate,
            Guid? excludeLeaveId)
        {
            var query = db.LeaveRecords.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.IsCancelled)
                .Where(item => item.StartDate <= endDate && item.EndDate >= startDate);

            if (excludeLeaveId is Guid leaveId)
                query = query.Where(item => item.LeaveId != leaveId);

            if (await query.AnyAsync())
                throw new InvalidOperationException(OverlapMessage);
        }

        private static async Task<LeaveRecord?> FindOpenAsync(PersonnelDbContext db, Guid employeeId, DateTime today)
        {
            var rows = await db.LeaveRecords.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .ToListAsync();
            return rows.FirstOrDefault(item => Covers(item, today));
        }

        private async Task UseAsync(Func<PersonnelDbContext, Task> action)
        {
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                await action(db);
                return;
            }

            await action(ExistingContext());
        }

        private async Task<T> UseAsync<T>(Func<PersonnelDbContext, Task<T>> action)
        {
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                return await action(db);
            }

            return await action(ExistingContext());
        }

        private PersonnelDbContext ExistingContext()
            => _db ?? throw new InvalidOperationException("زمینه مرخصی در دسترس نیست.");
    }
}
