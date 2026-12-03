# کار بعدی

وضعیت: **Proposed — pending senior-architect approval**.

`TASK-DI-002`: فقط `LoginWindow` به‌جای فیلد `new AuthService()` از `IDbContextFactory<PersonnelDbContext>` یک context برای عمر همان پنجره گفتگو بگیرد، `AuthService` را با آن context و `ownsContext: false` بسازد، و در `Closed` هر دو را ببندد. `UsersPage` و بقیه `new AuthService()`ها در این کار نمانند تا این یک پنجره ثابت شود.

معیار: ورود، ساخت مدیر اولیه، و قفل همان پیام‌های امروز را بدهند. `HR_TEST_SQL` ست نشود. `LookupCache`، `LeaveWindow`، و سازنده بی‌آرگومان `PersonnelDbContext` دست نخورند.

تا این تأیید، DI-002 شروع نشود.
