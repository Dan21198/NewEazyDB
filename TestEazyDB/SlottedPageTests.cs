namespace TestEazyDB;

using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;
using NewEazyDB.Storage.Pages;

public sealed class SlottedPageTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp() =>
        _path = Path.Combine(Path.GetTempPath(), $"sp_test_{Guid.NewGuid():N}.db");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    // Helper: allocate a single page in a fresh pool and return a write handle
    // plus a SlottedPage view. Caller disposes the returned Page.
    private static (Page page, SlottedPage slotted) NewSlotted(BufferPool pool)
    {
        var page = pool.NewPage();
        return (page, new SlottedPage(page));
    }

    [Test]
    public void FreshPage_InitializesHeader()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            Assert.That(slotted.SlotCount, Is.EqualTo(0));
            Assert.That(slotted.FreeSpaceSize, Is.EqualTo(Pager.PageSize - SlottedPage.HeaderSize));
            Assert.That(slotted.DeletedSlots, Is.EqualTo(0));
        }
    }

    [Test]
    public void Insert_SingleRow_RoundTrips()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            var row = new byte[] { 1, 2, 3, 4, 5 };
            var slot = slotted.Insert(row);
            Assert.That(slot, Is.EqualTo(0));
            Assert.That(slotted.SlotCount, Is.EqualTo(1));
            Assert.That(slotted.GetRow(slot).ToArray(), Is.EqualTo(row));
        }
    }

    [Test]
    public void Insert_MultipleRows_EachRoundTrips()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            var rows = new[]
            {
                new byte[] { 0xAA },
                new byte[] { 0xBB, 0xCC },
                Enumerable.Range(0, 100).Select(i => (byte)i).ToArray(),
            };
            foreach (var r in rows)
                slotted.Insert(r);

            Assert.That(slotted.SlotCount, Is.EqualTo(3));
            for (var i = 0; i < rows.Length; i++)
                Assert.That(slotted.GetRow((ushort)i).ToArray(), Is.EqualTo(rows[i]));
        }
    }

    [Test]
    public void Insert_EmptyRow_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
            Assert.Throws<ArgumentException>(() => slotted.Insert(ReadOnlySpan<byte>.Empty));
    }

    [Test]
    public void Insert_TooLargeRow_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            var tooBig = new byte[Pager.PageSize];
            Assert.Throws<InvalidOperationException>(() => slotted.Insert(tooBig));
        }
    }

    [Test]
    public void Insert_FillsPage_ThenThrows()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            // Insert rows until Insert throws; verify we can't fit any more.
            var row = new byte[100];
            var inserted = 0;
            while (slotted.FreeSpaceSize >= SlottedPage.SlotSize + 100)
            {
                slotted.Insert(row);
                inserted++;
            }

            // One more must throw.
            Assert.Throws<InvalidOperationException>(() => slotted.Insert(row));
            Assert.That(slotted.SlotCount, Is.EqualTo(inserted));
        }
    }

    [Test]
    public void GetRow_DeletedSlot_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            slotted.Insert([1]);
            slotted.Delete(0);
            Assert.Throws<InvalidOperationException>(() => slotted.GetRow(0));
        }
    }

    [Test]
    public void GetRow_OutOfRangeSlot_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            slotted.Insert([1]);
            Assert.Throws<ArgumentOutOfRangeException>(() => slotted.GetRow(5));
        }
    }

    [Test]
    public void Delete_MarksDeleted_ReturnsFalseOnSecondCall()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            slotted.Insert([1, 2, 3]);
            Assert.That(slotted.IsSlotDeleted(0), Is.False);
            Assert.That(slotted.Delete(0), Is.True);
            Assert.That(slotted.IsSlotDeleted(0), Is.True);
            Assert.That(slotted.Delete(0), Is.False);
            Assert.That(slotted.DeletedSlots, Is.EqualTo(1));
        }
    }

    [Test]
    public void Compact_ReclaimsDeletedSpace()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            // Fill a third of the page.
            var row = new byte[500];
            for (var i = 0; i < 6; i++) slotted.Insert(row);
            var freeBefore = slotted.FreeSpaceSize;

            // Delete every other row.
            for (ushort i = 0; i < 6; i += 2) slotted.Delete(i);
            Assert.That(slotted.FreeSpaceSize, Is.EqualTo(freeBefore)); // deletes don't reclaim

            slotted.Compact();

            // After compact, free space should have grown by the deleted data size.
            Assert.That(slotted.FreeSpaceSize, Is.GreaterThan(freeBefore));
            Assert.That(slotted.FreeSpaceSize, Is.EqualTo(freeBefore + 3 * 500));

            // Live rows still readable; deleted slots still tombstoned.
            Assert.That(slotted.IsSlotDeleted(0), Is.True);
            Assert.That(slotted.IsSlotDeleted(1), Is.False);
            Assert.That(slotted.GetRow(1).ToArray(), Is.EqualTo(row));
            Assert.That(slotted.GetRow(3).ToArray(), Is.EqualTo(row));
            Assert.That(slotted.GetRow(5).ToArray(), Is.EqualTo(row));
        }
    }

    [Test]
    public void Compact_PreservesSlotIndices()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            slotted.Insert([10]);
            slotted.Insert([20]);
            slotted.Insert([30]);
            slotted.Delete(1); // delete middle
            slotted.Compact();

            // Slots 0 and 2 must still hold their data at the same indices.
            Assert.That(slotted.GetRow(0).ToArray(), Is.EqualTo(new byte[] { 10 }));
            Assert.That(slotted.GetRow(2).ToArray(), Is.EqualTo(new byte[] { 30 }));
            Assert.That(slotted.IsSlotDeleted(1), Is.True);
        }
    }

    [Test]
    public void Compact_ThenInsert_ReusesReclaimedSpace()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 4);
        var (page, slotted) = NewSlotted(pool);
        using (page)
        {
            var row = new byte[1000];
            slotted.Insert(row);
            slotted.Insert(row);
            slotted.Insert(row);
            var freeBeforeDeletes = slotted.FreeSpaceSize;

            slotted.Delete(0);
            slotted.Delete(2);
            slotted.Compact();

            // We should have almost 2 * 1000 bytes back.
            Assert.That(slotted.FreeSpaceSize, Is.GreaterThanOrEqualTo(freeBeforeDeletes + 2000));

            // Insert a 2000-byte row — should now fit.
            var big = new byte[2000];
            Assert.DoesNotThrow(() => slotted.Insert(big));
        }
    }

    [Test]
    public void PageSurvivesEviction_DataIntact()
    {
        // Insert rows, force eviction by touching many more pages, re-fetch, verify.
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 2);

        int targetPageId;
        using (var page = pool.NewPage())
        {
            targetPageId = page.PageId;
            var slotted = new SlottedPage(page);
            slotted.Insert([1, 2, 3]);
            slotted.Insert([4, 5]);
        }

        // Force eviction by creating and using 3 more pages.
        for (var i = 0; i < 3; i++) pool.NewPage().Dispose();

        // Re-fetch.
        using (var page = pool.FetchPageWrite(targetPageId))
        {
            var slotted = new SlottedPage(page);
            Assert.That(slotted.SlotCount, Is.EqualTo(2));
            Assert.That(slotted.GetRow(0).ToArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(slotted.GetRow(1).ToArray(), Is.EqualTo(new byte[] { 4, 5 }));
        }
    }
}