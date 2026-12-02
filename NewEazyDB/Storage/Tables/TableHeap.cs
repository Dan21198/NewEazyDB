using System.Buffers.Binary;

namespace NewEazyDB.Storage.Tables;

using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;
using NewEazyDB.Storage.Pages;

/// <summary>
/// A heap file: an unordered collection of pages holding rows. Rows are
/// stored in <see cref="SlottedPage"/> format. A designated header page
/// (page 0) tracks the list of data page IDs.
///
/// Not thread-safe. Use from a single thread, or wrap in external locking.
/// (Multi-threaded inserts will be tested in a later phase with a proper
/// concurrency story.)
/// </summary>
public sealed class TableHeap
{
    private const uint Magic   = 0x4E454844;   // "NEHD"
    private const uint Version = 1;
    private const int  HeaderPrefixSize = 16;  // magic, version, count, reserved
    private const int  MaxDataPages = (Pager.PageSize - HeaderPrefixSize) / sizeof(uint);

    private readonly BufferPool _pool;
    private readonly int _headerPageId;
    private readonly List<int> _dataPageIds;
    private readonly HashSet<int> _dataPageSet;
    private int _lastInsertPageId = -1;

    /// <summary>Attach to an existing table whose header page is <paramref name="headerPageId"/>.</summary>
    public TableHeap(BufferPool pool, int headerPageId)
    {
        ArgumentNullException.ThrowIfNull(pool);
        _pool = pool;
        _headerPageId = headerPageId;
        _dataPageIds = ReadHeaderPage();
        _dataPageSet = [.. _dataPageIds];
    }

    /// <summary>Create a new table: allocate a header page, initialize it, return the heap.</summary>
    public static TableHeap Create(BufferPool pool)
    {
        ArgumentNullException.ThrowIfNull(pool);
        int headerPageId;
        using (var page = pool.NewPage())
        {
            headerPageId = page.PageId;
            var data = page.Data;
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), Version);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), 0);
        }
        return new TableHeap(pool, headerPageId);
    }

    public int HeaderPageId => _headerPageId;
    public int DataPageCount => _dataPageIds.Count;

    // ---------- Insert ----------

    public RowId Insert(ReadOnlySpan<byte> rowData)
    {
        if (rowData.Length == 0)
            throw new ArgumentException("Row data must be non-empty.", nameof(rowData));

        // 1. Try the last-inserted page (spatial locality for sequential inserts).
        if (_lastInsertPageId >= 0)
        {
            using var page = _pool.FetchPageWrite(_lastInsertPageId);
            var slotted = new SlottedPage(page);
            if (Fits(slotted, rowData.Length))
            {
                var slot = slotted.Insert(rowData);
                return new RowId(_lastInsertPageId, slot);
            }
        }

        // 2. Try each existing data page in order.
        foreach (var pageId in _dataPageIds.Where(pageId => pageId != _lastInsertPageId))
        {
            using var page = _pool.FetchPageWrite(pageId);
            var slotted = new SlottedPage(page);
            if (!Fits(slotted, rowData.Length)) continue;
            var slot = slotted.Insert(rowData);
            _lastInsertPageId = pageId;
            return new RowId(pageId, slot);
        }

        // 3. No existing page has room — allocate a new one.
        return InsertIntoNewPage(rowData);
    }

    private RowId InsertIntoNewPage(ReadOnlySpan<byte> rowData)
    {
        if (_dataPageIds.Count >= MaxDataPages)
            throw new InvalidOperationException(
                $"Table has reached maximum data pages ({MaxDataPages}).");

        using var page = _pool.NewPage();
        var newPageId = page.PageId;
        var slotted = new SlottedPage(page);   // initializes header on first use
        var slot = slotted.Insert(rowData);
        // page disposed -> not yet dirty-flushed? Disposal marks dirty. Flushed later.
        _dataPageIds.Add(newPageId);
        _dataPageSet.Add(newPageId);
        _lastInsertPageId = newPageId;
        AppendDataPageIdToHeader(newPageId);
        return new RowId(newPageId, slot);
    }

    // ---------- Get ----------

    public byte[] Get(RowId rid)
    {
        if (rid.SlotId == 0 && !_dataPageIds.Contains(rid.PageId))
            throw new ArgumentException($"Page {rid.PageId} is not a data page of this table.", nameof(rid));

        using var page = _pool.FetchPageRead(rid.PageId);
        var slotted = new SlottedPage(page);
        return rid.SlotId >= slotted.SlotCount ? throw new ArgumentException($"Slot {rid.SlotId} out of range on page {rid.PageId}."
            , nameof(rid)) : [.. slotted.GetRow(rid.SlotId)]; // copy out
    }

    // ---------- Delete ----------

    public bool Delete(RowId rid)
    {
        using var page = _pool.FetchPageWrite(rid.PageId);
        var slotted = new SlottedPage(page);
        return rid.SlotId < slotted.SlotCount && slotted.Delete(rid.SlotId);
    }

    // ---------- Scan ----------

    public TableHeapIterator Scan() => new(_pool, _dataPageIds.ToArray());

    /// <summary>
    /// Update the row at <paramref name="rid"/>. If the new row fits in the
    /// current page (either at the same offset or at the top of free space),
    /// updates in place and returns the same <paramref name="rid"/>.
    /// Otherwise, deletes the old row and inserts the new one, returning
    /// a new RowId. The caller must use the returned RowId for future access.
    /// </summary>
    public RowId Update(RowId rid, ReadOnlySpan<byte> newRowData)
    {
        if (!_dataPageSet.Contains(rid.PageId))
            throw new ArgumentException($"Page {rid.PageId} is not a data page of this table.", nameof(rid));
        if (newRowData.Length == 0)
            throw new ArgumentException("Row data must be non-empty.", nameof(newRowData));

        // Try in-place update first.
        {
            using var page = _pool.FetchPageWrite(rid.PageId);
            var slotted = new SlottedPage(page);
            if (rid.SlotId >= slotted.SlotCount)
                throw new ArgumentException($"Slot {rid.SlotId} out of range.", nameof(rid));

            try
            {
                slotted.UpdateInPlace(rid.SlotId, newRowData);
                return rid;   // RowId unchanged
            }
            catch (InvalidOperationException)
            {
                // Doesn't fit in the page — fall through to delete+insert.
            }
        }

        // Delete + insert. The caller gets a new RowId.
        Delete(rid);
        return Insert(newRowData);
    }

    /// <summary>
    /// Compact every page in this table, reclaiming garbage bytes left by
    /// deleted rows and by size-decreasing updates. Does NOT free pages that
    /// become entirely empty (that's a later feature).
    /// </summary>
    public void Compact()
    {
        foreach (var pageId in _dataPageIds)
        {
            using var page = _pool.FetchPageWrite(pageId);
            var slotted = new SlottedPage(page);
            slotted.Compact();
        }
    }


    // ---------- Header page I/O ----------

    private List<int> ReadHeaderPage()
    {
        using var page = _pool.FetchPageRead(_headerPageId);
        var data = page.Data;

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0));
        if (magic != Magic)
            throw new InvalidOperationException(
                $"Page {_headerPageId} is not a TableHeap header (magic 0x{magic:X8}).");
        var version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        if (version != Version)
            throw new InvalidOperationException(
                $"Unsupported TableHeap version {version}.");

        var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
        if (count > MaxDataPages)
            throw new InvalidOperationException(
                $"Header says {count} data pages, max is {MaxDataPages}.");

        var list = new List<int>((int)count);
        for (var i = 0; i < count; i++)
        {
            var id = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(HeaderPrefixSize + i * 4));
            list.Add((int)id);
        }
        return list;
    }

    private void AppendDataPageIdToHeader(int newPageId)
    {
        using var page = _pool.FetchPageWrite(_headerPageId);
        var data = page.Data;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
        var offset = HeaderPrefixSize + (int)count * 4;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), (uint)newPageId);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), count + 1);
    }

    private static bool Fits(SlottedPage slotted, int rowLength)
        => slotted.FreeSpaceSize >= SlottedPage.SlotSize + rowLength;
}