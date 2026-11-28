namespace TestEazyDB;

using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;
using NewEazyDB.Storage.Pages;
using NewEazyDB.Storage.Tables;

public sealed class TableHeapTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp() =>
        _path = Path.Combine(Path.GetTempPath(), $"th_test_{Guid.NewGuid():N}.db");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static byte[] MakeRow(byte marker, int length)
    {
        var row = new byte[length];
        row[0] = marker;
        for (var i = 1; i < length; i++) row[i] = (byte)i;
        return row;
    }

    // ---------- Creation / reopen ----------

    [Test]
    public void Create_AllocatesHeaderPage()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        Assert.That(table.DataPageCount, Is.EqualTo(0));
        Assert.That(pager.PageCount, Is.EqualTo(1));   // just the header
    }

    [Test]
    public void Reopen_AttachesToExistingTable()
    {
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var table = TableHeap.Create(pool);
            table.Insert(MakeRow(0xAA, 10));
            table.Insert(MakeRow(0xBB, 20));
            pool.Flush();
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var table = new TableHeap(pool, headerPageId: 0);
            Assert.That(table.DataPageCount, Is.EqualTo(1));

            using var iter = table.Scan();
            var rows = new List<byte[]>();
            while (iter.MoveNext()) rows.Add(iter.CurrentData);
            Assert.That(rows.Count, Is.EqualTo(2));
        }
    }

    [Test]
    public void BadHeaderPage_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        pool.NewPage().Dispose();   // page 0 has all zeros — invalid magic

        Assert.Throws<InvalidOperationException>(() => new TableHeap(pool, 0));
    }

    // ---------- Insert / Get ----------

    [Test]
    public void Insert_SingleRow_GetReturnsSameBytes()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        var row = MakeRow(0x42, 50);
        var rid = table.Insert(row);

        Assert.That(table.Get(rid), Is.EqualTo(row));
    }

    [Test]
    public void Insert_SpillsToSecondPage_WhenFirstFills()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        // Each row 1000 bytes; only ~4 fit per page.
        var ids = new List<RowId>();
        for (var i = 0; i < 10; i++)
            ids.Add(table.Insert(MakeRow((byte)i, 1000)));

        Assert.That(table.DataPageCount, Is.GreaterThan(1));

        // Every row still retrievable and correct.
        for (var i = 0; i < 10; i++)
        {
            var got = table.Get(ids[i]);
            Assert.That(got[0], Is.EqualTo((byte)i));
            Assert.That(got.Length, Is.EqualTo(1000));
        }
    }

    [Test]
    public void Insert_TooLargeRow_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        // A row bigger than one page.
        var tooBig = new byte[Pager.PageSize];
        // NewPage path: allocates a page, SlottedPage.Insert throws.
        // No existing page has room, so the new page is allocated and Insert throws.
        // We must ensure no orphan page leaks in this case — but currently it will.
        Assert.Throws<InvalidOperationException>(() => table.Insert(tooBig));
    }

    // ---------- Delete ----------

    [Test]
    public void Delete_ThenGet_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        var rid = table.Insert(MakeRow(0xAA, 10));
        Assert.That(table.Delete(rid), Is.True);
        Assert.Throws<InvalidOperationException>(() => table.Get(rid));
    }

    [Test]
    public void Delete_Twice_ReturnsFalseSecondTime()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        var rid = table.Insert(MakeRow(0xAA, 10));
        Assert.That(table.Delete(rid), Is.True);
        Assert.That(table.Delete(rid), Is.False);
    }

    // ---------- Scan ----------

    [Test]
    public void Scan_EmptyTable_YieldsNothing()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        using var iter = table.Scan();
        Assert.That(iter.MoveNext(), Is.False);
    }

    [Test]
    public void Scan_MultiplePages_AllRowsReturnedInOrder()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        // 20 rows of 800 bytes each — spills to several pages.
        for (var i = 0; i < 20; i++)
            table.Insert(MakeRow((byte)i, 800));

        using var iter = table.Scan();
        var seen = new List<byte>();
        while (iter.MoveNext())
            seen.Add(iter.CurrentData[0]);

        Assert.That(seen.Count, Is.EqualTo(20));
        // Insert order matches scan order because inserts are sequential.
        Assert.That(seen, Is.EqualTo(Enumerable.Range(0, 20).Select(i => (byte)i).ToList()));
    }

    [Test]
    public void Scan_SkipsDeletedRows()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        var ids = new List<RowId>();
        for (var i = 0; i < 5; i++) ids.Add(table.Insert(MakeRow((byte)i, 10)));

        table.Delete(ids[1]);
        table.Delete(ids[3]);

        using var iter = table.Scan();
        var seen = new List<byte>();
        while (iter.MoveNext()) seen.Add(iter.CurrentData[0]);

        Assert.That(seen, Is.EqualTo(new List<byte> { 0, 2, 4 }));
    }

    [Test]
    public void Scan_HoldsOnlyOnePageLatchAtATime()
    {
        // Indirect check: pool size of 2 with a table spanning 3 pages.
        // If the iterator held multiple latches, fetching would deadlock
        // or throw once it tried to advance past page 2.
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 2, pinTimeoutMs: 200);
        var table = TableHeap.Create(pool);

        for (var i = 0; i < 6; i++)
            table.Insert(MakeRow((byte)i, 2000));   // ~2 rows per page → 3 pages

        using var iter = table.Scan();
        var count = 0;
        while (iter.MoveNext()) count++;
        Assert.That(count, Is.EqualTo(6));
    }

    // ---------- Persistence ----------

    [Test]
    public void InsertDeleteReopen_StatePersists()
    {
        RowId keptRid;
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var table = TableHeap.Create(pool);
            var rid0 = table.Insert(MakeRow(0x10, 100));
            keptRid = table.Insert(MakeRow(0x20, 100));
            var rid2 = table.Insert(MakeRow(0x30, 100));
            table.Delete(rid0);
            table.Delete(rid2);
            pool.Flush();
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var table = new TableHeap(pool, 0);
            Assert.That(table.DataPageCount, Is.EqualTo(1));

            using var iter = table.Scan();
            Assert.That(iter.MoveNext(), Is.True);
            Assert.That(iter.CurrentData[0], Is.EqualTo(0x20));
            Assert.That(iter.MoveNext(), Is.False);

            Assert.That(table.Get(keptRid)[0], Is.EqualTo(0x20));
        }
    }

    // ---------- Stress ----------

    [Test]
    public void ManyRows_ManyPages_AllRetrievableAndScannable()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var table = TableHeap.Create(pool);

        // 200 rows × 500 bytes = ~100 KB, spread over many pages.
        var rids = new List<RowId>();
        for (var i = 0; i < 200; i++)
            rids.Add(table.Insert(MakeRow((byte)(i % 256), 500)));

        Assert.That(table.DataPageCount, Is.GreaterThan(1));

        for (var i = 0; i < 200; i++)
            Assert.That(table.Get(rids[i]).Length, Is.EqualTo(500));

        using var iter = table.Scan();
        var count = 0;
        while (iter.MoveNext()) count++;
        Assert.That(count, Is.EqualTo(200));
    }
}