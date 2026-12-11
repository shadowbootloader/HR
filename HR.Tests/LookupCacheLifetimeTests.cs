using HR.Data.Entities;
using HR.Services.Data;

namespace HR.Tests;

public sealed class LookupCacheLifetimeTests : IAsyncLifetime
{
    private const string Expired = "این نسخه از کش فهرست پس از بارگذاری مجدد منقضی شده است.";
    private const string MissingFactory = "کارخانه زمینه LookupCache تنظیم نشده است.";

    public Task InitializeAsync() => LookupCache.ResetForTestsAsync();

    public Task DisposeAsync() => LookupCache.ResetForTestsAsync();

    [Fact]
    public async Task R1_ConcurrentGetAsync_LoadsOnce_AndDisposesTheSession()
    {
        var store = new FakeLookupStore { LoadEntered = Gate(), LoadRelease = Gate() };
        store.Tables.Add(AbilityRows(new LookupItem(1, "موجود")));
        LookupCache.UseStore(store);

        var first = LookupCache.GetAsync();
        await store.LoadEntered!.Task;
        var second = LookupCache.GetAsync();

        Assert.False(second.IsCompleted);
        Assert.Equal(1, store.LoadOpens);

        store.LoadRelease!.TrySetResult(true);
        var left = await first;
        var right = await second;

        Assert.Same(left, right);
        Assert.Equal(1, store.LoadOpens);
        Assert.Equal(1, store.LoadDisposes);
    }

    [Fact]
    public async Task R2_ReloadWaitsForBlockedInsert_AndDoesNotLoad()
    {
        var (cache, store) = await LoadAbility();
        store.InsertEntered = Gate();
        store.InsertRelease = Gate();
        var resolve = cache.ResolveOrCreateAsync<Ability>("تازه");
        await store.InsertEntered.Task;

        var reload = LookupCache.ReloadAsync();
        Assert.False(reload.IsCompleted);
        Assert.Equal(1, store.LoadOpens);

        store.InsertRelease.TrySetResult(true);
        await resolve;
        await reload;

        Assert.Equal(1, store.LoadOpens);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ResolveOrCreateAsync<Ability>("بعد"));
        Assert.Equal(Expired, error.Message);
    }

    [Fact]
    public async Task R3_ConcurrentResolve_InsertsTheSameTitleOnce()
    {
        var (cache, store) = await LoadAbility();
        store.InsertEntered = Gate();
        store.InsertRelease = Gate();

        var first = cache.ResolveOrCreateAsync<Ability>("تکرار");
        await store.InsertEntered.Task;
        var second = cache.ResolveOrCreateAsync<Ability>("تکرار");
        Assert.False(second.IsCompleted);
        Assert.Equal(1, store.InsertOpens);

        store.InsertRelease.TrySetResult(true);
        var left = await first;
        var right = await second;

        Assert.Equal(left, right);
        Assert.Equal(1, store.InsertOpens);
        Assert.Equal(1, store.InsertDisposes);
        Assert.Single(cache.Get<Ability>(), item => item.Title == "تکرار");
    }

    [Fact]
    public async Task E1_ExpiredInstance_RejectsResolve_AndStillReadsPreviousRows()
    {
        var (cache, store) = await LoadAbility();
        var before = cache.Get<Ability>();
        await LookupCache.ReloadAsync();

        var resolve = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cache.ResolveAsync(typeof(Ability), "تازه", true));
        var create = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cache.ResolveOrCreateAsync<Ability>("تازه"));

        Assert.Equal(Expired, resolve.Message);
        Assert.Equal(Expired, create.Message);
        Assert.Equal(0, store.InsertOpens);
        var after = cache.Get<Ability>();
        Assert.NotSame(before, after);
        Assert.Equal(before.Select(item => item.Id), after.Select(item => item.Id));
        Assert.Equal(after.Select(item => item.Title), cache[nameof(Ability)].Select(item => item.Title));
    }

    [Fact]
    public async Task E2_GetAsyncAfterReload_LoadsANewInstance()
    {
        var (cache, store) = await LoadAbility();
        await LookupCache.ReloadAsync();
        var again = await LookupCache.GetAsync();

        Assert.NotSame(cache, again);
        Assert.Equal(2, store.LoadOpens);
        Assert.Equal(2, store.LoadDisposes);
    }

    [Fact]
    public async Task D1_SuccessfulLoad_DisposesTheSessionOnce()
    {
        var store = new FakeLookupStore();
        store.Tables.Add(AbilityRows(new LookupItem(1, "موجود")));
        LookupCache.UseStore(store);

        var cache = await LookupCache.GetAsync();

        Assert.Equal(1, store.LoadOpens);
        Assert.Equal(1, store.LoadDisposes);
        Assert.Equal("موجود", cache.Get<Ability>().Single().Title);
    }

    [Fact]
    public async Task D2_LoadFailure_DisposesTheSession_AndLeavesTheCacheUnpublished()
    {
        var store = new FakeLookupStore { ThrowTables = true };
        store.Tables.Add(AbilityRows(new LookupItem(1, "موجود")));
        LookupCache.UseStore(store);

        await Assert.ThrowsAsync<InvalidOperationException>(() => LookupCache.GetAsync());
        Assert.Equal(1, store.LoadDisposes);

        var cache = await LookupCache.GetAsync();

        Assert.Equal(2, store.LoadOpens);
        Assert.Equal(2, store.LoadDisposes);
        Assert.Equal("موجود", cache.Get<Ability>().Single().Title);
    }

    [Fact]
    public async Task D3_InsertFailure_DisposesTheWrite_AndDoesNotAppend()
    {
        var (cache, store) = await LoadAbility();
        store.InsertError = new InvalidOperationException("درج نشد");
        var before = cache.Get<Ability>().Count;

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ResolveOrCreateAsync<Ability>("نو"));

        Assert.Equal(before, cache.Get<Ability>().Count);
        Assert.Equal(1, store.InsertOpens);
        Assert.Equal(1, store.InsertDisposes);
    }

    [Fact]
    public async Task D4_SuccessfulInsert_DisposesTheWrite_AndAppends()
    {
        var (cache, store) = await LoadAbility();

        var id = await cache.ResolveOrCreateAsync<Ability>("نو");

        Assert.Equal(1, store.InsertDisposes);
        Assert.Contains(cache.Get<Ability>(), item => item.Id == id && item.Title == "نو");
    }

    [Fact]
    public async Task F1_MissingFactory_Throws_AndDoesNotOpenALoad()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => LookupCache.GetAsync());

        Assert.Equal(MissingFactory, error.Message);
    }

    [Fact]
    public void F2_NullFactory_ThrowsArgumentNull()
    {
        Assert.Throws<ArgumentNullException>(() => LookupCache.UseFactory(null!));
    }

    [Fact]
    public async Task C1_NonCatalog_DoesNotInsert()
    {
        var (cache, store) = await LoadAbility();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cache.ResolveAsync(typeof(Gender), "زن", true));

        Assert.Equal("«زن» در جدول Gender وجود ندارد. آن را از فهرست انتخاب کنید یا در داده پایه ثبت کنید.", error.Message);
        Assert.Equal(0, store.InsertOpens);
    }

    [Fact]
    public async Task C2_EmptyAndDash_DoNotInsert()
    {
        var (cache, store) = await LoadAbility();

        var empty = await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ResolveOrCreateAsync<Ability>("  "));
        var dash = await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ResolveOrCreateAsync<Software>("—"));

        Assert.Equal("مقداری برای جدول Ability انتخاب نشده است.", empty.Message);
        Assert.Equal("مقداری برای جدول Software انتخاب نشده است.", dash.Message);
        Assert.Equal(0, store.InsertOpens);
    }

    [Fact]
    public async Task C3_CaseDifference_MatchesWithoutASecondInsert()
    {
        var store = new FakeLookupStore();
        store.Tables.Add(new LookupTableData(typeof(Software), new[] { new LookupItem(4, "Excel") }));
        LookupCache.UseStore(store);
        var cache = await LookupCache.GetAsync();

        var id = await cache.ResolveOrCreateAsync<Software>("excel");

        Assert.Equal(4, id);
        Assert.Equal(0, store.InsertOpens);
    }

    [Fact]
    public async Task S1_TwoSnapshots_AreIndependent()
    {
        var (cache, _) = await LoadAbility();

        var first = AsList(cache.Get<Ability>());
        var second = AsList(cache.Get<Ability>());

        Assert.NotSame(first, second);
        first.Clear();
        Assert.NotEmpty(second);
        Assert.NotEmpty(cache.Get<Ability>());
    }

    [Fact]
    public async Task S2_EnumeratingAnEarlierSnapshot_DuringInsert_DoesNotChangeIt()
    {
        var (cache, store) = await LoadAbility();
        var snapshot = AsList(cache.Get<Ability>());
        var original = snapshot.Select(item => item.Id).ToArray();
        store.InsertEntered = Gate();
        store.InsertRelease = Gate();
        var pending = cache.ResolveOrCreateAsync<Ability>("تازه");
        await store.InsertEntered.Task;

        var seen = new List<short>();
        foreach (var row in snapshot)
            seen.Add(row.Id);

        Assert.Equal(original, seen);
        store.InsertRelease.TrySetResult(true);
        await pending;
        Assert.Equal(original, snapshot.Select(item => item.Id));
        Assert.Contains(cache.Get<Ability>(), item => item.Title == "تازه");
    }

    [Fact]
    public async Task S3_SnapshotTakenAfterInsert_ContainsTheNewItem()
    {
        var (cache, _) = await LoadAbility();
        var before = cache.Get<Ability>();

        await cache.ResolveOrCreateAsync<Ability>("نو");
        var after = cache.Get<Ability>();

        Assert.DoesNotContain(before, item => item.Title == "نو");
        Assert.Contains(after, item => item.Title == "نو");
    }

    [Fact]
    public async Task S4_MutatingASnapshot_DoesNotChangeTheCache()
    {
        var (cache, _) = await LoadAbility();
        var snapshot = AsList(cache.Get<Ability>());

        snapshot.Add(new LookupItem(99, "دستکاری"));
        snapshot.RemoveAt(0);

        var again = cache.Get<Ability>();
        Assert.DoesNotContain(again, item => item.Id == 99);
        Assert.Contains(again, item => item.Title == "موجود");
    }

    [Fact]
    public async Task S5_SnapshotRaceWithReload_KeepsTheEarlierRows()
    {
        var (cache, _) = await LoadAbility();
        var snapshot = AsList(cache.Get<Ability>());
        var ids = snapshot.Select(item => item.Id).ToArray();
        var reads = Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => cache.Get<Ability>().Select(item => item.Id).ToArray()))
            .ToArray();

        await LookupCache.ReloadAsync();
        var results = await Task.WhenAll(reads);

        Assert.All(results, row => Assert.Equal(ids, row));
        Assert.Equal(ids, snapshot.Select(item => item.Id));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => cache.ResolveOrCreateAsync<Ability>("بعد"));
        Assert.Equal(Expired, error.Message);
    }

    [Fact]
    public async Task S6_SnapshotDuringResolveOrCreate_DoesNotSeeTheUncommittedRow()
    {
        var (cache, store) = await LoadAbility();
        store.InsertEntered = Gate();
        store.InsertRelease = Gate();
        var pending = cache.ResolveOrCreateAsync<Ability>("تازه");
        await store.InsertEntered.Task;

        var during = cache.Get<Ability>();

        Assert.DoesNotContain(during, item => item.Title == "تازه");
        store.InsertRelease.TrySetResult(true);
        await pending;
        Assert.DoesNotContain(during, item => item.Title == "تازه");
        Assert.Contains(cache.Get<Ability>(), item => item.Title == "تازه");
    }

    [Fact]
    public async Task S7_SnapshotCompletesWhileInsertHoldsTheGate()
    {
        var (cache, store) = await LoadAbility();
        store.InsertEntered = Gate();
        store.InsertRelease = Gate();
        var pending = cache.ResolveOrCreateAsync<Ability>("تازه");
        await store.InsertEntered.Task;

        var during = cache[nameof(Ability)];

        Assert.DoesNotContain(during, item => item.Title == "تازه");
        store.InsertRelease.TrySetResult(true);
        await pending;
    }

    [Fact]
    public async Task UnknownKey_ReturnsAnEmptySnapshot()
    {
        var (cache, _) = await LoadAbility();

        Assert.Empty(cache["Missing"]);
        Assert.Empty(cache.Get<Gender>());
    }

    [Fact]
    public async Task Dispose_CanBeCalledTwice()
    {
        var (cache, _) = await LoadAbility();

        cache.Dispose();
        cache.Dispose();
        Assert.Equal("موجود", cache.Get<Ability>().Single().Title);
    }

    private static async Task<(LookupCache Cache, FakeLookupStore Store)> LoadAbility()
    {
        var store = new FakeLookupStore();
        store.Tables.Add(AbilityRows(new LookupItem(1, "موجود")));
        LookupCache.UseStore(store);
        return (await LookupCache.GetAsync(), store);
    }

    private static LookupTableData AbilityRows(params LookupItem[] rows)
        => new(typeof(Ability), rows);

    private static List<LookupItem> AsList(IReadOnlyList<LookupItem> snapshot)
        => Assert.IsType<List<LookupItem>>(snapshot);

    private static TaskCompletionSource<bool> Gate()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class FakeLookupStore : ILookupStore
    {
        public int LoadOpens;
        public int InsertOpens;
        public int LoadDisposes;
        public int InsertDisposes;
        public List<LookupTableData> Tables { get; } = new();
        public bool ThrowTables;
        public TaskCompletionSource<bool>? LoadEntered;
        public TaskCompletionSource<bool>? LoadRelease;
        public TaskCompletionSource<bool>? InsertEntered;
        public TaskCompletionSource<bool>? InsertRelease;
        public Exception? InsertError;
        private short _nextId = 10;

        public async Task<ILookupSession> OpenLoadAsync()
        {
            Interlocked.Increment(ref LoadOpens);
            LoadEntered?.TrySetResult(true);
            if (LoadRelease != null)
                await LoadRelease.Task;
            if (ThrowTables)
            {
                ThrowTables = false;
                return new ThrowingSession(() => Interlocked.Increment(ref LoadDisposes));
            }

            return new MemorySession(Tables.ToList(), () => Interlocked.Increment(ref LoadDisposes));
        }

        public Task<ILookupWrite> OpenInsertAsync()
        {
            Interlocked.Increment(ref InsertOpens);
            return Task.FromResult<ILookupWrite>(new MemoryWrite(this));
        }

        private short NextId() => _nextId++;

        private sealed class MemorySession : ILookupSession
        {
            private readonly Action _onDispose;
            public MemorySession(IReadOnlyList<LookupTableData> tables, Action onDispose)
            {
                Tables = tables;
                _onDispose = onDispose;
            }

            public IReadOnlyList<LookupTableData> Tables { get; }

            public ValueTask DisposeAsync()
            {
                _onDispose();
                return ValueTask.CompletedTask;
            }
        }

        private sealed class ThrowingSession : ILookupSession
        {
            private readonly Action _onDispose;
            public ThrowingSession(Action onDispose) => _onDispose = onDispose;
            public IReadOnlyList<LookupTableData> Tables => throw new InvalidOperationException("بار شکست خورد");
            public ValueTask DisposeAsync()
            {
                _onDispose();
                return ValueTask.CompletedTask;
            }
        }

        private sealed class MemoryWrite : ILookupWrite
        {
            private readonly FakeLookupStore _owner;
            public MemoryWrite(FakeLookupStore owner) => _owner = owner;

            public async Task<LookupItem?> InsertAsync(Type entityType, string title)
            {
                _owner.InsertEntered?.TrySetResult(true);
                if (_owner.InsertRelease != null)
                    await _owner.InsertRelease.Task;
                if (_owner.InsertError != null)
                    throw _owner.InsertError;
                return new LookupItem(_owner.NextId(), title);
            }

            public ValueTask DisposeAsync()
            {
                Interlocked.Increment(ref _owner.InsertDisposes);
                return ValueTask.CompletedTask;
            }
        }
    }
}
