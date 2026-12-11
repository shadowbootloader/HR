# TASK-DI-007.2 — پیاده‌سازی

والد: `19d34c005fe3c76df2b0d0dd775ecd356c87a449`. شاخه `di-007-2/department-detail-chart-factory` از همان ساخته شد، نه از `af6f28e`.

فقط `LoadChartAsync` در `HR/Pages/DepartmentDetailPage.xaml.cs` عوض شد.

قبل:

```csharp
await using var db = new PersonnelDbContext();
```

بعد، خط ۳۴۱:

```csharp
await using var db = _dbContextFactory.CreateDbContext();
```

`OrgChartPage.LoadDepartmentsAsync` و `LoadPeopleAsync` هنوز روی همان زمینه و به همان ترتیب صدا زده می‌شوند. فیلتر `_department.Id` و `_chartLoaded = true` بعد از `Show` مانده‌اند. اگر ساخت یا خواندن خطا بدهد، `_chartLoaded` درست نمی‌شود، مثل قبل. `await using` زمینه را در موفقیت و در خطا می‌بندد.

امضای متدهای چارت، ناوبری، XAML، و ذخیره عوض نشده است.
