using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    public sealed class LeaveService : IDisposable
    {
        public static readonly string[] Types = { "استحقاقی", "استعلاجی", "بدون حقوق", "زایمان" };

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

        public static bool Covers(LeaveRecord leave, DateTime today)
            => !leave.IsCancelled && leave.StartDate.Date <= today.Date && leave.EndDate.Date >= today.Date;

        public static (DateTime EndDate, bool IsCancelled) Close(DateTime start, DateTime end, DateTime today)
        {
            if (start.Date >= today.Date)
                return (end.Date, true);

            var closed = today.Date.AddDays(-1);
            return (closed < start.Date ? start.Date : closed, false);
        }

        public async Task<LeaveRecord> RegisterAsync(Guid employeeId, string leaveType, DateTime start, DateTime end)
        {
            AccessGuard.RequirePeopleManagement();
            if (!Types.Contains(leaveType))
                throw new InvalidOperationException("نوع مرخصی معتبر نیست.");
            if (end.Date < start.Date)
                throw new InvalidOperationException("تاریخ پایان نمی‌تواند قبل از شروع باشد.");

            return await UseAsync(db => RegisterCoreAsync(db, employeeId, leaveType, start, end));
        }

        public Task EndAsync(Guid leaveId, DateTime? today = null)
        {
            AccessGuard.RequirePeopleManagement();
            return UseAsync(db => EndCoreAsync(db, leaveId, today));
        }

        public Task<LeaveRecord?> OpenAsync(Guid employeeId, DateTime today)
            => UseAsync(db => FindOpenAsync(db, employeeId, today));

        public void Dispose()
        {
            if (_ownsContext) _db?.Dispose();
        }

        private async Task<LeaveRecord> RegisterCoreAsync(PersonnelDbContext db, Guid employeeId, string leaveType, DateTime start, DateTime end)
        {
            if (!await db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند یافت نشد.");

            var open = await FindOpenAsync(db, employeeId, DateTime.Today);
            if (open != null)
                throw new InvalidOperationException("این کارمند هم‌اکنون مرخصی باز دارد.");

            var leave = new LeaveRecord
            {
                LeaveId = Guid.NewGuid(),
                EmployeeId = employeeId,
                LeaveType = leaveType,
                StartDate = start.Date,
                EndDate = end.Date,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = AuthSession.ActorName
            };
            db.LeaveRecords.Add(leave);
            await db.SaveChangesAsync();
            return leave;
        }

        private static async Task EndCoreAsync(PersonnelDbContext db, Guid leaveId, DateTime? today)
        {
            var leave = await db.LeaveRecords.FirstOrDefaultAsync(item => item.LeaveId == leaveId)
                ?? throw new InvalidOperationException("مرخصی یافت نشد.");
            var day = (today ?? DateTime.Today).Date;
            var closed = Close(leave.StartDate, leave.EndDate, day);
            leave.EndDate = closed.EndDate;
            leave.IsCancelled = closed.IsCancelled;
            await db.SaveChangesAsync();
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
