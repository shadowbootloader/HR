using Xunit;

// Process-wide environment variables (HR_FILE_STORAGE, PERSONNEL_CONNECTION,
// HR_TEST_SQL*, HR_DI_LIFETIME_SQL*) and AuthSession are mutated by SQL collections.
// Disable assembly parallelization so AuthSession and DiLifetimeSql cannot race.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
