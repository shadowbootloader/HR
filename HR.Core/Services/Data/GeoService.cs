using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HR.Services.Data
{
    /// <summary>
    /// دسترسی خواندنی به جدول Geo (کشور / استان / شهر).
    /// ساخت ردیف جدید انجام نمی‌شود؛ فقط از داده‌ی موجود استفاده می‌کنیم.
    /// </summary>
    public sealed class GeoService : IDisposable
    {
        public const int CountryLevel = 1;
        public const int ProvinceLevel = 2;
        public const int CityLevel = 3;

        private const string DefaultCountry = "ایران";

        private readonly PersonnelDbContext? _db;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;

        public GeoService(PersonnelDbContext db, bool ownsContext = false)
        {
            _db = db;
            _ownsContext = ownsContext;
        }

        public GeoService() : this(new PersonnelDbContext(), ownsContext: true)
        {
        }

        public GeoService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public Task<List<Geo>> GetCountriesAsync() =>
            UseAsync(GetCountriesAsync);

        public Task<List<Geo>> GetProvincesAsync() =>
            UseAsync(GetProvincesAsync);

        public Task<List<Geo>> GetCitiesAsync(int provinceGeoId) =>
            UseAsync(db => GetCitiesAsync(db, provinceGeoId));

        public Task<Geo?> FindCountryAsync(string? name)
        {
            var text = name?.Trim();
            if (string.IsNullOrEmpty(text))
                return Task.FromResult<Geo?>(null);

            return UseAsync(db => FindCountryAsync(db, text));
        }

        /// <summary>کشور را به گره‌ی Geo تبدیل می‌کند.</summary>
        public Task<HierarchyId?> FindCountryNodeAsync(string? name)
        {
            var text = name?.Trim();
            if (string.IsNullOrEmpty(text))
                return Task.FromResult<HierarchyId?>(null);

            return UseAsync(async db => (await FindCountryAsync(db, text))?.Node);
        }

        /// <summary>استان/شهر را به گره‌ی Geo تبدیل می‌کند؛ شهر اولویت دارد و در نبودش استان برمی‌گردد.</summary>
        public Task<HierarchyId?> ResolveLocationNodeAsync(string? provinceName, string? cityName)
        {
            var provinceText = provinceName?.Trim();
            if (string.IsNullOrEmpty(provinceText))
                return Task.FromResult<HierarchyId?>(null);

            return UseAsync(db => ResolveLocationNodeAsync(db, provinceText, cityName));
        }

        public Task<HierarchyId?> FindLocationNodeByNameAsync(string? name)
        {
            var text = name?.Trim();
            if (string.IsNullOrEmpty(text))
                return Task.FromResult<HierarchyId?>(null);

            return UseAsync(db => FindLocationNodeByNameAsync(db, text));
        }

        public Task<string?> FindLocationNameByNodeAsync(HierarchyId? node)
        {
            if (node == null)
                return Task.FromResult<string?>(null);

            return UseAsync(db => FindLocationNameByNodeAsync(db, node));
        }

        public Task<string?> FindCountryNameByIdAsync(int countryId) =>
            UseAsync(db => FindCountryNameByIdAsync(db, countryId));

        public void Dispose()
        {
            if (_ownsContext)
                _db!.Dispose();
        }

        private async Task<T> UseAsync<T>(Func<PersonnelDbContext, Task<T>> action)
        {
            if (_factory != null)
            {
                await using var db = _factory.CreateDbContext();
                return await action(db);
            }

            return await action(_db!);
        }

        private static async Task<List<Geo>> GetCountriesAsync(PersonnelDbContext db) =>
            await db.Geos.AsNoTracking()
                .Where(g => g.Level == CountryLevel)
                .OrderBy(g => g.Name)
                .ToListAsync();

        private static async Task<List<Geo>> GetProvincesAsync(PersonnelDbContext db)
        {
            var provinces = await db.Geos.AsNoTracking()
                .Where(g => g.Level == ProvinceLevel)
                .OrderBy(g => g.Name)
                .ToListAsync();

            if (provinces.Count > 0) return provinces;

            // اگر Level در این دیتابیس شماره‌گذاری دیگری داشت، فرزندان کشور پیش‌فرض را می‌دهیم
            var country = await db.Geos.AsNoTracking()
                .FirstOrDefaultAsync(g => g.Name == DefaultCountry && g.Level == CountryLevel);

            if (country == null) return provinces;

            var children = await GetChildrenAsync(db, country);
            return children.OrderBy(c => c.Name).ToList();
        }

        private static async Task<List<Geo>> GetCitiesAsync(PersonnelDbContext db, int provinceGeoId)
        {
            var province = await db.Geos.AsNoTracking()
                .FirstOrDefaultAsync(g => g.GeoId == provinceGeoId);

            if (province == null) return new List<Geo>();

            var cities = await GetChildrenAsync(db, province);
            return cities.OrderBy(c => c.Name).ToList();
        }

        private static async Task<List<Geo>> GetChildrenAsync(PersonnelDbContext db, Geo parent)
        {
            try
            {
                return await db.Geos.AsNoTracking()
                    .Where(g => g.Node.GetAncestor(1) == parent.Node)
                    .ToListAsync();
            }
            catch
            {
                // اگر GetAncestor ترجمه نشد، در حافظه بر اساس مسیر فیلتر می‌کنیم
                var prefix = parent.Node.ToString();
                var depth = prefix.Count(c => c == '/');

                var rows = await db.Geos.AsNoTracking()
                    .Where(g => g.Level == parent.Level + 1)
                    .ToListAsync();

                return rows.Where(g =>
                {
                    var path = g.Node.ToString();
                    return path.StartsWith(prefix, StringComparison.Ordinal) &&
                           path.Count(c => c == '/') == depth + 1;
                }).ToList();
            }
        }

        private static async Task<Geo?> FindCountryAsync(PersonnelDbContext db, string text) =>
            await db.Geos.AsNoTracking()
                .FirstOrDefaultAsync(g => g.Level == CountryLevel && g.Name == text);

        private static async Task<HierarchyId?> ResolveLocationNodeAsync(
            PersonnelDbContext db, string provinceText, string? cityName)
        {
            var province = (await GetProvincesAsync(db))
                .FirstOrDefault(p => string.Equals(p.Name, provinceText, StringComparison.OrdinalIgnoreCase));

            if (province == null) return null;

            var cityText = cityName?.Trim();
            if (!string.IsNullOrEmpty(cityText))
            {
                var city = (await GetCitiesAsync(db, province.GeoId))
                    .FirstOrDefault(c => string.Equals(c.Name, cityText, StringComparison.OrdinalIgnoreCase));

                if (city != null) return city.Node;
            }

            return province.Node;
        }

        private static async Task<HierarchyId?> FindLocationNodeByNameAsync(PersonnelDbContext db, string text)
        {
            var row = await db.Geos.AsNoTracking()
                .Where(g => (g.Level == ProvinceLevel || g.Level == CityLevel) && g.Name == text)
                .OrderByDescending(g => g.Level)
                .FirstOrDefaultAsync();
            return row?.Node;
        }

        private static async Task<string?> FindLocationNameByNodeAsync(PersonnelDbContext db, HierarchyId node)
        {
            var row = await db.Geos.AsNoTracking().FirstOrDefaultAsync(g => g.Node == node);
            return row?.Name;
        }

        private static async Task<string?> FindCountryNameByIdAsync(PersonnelDbContext db, int countryId)
        {
            var row = await db.Geos.AsNoTracking()
                .FirstOrDefaultAsync(g => g.GeoId == countryId);
            return row?.Name;
        }
    }
}
