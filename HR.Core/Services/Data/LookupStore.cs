using HR.Data;
using Microsoft.EntityFrameworkCore;
using System.Reflection;

namespace HR.Services.Data
{
    internal sealed record LookupTableData(Type EntityType, IReadOnlyList<LookupItem> Rows);

    internal interface ILookupSession : IAsyncDisposable
    {
        IReadOnlyList<LookupTableData> Tables { get; }
    }

    internal interface ILookupWrite : IAsyncDisposable
    {
        Task<LookupItem?> InsertAsync(Type entityType, string title);
    }

    internal interface ILookupStore
    {
        Task<ILookupSession> OpenLoadAsync();
        Task<ILookupWrite> OpenInsertAsync();
    }

    internal static class LookupTableShape
    {
        internal static bool IsLookup(Type clr)
        {
            var title = clr.GetProperty("Title");
            if (title == null || title.PropertyType != typeof(string)) return false;
            return KeyProperty(clr) != null;
        }

        /// <summary>
        /// کلید جدول Lookup. الگوی «{نامEntity}Id» است، پس ستون عددی دیگر کلید حساب نمی‌شود.
        /// </summary>
        internal static PropertyInfo? KeyProperty(Type clr)
        {
            var byName = clr.GetProperty(clr.Name + "Id");
            return byName != null && IsInteger(byName.PropertyType) ? byName : null;
        }

        private static bool IsInteger(Type type)
            => type == typeof(byte) || type == typeof(short) || type == typeof(int);
    }

    internal sealed class EfLookupStore : ILookupStore
    {
        private static readonly MethodInfo LoaderMethod =
            typeof(EfLookupStore).GetMethod(nameof(LoadTableAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

        private static readonly MethodInfo CreatorMethod =
            typeof(EfLookupStore).GetMethod(nameof(CreateRowAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        internal EfLookupStore(IDbContextFactory<PersonnelDbContext> factory) => _factory = factory;

        public Task<ILookupSession> OpenLoadAsync() => EfLoadSession.OpenAsync(_factory, LoaderMethod);

        public Task<ILookupWrite> OpenInsertAsync() => Task.FromResult<ILookupWrite>(new EfInsertSession(_factory.CreateDbContext(), CreatorMethod));

        private static async Task<List<LookupItem>> LoadTableAsync<T>(PersonnelDbContext db) where T : class
        {
            var key = LookupTableShape.KeyProperty(typeof(T))!;
            var title = typeof(T).GetProperty("Title")!;
            var rows = await db.Set<T>().AsNoTracking().ToListAsync();

            return rows
                .Select(row => new LookupItem(
                    Convert.ToInt16(key.GetValue(row)),
                    (string?)title.GetValue(row) ?? string.Empty))
                .Where(x => !string.IsNullOrWhiteSpace(x.Title))
                .OrderBy(x => x.Id)
                .ToList();
        }

        private static async Task<LookupItem?> CreateRowAsync<T>(PersonnelDbContext db, string title) where T : class, new()
        {
            var row = new T();
            typeof(T).GetProperty("Title")!.SetValue(row, title);
            db.Set<T>().Add(row);
            await db.SaveChangesAsync();
            var id = Convert.ToInt16(LookupTableShape.KeyProperty(typeof(T))!.GetValue(row));
            return new LookupItem(id, title);
        }

        private sealed class EfLoadSession : ILookupSession
        {
            private readonly PersonnelDbContext _db;
            private readonly IReadOnlyList<LookupTableData> _tables;
            private bool _disposed;

            private EfLoadSession(PersonnelDbContext db, IReadOnlyList<LookupTableData> tables)
            {
                _db = db;
                _tables = tables;
            }

            public IReadOnlyList<LookupTableData> Tables => _tables;

            public static async Task<ILookupSession> OpenAsync(
                IDbContextFactory<PersonnelDbContext> factory,
                MethodInfo loaderMethod)
            {
                var db = factory.CreateDbContext();
                try
                {
                    var tables = new List<LookupTableData>();
                    foreach (var clr in db.Model.GetEntityTypes().Select(e => e.ClrType).Distinct())
                    {
                        if (!LookupTableShape.IsLookup(clr)) continue;

                        var task = (Task<List<LookupItem>>)loaderMethod
                            .MakeGenericMethod(clr)
                            .Invoke(null, new object[] { db })!;
                        tables.Add(new LookupTableData(clr, await task));
                    }

                    return new EfLoadSession(db, tables);
                }
                catch
                {
                    await db.DisposeAsync();
                    throw;
                }
            }

            public async ValueTask DisposeAsync()
            {
                if (_disposed) return;
                _disposed = true;
                await _db.DisposeAsync();
            }
        }

        private sealed class EfInsertSession : ILookupWrite
        {
            private readonly PersonnelDbContext _db;
            private readonly MethodInfo _creatorMethod;
            private bool _disposed;

            public EfInsertSession(PersonnelDbContext db, MethodInfo creatorMethod)
            {
                _db = db;
                _creatorMethod = creatorMethod;
            }

            public async Task<LookupItem?> InsertAsync(Type entityType, string title)
            {
                var task = (Task<LookupItem?>)_creatorMethod
                    .MakeGenericMethod(entityType)
                    .Invoke(null, new object[] { _db, title })!;
                return await task;
            }

            public async ValueTask DisposeAsync()
            {
                if (_disposed) return;
                _disposed = true;
                await _db.DisposeAsync();
            }
        }
    }
}
