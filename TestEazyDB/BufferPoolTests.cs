namespace TestEazyDB;

using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;

public sealed class BufferPoolTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp() =>
        _path = Path.Combine(Path.GetTempPath(), $"bp_test_{Guid.NewGuid():N}.db");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    [Test]
    public void NewPool_EmptyAndZeroCounts()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        Assert.That(pool.PoolSize, Is.EqualTo(8));
        Assert.That(pool.PinnedCount, Is.EqualTo(0));
        Assert.That(pool.DirtyCount, Is.EqualTo(0));
    }

    [Test]
    public void NewPage_WritesToDiskImmediately()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        using var page = pool.NewPage();
        Assert.That(page.PageId, Is.EqualTo(0));
        Assert.That(pager.PageCount, Is.EqualTo(1));
    }

    [Test]
    public void WriteThenFetch_ReturnsSameData()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        using (var p = pool.NewPage())
            p.Data[0] = 42;

        using var read = pool.FetchPageRead(0);
        Assert.That(read.Data[0], Is.EqualTo(42));
    }

    [Test]
    public void Flush_PersistsToDisk()
    {
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 8))
        {
            using var p = pool.NewPage();
            p.Data[0] = 99;
            pool.Flush();
        }

        // Reopen and read directly from the pager.
        using var pager2 = new Pager(_path);
        var buf = new byte[Pager.PageSize];
        pager2.ReadPage(0, buf);
        Assert.That(buf[0], Is.EqualTo(99));
    }

    [Test]
    public void Eviction_FlushesDirtyFrame()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 2);

        using (var p = pool.NewPage()) p.Data[0] = 1;
        using (var p = pool.NewPage()) p.Data[0] = 2;
        using (var p = pool.NewPage()) p.Data[0] = 3; // evicts page 0 or 1

        // Verify all three survive a reopen.
        pool.Flush();
        using var pager2 = new Pager(_path);
        for (var i = 0; i < 3; i++)
        {
            var buf = new byte[Pager.PageSize];
            pager2.ReadPage(i, buf);
            Assert.That(buf[0], Is.EqualTo((byte)(i + 1)));
        }
    }

    [Test]
    public void TwoReadersFromDifferentThreads_BothSeeSameData()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        using (var p = pool.NewPage()) p.Data[0] = 11;

        var start = new Barrier(2);
        int a = 0, b = 0;

        var t1 = Task.Run(() =>
        {
            start.SignalAndWait();
            using var r = pool.FetchPageRead(0);
            Volatile.Write(ref a, r.Data[0]);
        });

        var t2 = Task.Run(() =>
        {
            start.SignalAndWait();
            using var r = pool.FetchPageRead(0);
            Volatile.Write(ref b, r.Data[0]);
        });

        Task.WaitAll(t1, t2);

        Assert.That(a, Is.EqualTo(11));
        Assert.That(b, Is.EqualTo(11));
    }

    [Test]
    public void NestedFetchOnSameThread_ThrowsRecursion()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        using (var p = pool.NewPage()) { }

        using var r1 = pool.FetchPageRead(0);
        Assert.Throws<LockRecursionException>(() => pool.FetchPageRead(0));
    }

    [Test]
    public void TwoWritersToSamePage_SecondTimesOut()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        pool.NewPage().Dispose();

        using var w = pool.FetchPageWrite(0);

        var ex = Assert.ThrowsAsync<TimeoutException>(() =>
            Task.Run(() => pool.FetchPageWrite(0)));
    }

    [Test]
    public void TooManyPinnedPages_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 2);

        var a = pool.NewPage();
        var b = pool.NewPage();
        // Both frames pinned. A third NewPage has nowhere to go.
        Assert.Throws<InvalidOperationException>(() => pool.NewPage());
        a.Dispose();
        b.Dispose();
    }

    [Test]
    public void Dispose_FlushesAllDirtyPages()
    {
        using (var pager = new Pager(_path))
        {
            using (var pool = new BufferPool(pager, poolSize: 8))
            using (var p = pool.NewPage())
                p.Data[0] = 77;
        }

        using var pager2 = new Pager(_path);
        var buf = new byte[Pager.PageSize];
        pager2.ReadPage(0, buf);
        Assert.That(buf[0], Is.EqualTo(77));
    }

    [Test]
    public void ConcurrentWriters_ToDistinctPages_AllSucceed()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 32);

        // Pre-allocate pages sequentially (NewPage is serialized by _allocLock).
        for (var i = 0; i < 20; i++) pool.NewPage().Dispose();

        Parallel.For(0, 20, i =>
        {
            using var p = pool.FetchPageWrite(i);
            p.Data[0] = (byte)i;
        });

        for (var i = 0; i < 20; i++)
            using (var r = pool.FetchPageRead(i))
                Assert.That(r.Data[0], Is.EqualTo((byte)i));
    }

    [Test]
    public void FetchNonExistentPage_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 8);

        Assert.Throws<ArgumentOutOfRangeException>(() => pool.FetchPageRead(99));
    }
}