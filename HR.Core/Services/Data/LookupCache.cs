using HR.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    /// <summary>یک ردیف از جدول Lookup (Id + عنوان فارسی که از DB آمده).</summary>
    public sealed record LookupItem(short Id, string Title)
    {
        public override string ToString() => Title;
    }

    /// <summary>
    /// نام کلاس‌های Entity که به‌عنوان Lookup استفاده می‌شوند.
    /// کلیدها با نام تایپ یکی هستند تا از سمت UI قابل ارجاع باشند.
    /// </summary>
    public static class LookupKeys
    {
        public const string Gender = nameof(HR.Data.Entities.Gender);
        public const string MaritalStatus = nameof(HR.Data.Entities.MaritalStatus);
        public const string MilitaryStatus = nameof(HR.Data.Entities.MilitaryStatus);
        public const string EducationDegree = nameof(HR.Data.Entities.EducationDegree);
        public const string EducationStatus = nameof(HR.Data.Entities.EducationStatus);
        public const string AccountTypeBank = nameof(HR.Data.Entities.AccountTypeBank);
        public const string PhoneType = nameof(HR.Data.Entities.PhoneType);
        public const string PhoneStatus = nameof(HR.Data.Entities.PhoneStatus);
        public const string SkillLevel = nameof(HR.Data.Entities.SkillLevel);
        public const string InsuranceType = nameof(HR.Data.Entities.InsuranceType);
        public const string CooperationType = nameof(HR.Data.Entities.CooperationType);
        public const string Bank = nameof(HR.Data.Entities.Bank);
        public const string Language = nameof(HR.Data.Entities.Language);
        public const string Software = nameof(HR.Data.Entities.Software);
        public const string Department = nameof(HR.Data.Entities.Department);
        public const string RecordType = nameof(HR.Data.Entities.RecordType);
        public const string TransportType = nameof(HR.Data.Entities.TransportType);
        public const string TravelReason = nameof(HR.Data.Entities.TravelReason);
        public const string AbroadReason = nameof(HR.Data.Entities.AbroadReason);
        public const string SacrificeType = nameof(HR.Data.Entities.SacrificeType);
        public const string SacrificeRelationship = nameof(HR.Data.Entities.SacrificeRelationship);
        public const string AmountUnit = nameof(HR.Data.Entities.AmountUnit);
        public const string CenterType = nameof(HR.Data.Entities.CenterType);
        public const string SectorType = nameof(HR.Data.Entities.SectorType);
        public const string CitizenshipReason = nameof(HR.Data.Entities.CitizenshipReason);
        public const string HiringResult = nameof(HR.Data.Entities.HiringResult);
        public const string ExemptionType = nameof(HR.Data.Entities.ExemptionType);
        public const string ExemptionReason = nameof(HR.Data.Entities.ExemptionReason);
        public const string Religion = nameof(HR.Data.Entities.Religion);
        public const string Denomination = nameof(HR.Data.Entities.Denomination);
    }

    /// <summary>
    /// کش فهرست‌ها. خواندن عمومی یک رونوشت مستقل از لیست داخلی است.
    /// بار و درج از درگاه می‌گذرند و زمینه را نگه نمی‌دارند.
    /// </summary>
    public sealed class LookupCache : IDisposable
    {
        internal const string ExpiredMessage = "این نسخه از کش فهرست پس از بارگذاری مجدد منقضی شده است.";
        internal const string MissingFactoryMessage = "کارخانه زمینه LookupCache تنظیم نشده است.";

        private static LookupCache? _current;
        private static readonly SemaphoreSlim _gate = new(1, 1);
        private static IDbContextFactory<PersonnelDbContext>? _factory;
        private static ILookupStore? _store;

        private readonly object _listLock = new();
        private readonly Dictionary<Type, List<LookupItem>> _tables = new();
        private readonly Dictionary<string, Type> _typesByName = new(StringComparer.OrdinalIgnoreCase);
        private bool _expired;
        private bool _disposed;

        private LookupCache()
        {
        }

        internal static void UseFactory(IDbContextFactory<PersonnelDbContext> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            _gate.Wait();
            try
            {
                _factory = factory;
            }
            finally
            {
                _gate.Release();
            }
        }

        internal static void UseStore(ILookupStore store)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            _gate.Wait();
            try
            {
                _store = store;
            }
            finally
            {
                _gate.Release();
            }
        }

        internal static async Task ResetForTestsAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (_current != null)
                    _current._expired = true;
                Volatile.Write(ref _current, null);
                _factory = null;
                _store = null;
            }
            finally
            {
                _gate.Release();
            }
        }

        public static async Task<LookupCache> GetAsync()
        {
            var existing = Volatile.Read(ref _current);
            if (existing != null) return existing;

            await _gate.WaitAsync();
            try
            {
                existing = _current;
                if (existing != null) return existing;

                var cache = await LoadNewAsync();
                Volatile.Write(ref _current, cache);
                return cache;
            }
            finally
            {
                _gate.Release();
            }
        }

        public static async Task ReloadAsync()
        {
            await _gate.WaitAsync();
            try
            {
                if (_current != null)
                    _current._expired = true;
                Volatile.Write(ref _current, null);
            }
            finally
            {
                _gate.Release();
            }
        }

        private static async Task<LookupCache> LoadNewAsync()
        {
            var cache = new LookupCache();
            await using (var session = await RequireStore().OpenLoadAsync())
            {
                cache.Adopt(session.Tables);
            }

            return cache;
        }

        private static ILookupStore RequireStore()
        {
            if (_store != null) return _store;
            if (_factory == null)
                throw new InvalidOperationException(MissingFactoryMessage);
            return new EfLookupStore(_factory);
        }

        private void Adopt(IReadOnlyList<LookupTableData> tables)
        {
            foreach (var table in tables)
            {
                var copy = new List<LookupItem>(table.Rows.Count);
                copy.AddRange(table.Rows);
                _tables[table.EntityType] = copy;
                _typesByName[table.EntityType.Name] = table.EntityType;
            }
        }

        public IReadOnlyList<LookupItem> Get<TEntity>() where TEntity : class
        {
            lock (_listLock)
            {
                return _tables.TryGetValue(typeof(TEntity), out var rows)
                    ? new List<LookupItem>(rows)
                    : Array.Empty<LookupItem>();
            }
        }

        public IReadOnlyList<LookupItem> this[string tableKey]
        {
            get
            {
                lock (_listLock)
                {
                    return _typesByName.TryGetValue(tableKey, out var clr) && _tables.TryGetValue(clr, out var rows)
                        ? new List<LookupItem>(rows)
                        : Array.Empty<LookupItem>();
                }
            }
        }

        public Task<short> ResolveOrCreateAsync<TEntity>(string? title) where TEntity : class
            => ResolveAsync(typeof(TEntity), title, createIfMissing: IsUserCatalog(typeof(TEntity)));

        /// <summary>
        /// عنوان را به شناسه تبدیل می‌کند.
        /// فقط Ability و Software (متن آزاد کاربر) در صورت نبودن ساخته می‌شوند.
        /// دپارتمان و بقیه فهرست‌ها هرگز خودکار درج نمی‌شوند و ردیف اول انتخاب نمی‌شود.
        /// </summary>
        public async Task<short> ResolveAsync(Type clrType, string? title, bool createIfMissing)
        {
            await _gate.WaitAsync();
            try
            {
                if (_expired)
                    throw new InvalidOperationException(ExpiredMessage);

                var text = title?.Trim();
                if (string.IsNullOrEmpty(text) || text == "—")
                    throw new InvalidOperationException($"مقداری برای جدول {clrType.Name} انتخاب نشده است.");

                if (TryMatch(clrType, text, out var id))
                    return id;

                if (!createIfMissing || !IsUserCatalog(clrType) || LookupTableShape.KeyProperty(clrType) == null)
                    throw new InvalidOperationException(
                        $"«{text}» در جدول {clrType.Name} وجود ندارد. آن را از فهرست انتخاب کنید یا در داده پایه ثبت کنید.");

                LookupItem created;
                await using (var write = await RequireStore().OpenInsertAsync())
                {
                    created = await write.InsertAsync(clrType, text)
                        ?? throw new InvalidOperationException($"ثبت «{text}» در جدول {clrType.Name} ممکن نشد.");
                    AddItem(clrType, created);
                }

                return created.Id;
            }
            finally
            {
                _gate.Release();
            }
        }

        private bool TryMatch(Type clrType, string text, out short id)
        {
            lock (_listLock)
            {
                id = 0;
                if (!_tables.TryGetValue(clrType, out var rows)) return false;
                foreach (var row in rows)
                {
                    if (!string.Equals(row.Title, text, StringComparison.OrdinalIgnoreCase)) continue;
                    id = row.Id;
                    return true;
                }

                return false;
            }
        }

        private void AddItem(Type clrType, LookupItem created)
        {
            lock (_listLock)
            {
                if (!_tables.TryGetValue(clrType, out var rows))
                {
                    rows = new List<LookupItem>();
                    _tables[clrType] = rows;
                    _typesByName[clrType.Name] = clrType;
                }

                rows.Add(created);
            }
        }

        private static bool IsUserCatalog(Type clrType)
            => clrType == typeof(HR.Data.Entities.Ability) || clrType == typeof(HR.Data.Entities.Software);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
        }
    }
}
