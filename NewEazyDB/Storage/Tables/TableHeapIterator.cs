namespace NewEazyDB.Storage.Tables;

using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Pages;

/// <summary>
/// Sequential scan over a TableHeap. Holds one page's read latch at a time,
/// copying each row into a fresh byte[] before advancing. Safe to use with
/// concurrent inserts; the scan is a point-in-time snapshot per page.
/// </summary>
public sealed class TableHeapIterator : IDisposable
{
    private readonly BufferPool _pool;
    private readonly int[] _dataPageIds;
    private int _pageIdx;
    private ushort _slotIdx;
    private Page? _currentPage;
    private SlottedPage? _currentSlotted;
    private bool _disposed;

    internal TableHeapIterator(BufferPool pool, int[] dataPageIds)
    {
        _pool = pool;
        _dataPageIds = dataPageIds;
    }

    public RowId Current { get; private set; }
    public byte[] CurrentData { get; private set; } = Array.Empty<byte>();

    public bool MoveNext()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        while (true)
        {
            // Ensure we have a page to iterate.
            if (_currentPage == null)
            {
                if (_pageIdx >= _dataPageIds.Length) return false;
                _currentPage = _pool.FetchPageRead(_dataPageIds[_pageIdx++]);
                _currentSlotted = new SlottedPage(_currentPage);
                _slotIdx = 0;
            }

            // Walk slots on the current page.
            var slotted = _currentSlotted!;
            while (_slotIdx < slotted.SlotCount)
            {
                var slot = _slotIdx++;
                if (slotted.IsSlotDeleted(slot)) continue;
                var span = slotted.GetRow(slot);
                CurrentData = [.. span];
                Current = new RowId(_currentPage.PageId, slot);
                return true;
            }

            // Move to the next page.
            _currentPage.Dispose();
            _currentPage = null;
            _currentSlotted = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _currentPage?.Dispose();
        _currentPage = null;
        _currentSlotted = null;
    }
}