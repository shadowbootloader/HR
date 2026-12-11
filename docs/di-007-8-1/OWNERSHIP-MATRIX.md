# ماتریس مالکیت

| قطعه | زمینه | مالک زمینه؟ | SaveChanges | تراکنش صریح | Dispose زمینه |
| --- | --- | --- | --- | --- | --- |
| `EmployeeService` بی‌آرگومان، خط ۳۲ | می‌سازد | بله | در متدهای نوشتن | فقط ایجاد و ویرایش | `Dispose` خط ۸۸۱ |
| `EmployeeService(db)` خط ۲۶ | قرضی | خیر، مگر `ownsContext: true` | همان | همان | زمینه را نمی‌بندد |
| `DocumentLinkService` خط ۲۲ | آرگومان متد | خیر. `IDisposable` نیست | ندارد | ندارد | ندارد |
| `AssessmentService(_db)` خط ۲۲۸ و ۳۷۳ | همان `_db` | خیر، چون آرگومان غیرتهی است. خط ۱۴–۲۴ | بله، داخل خودارزیابی | اگر تراکنش جاری باشد مال خودش نیست. خط ۲۶۵–۲۶۶ | در ایجاد و ویرایش `Dispose` صدا زده نمی‌شود |

`DocumentLinkService.SyncEmployeeAsync` خط ۲۷ فقط ردیف را با `db.Documents.Add` خط ۱۴۷ ردیابی می‌کند. `Promote` خط ۱۳۰ و `TryDelete` خط ۱۲۵ و ۱۶۳ روی دیسک است.

`AssessmentService.Dispose` خط ۵۰۱–۵۰۳ زمینه را فقط وقتی `_ownsContext` است می‌بندد. ساخت با `_db` این پرچم را false می‌گذارد.
