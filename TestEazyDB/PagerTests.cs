namespace TestEazyDB;

using NewEazyDB.Storage.Files;

public sealed class PagerTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp()
    {
        _path = Path.Combine(Path.GetTempPath(), $"pager_test_{Guid.NewGuid():N}.db");
    }

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    // ---------- Basics ----------

    [Test]
    public void NewFile_HasZeroPages()
    {
        using var pager = new Pager(_path);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(pager.PageCount, Is.EqualTo(0));
            Assert.That(File.Exists(_path), Is.True);
        }
    }

    [Test]
    public void WriteThenRead_RoundTripsBytes()
    {
        using var pager = new Pager(_path);

        var page = new byte[Pager.PageSize];
        page[0] = 42;
        page[100] = 200;
        page[Pager.PageSize - 1] = 7;
        pager.WritePage(0, page);

        var readBack = new byte[Pager.PageSize];
        pager.ReadPage(0, readBack);

        Assert.That(readBack[0], Is.EqualTo(42));
        Assert.That(readBack[100], Is.EqualTo(200));
        Assert.That(readBack[Pager.PageSize - 1], Is.EqualTo(7));
    }

    [Test]
    public void WriteMultiplePages_ReadBackIndependently()
    {
        using var pager = new Pager(_path);
        for (var i = 0; i < 5; i++)
        {
            var page = new byte[Pager.PageSize];
            page[0] = (byte)i;
            pager.WritePage(i, page);
        }

        Assert.That(pager.PageCount, Is.EqualTo(5));

        for (var i = 0; i < 5; i++)
        {
            var page = new byte[Pager.PageSize];
            pager.ReadPage(i, page);
            Assert.That(page[0], Is.EqualTo(i));
        }
    }

    [Test]
    public void DataPersistsAcrossReopen()
    {
        using (var pager = new Pager(_path))
        {
            var page = new byte[Pager.PageSize];
            page[0] = 99;
            pager.WritePage(0, page);
        }

        using (var pager = new Pager(_path))
        {
            var page = new byte[Pager.PageSize];
            pager.ReadPage(0, page);
            Assert.That(page[0], Is.EqualTo(99));
        }
    }

    // ---------- Boundary / error cases ----------

    [Test]
    public void ReadingPastEnd_Throws()
    {
        using var pager = new Pager(_path);
        var buffer = new byte[Pager.PageSize];
        Assert.Throws<ArgumentOutOfRangeException>(() => pager.ReadPage(0, buffer));
    }

    [Test]
    public void WritingTwoPagesAhead_Throws()
    {
        using var pager = new Pager(_path);
        var buffer = new byte[Pager.PageSize];
        Assert.Throws<ArgumentOutOfRangeException>(() => pager.WritePage(1, buffer));
    }

    [Test]
    public void WritingAtPageCount_Appends()
    {
        using var pager = new Pager(_path);
        for (var i = 0; i < 3; i++)
            pager.WritePage(i, new byte[Pager.PageSize]);
        Assert.That(pager.PageCount, Is.EqualTo(3));
    }

    [Test]
    public void WrongBufferSize_Throws()
    {
        using var pager = new Pager(_path);
        pager.WritePage(0, new byte[Pager.PageSize]);

        Assert.Throws<ArgumentException>(() => pager.ReadPage(0, new byte[100]));
        Assert.Throws<ArgumentException>(() => pager.WritePage(0, new byte[100]));
    }

    [Test]
    public void NegativePageId_Throws()
    {
        using var pager = new Pager(_path);
        var buffer = new byte[Pager.PageSize];
        Assert.Throws<ArgumentOutOfRangeException>(() => pager.ReadPage(-1, buffer));
        Assert.Throws<ArgumentOutOfRangeException>(() => pager.WritePage(-1, buffer));
    }

    // ---------- Disposal ----------

    [Test]
    public void UseAfterDispose_Throws()
    {
        var pager = new Pager(_path);
        pager.Dispose();

        var buf = new byte[Pager.PageSize];
        Assert.Throws<ObjectDisposedException>(() => pager.ReadPage(0, buf));
        Assert.Throws<ObjectDisposedException>(() => pager.WritePage(0, buf));
        Assert.Throws<ObjectDisposedException>(() => _ = pager.PageCount);
    }

    [Test]
    public void DoubleDispose_DoesNotThrow()
    {
        var pager = new Pager(_path);
        pager.Dispose();
        pager.Dispose();
    }

    // ---------- Concurrency ----------

    [Test]
    public void ConcurrentWrites_ToDistinctPages_AllSucceed()
    {
        const int n = 100;
        using var pager = new Pager(_path);

        for (var i = 0; i < n; i++)
            pager.WritePage(i, new byte[Pager.PageSize]);

        Parallel.For(0, n, i =>
        {
            var buf = new byte[Pager.PageSize];
            buf[0] = (byte)i;
            pager.WritePage(i, buf);
        });

        for (var i = 0; i < n; i++)
        {
            var buf = new byte[Pager.PageSize];
            pager.ReadPage(i, buf);
            Assert.That(buf[0], Is.EqualTo((byte)i));
        }
    }

    [Test]
    public void ConcurrentReadAndWrite_DoesNotThrow()
    {
        const int pages = 50;
        const int rounds = 100;
        using var pager = new Pager(_path);

        for (var i = 0; i < pages; i++)
            pager.WritePage(i, new byte[Pager.PageSize]);

        var writer = Task.Run(() =>
        {
            for (var r = 0; r < rounds; r++)
                for (var i = 0; i < pages; i++)
                {
                    var buf = new byte[Pager.PageSize];
                    buf[0] = (byte)(r % 256);
                    pager.WritePage(i, buf);
                }
        });

        var readers = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var r = 0; r < rounds; r++)
                for (var i = 0; i < pages; i++)
                {
                    var buf = new byte[Pager.PageSize];
                    pager.ReadPage(i, buf);
                }
        })).ToArray();

        Task.WaitAll(readers.Append(writer).ToArray());
    }

    // ---------- Real-world edge: file shorter than PageSize ----------

    [Test]
    public void FileShorterThanOnePage_ReadThrows()
    {
        File.WriteAllBytes(_path, new byte[Pager.PageSize / 2]);

        using var pager = new Pager(_path);
        Assert.That(pager.PageCount, Is.EqualTo(0));

        var buf = new byte[Pager.PageSize];
        Assert.Throws<ArgumentOutOfRangeException>(() => pager.ReadPage(0, buf));
    }
}