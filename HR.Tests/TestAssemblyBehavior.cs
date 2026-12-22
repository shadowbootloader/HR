// AuthSession and FileStorageService.EnvironmentVariable are process-global and
// shared across test collections. Disable assembly-level parallelization so those
// collections cannot race. In-test Task.WhenAll concurrency inside
// LeaveConcurrencySqlTests is unaffected: it does not depend on xUnit collection
// scheduling.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
