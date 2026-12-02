using System.Buffers.Binary;
using NewEazyDB.Storage.Files;

namespace NewEazyDB.Storage.Pages;

using NewEazyDB.Storage.Buffering;

/// <summary>
/// A view over the bytes of a <see cref="Page"/> that provides slot-based row
/// storage. Layout:
///
///   ┌─────────────────────────────────────────────────────────┐
///   │ Header (12 bytes)                                       │
///   │   u16 slotCount                                         │
///   │   u16 freeSpaceOffset   (where free space ends)         │
///   │   u16 freeSpaceSize     (how much free space)           │
///   │   u16 deletedSlots      (for diagnostics)               │
///   │   u32 reserved                                          │
///   ├─────────────────────────────────────────────────────────┤
///   │ Slot 0: (u16 offset, u16 length)   [length==0 = deleted]│
///   │ Slot 1: (u16 offset, u16 length)                        │
///   │ ...                                                     │
///   ├─────────────────────────────────────────────────────────┤
///   │                                                         │
///   │                      free space                         │
///   │                                                         │
///   ├─────────────────────────────────────────────────────────┤
///   │ Row data grows upward from the end of the page          │
///   └─────────────────────────────────────────────────────────┘
///
/// Slot entries are 4 bytes (offset + length). Insert is O(1): row goes at
/// the bottom of free space, slot appended at the top. Delete is O(1): the
/// slot's length is set to 0 (tombstone). Compact reclaims fragmented space.
///
/// The SlottedPage does NOT own the underlying Page — the caller must keep
/// the Page (and therefore its latch and pin) alive for as long as the
/// SlottedPage is in use.
/// </summary>
public sealed class SlottedPage
{
    public const int HeaderSize = 12;
    public const int SlotSize = 4;

    private const int OffsetSlotCount        = 0;
    private const int OffsetFreeSpaceOffset  = 2;
    private const int OffsetFreeSpaceSize    = 4;
    private const int OffsetDeletedSlots     = 6;
    // 8..11 reserved (u32)

    private readonly byte[] _data;

    public SlottedPage(Page page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _data = page.Data;
        PageId = page.PageId;

        if (IsEmpty())
            Initialize();
        else
            ValidateHeader();
    }

    public int PageId { get; }

    public ushort SlotCount => ReadU16(OffsetSlotCount);
    public ushort FreeSpaceSize => ReadU16(OffsetFreeSpaceSize);
    public ushort DeletedSlots => ReadU16(OffsetDeletedSlots);

    // ---------- Public operations ----------

    /// <summary>
    /// Insert a row, returning its slot index. Throws if the row plus its
    /// slot entry won't fit in the remaining free space (including the gap
    /// needed so freeSpaceOffset doesn't collide with the slot array).
    /// </summary>
    public ushort Insert(ReadOnlySpan<byte> rowData)
    {
        switch (rowData.Length)
        {
            case 0:
                throw new ArgumentException("Row data must be non-empty.", nameof(rowData));
            case > ushort.MaxValue:
                throw new ArgumentException($"Row size {rowData.Length} exceeds max {ushort.MaxValue}.");
        }

        var slotCount = SlotCount;
        var freeOffset = ReadU16(OffsetFreeSpaceOffset);
        var freeSize = ReadU16(OffsetFreeSpaceSize);

        var slotEnd = HeaderSize + (slotCount + 1) * SlotSize;
        var rowStart = freeOffset - rowData.Length;

        if (rowStart < slotEnd)
            throw new InvalidOperationException(
                $"Row of {rowData.Length} bytes does not fit; " +
                $"free space at [{HeaderSize + slotCount * SlotSize}..{freeOffset}), " +
                $"need {SlotSize + rowData.Length} bytes, have {freeSize}.");

        // 1. Write row bytes at the bottom of free space.
        rowData.CopyTo(_data.AsSpan(rowStart, rowData.Length));

        // 2. Write slot entry (offset, length).
        WriteU16(HeaderSize + slotCount * SlotSize,     (ushort)rowStart);
        WriteU16(HeaderSize + slotCount * SlotSize + 2, (ushort)rowData.Length);

        // 3. Update header.
        WriteU16(OffsetSlotCount, (ushort)(slotCount + 1));
        WriteU16(OffsetFreeSpaceOffset, (ushort)rowStart);
        WriteU16(OffsetFreeSpaceSize, (ushort)(freeSize - SlotSize - rowData.Length));

        return slotCount;
    }

    /// <summary>Returns a span over the row bytes for the given slot. Throws if the slot is deleted.</summary>
    public ReadOnlySpan<byte> GetRow(ushort slotId)
    {
        if (slotId >= SlotCount)
            throw new ArgumentOutOfRangeException(nameof(slotId),
                $"Slot {slotId} >= slot count {SlotCount}.");

        var (offset, length) = ReadSlot(slotId);
        return length == 0 ? throw new InvalidOperationException($"Slot {slotId} is deleted.") : _data.AsSpan(offset, length);
    }

    public bool IsSlotDeleted(ushort slotId)
    {
        if (slotId >= SlotCount) return true;
        var (_, length) = ReadSlot(slotId);
        return length == 0;
    }

    /// <summary>Mark a slot as deleted. Returns false if it was already deleted.</summary>
    public bool Delete(ushort slotId)
    {
        if (slotId >= SlotCount)
            throw new ArgumentOutOfRangeException(nameof(slotId));

        var (offset, length) = ReadSlot(slotId);
        if (length == 0) return false;

        WriteU16(HeaderSize + slotId * SlotSize + 2, 0);  // length = 0
        WriteU16(OffsetDeletedSlots, (ushort)(DeletedSlots + 1));
        // Note: free space is NOT reclaimed here — that's Compact's job.
        return true;
    }

    /// <summary>
    /// Defragment the page: pack live rows together at the bottom, remove
    /// deleted slots, rewrite all slot entries. Preserves slot indices for
    /// live rows (so existing RowIds remain valid) — deleted slots become
    /// real gaps in the slot array that the next Insert will append past.
    /// </summary>
    public void Compact()
    {
        // Snapshot all live rows (slot index and bytes).
        var live = new List<(ushort slot, byte[] bytes)>();
        for (ushort i = 0; i < SlotCount; i++)
        {
            var (offset, length) = ReadSlot(i);
            if (length == 0) continue;
            live.Add((i, _data.AsSpan(offset, length).ToArray()));
        }

        // Pack live rows from the bottom of the page upward, in slot order.
        // Writing back in slot order means the lowest-slot rows end up at the
        // highest addresses, but that's fine — offsets in slots record where.
        var writeOffset = Pager.PageSize;
        var newOffsets = new ushort[live.Count];

        for (var i = 0; i < live.Count; i++)
        {
            var len = live[i].bytes.Length;
            writeOffset -= len;
            live[i].bytes.CopyTo(_data, writeOffset);
            newOffsets[i] = (ushort)writeOffset;
        }

        // Rewrite slot array. Live slots get their new offsets; deleted slots keep
        // (0, 0). Slot indices are preserved so existing RowIds stay valid.
        var liveIdx = 0;
        for (ushort i = 0; i < SlotCount; i++)
        {
            var baseOff = HeaderSize + i * SlotSize;
            if (liveIdx < live.Count && live[liveIdx].slot == i)
            {
                WriteU16(baseOff, newOffsets[liveIdx]);
                WriteU16(baseOff + 2, (ushort)live[liveIdx].bytes.Length);
                liveIdx++;
            }
            else
            {
                WriteU16(baseOff, 0);
                WriteU16(baseOff + 2, 0);
            }
        }

        WriteU16(OffsetFreeSpaceOffset, (ushort)writeOffset);
        WriteU16(OffsetFreeSpaceSize,
            (ushort)(writeOffset - (HeaderSize + SlotCount * SlotSize)));
        // DeletedSlots unchanged — tombstones persist.
    }

    /// <summary>True if a row of `rowLength` bytes (plus its slot entry) can be inserted.</summary>
public bool CanFit(int rowLength) => FreeSpaceSize >= SlotSize + rowLength;

/// <summary>
/// Update an existing row in place. If the new row is the same size or smaller,
/// it overwrites the old row at its current offset (and the freed bytes become
/// garbage to be reclaimed by Compact). If the new row is larger but fits in
/// the page's free space, it's written at the top of free space and the old
/// bytes become garbage. Throws if the row doesn't fit at all.
/// </summary>
public void UpdateInPlace(ushort slotId, ReadOnlySpan<byte> newRowData)
{
    if (slotId >= SlotCount)
        throw new ArgumentOutOfRangeException(nameof(slotId));
    switch (newRowData.Length)
    {
        case 0:
            throw new ArgumentException("Row data must be non-empty.", nameof(newRowData));
        case > ushort.MaxValue:
            throw new ArgumentException($"Row too large: {newRowData.Length}.");
    }

    var (oldOffset, oldLength) = ReadSlot(slotId);
    if (oldLength == 0)
        throw new InvalidOperationException($"Slot {slotId} is deleted; cannot update.");

    // Same size or smaller: overwrite in place.
    if (newRowData.Length <= oldLength)
    {
        newRowData.CopyTo(_data.AsSpan(oldOffset, newRowData.Length));
        WriteU16(HeaderSize + slotId * SlotSize + 2, (ushort)newRowData.Length);
        return;
    }

    // Bigger: write at the top of free space.
    var freeOffset = ReadU16(OffsetFreeSpaceOffset);
    var freeSize = ReadU16(OffsetFreeSpaceSize);
    var slotEnd = HeaderSize + SlotCount * SlotSize;
    var newStart = freeOffset - newRowData.Length;
    if (newStart < slotEnd)
        throw new InvalidOperationException(
            $"Row of {newRowData.Length} bytes does not fit in page {PageId}.");

    newRowData.CopyTo(_data.AsSpan(newStart, newRowData.Length));
    WriteU16(HeaderSize + slotId * SlotSize, (ushort)newStart);
    WriteU16(HeaderSize + slotId * SlotSize + 2, (ushort)newRowData.Length);
    WriteU16(OffsetFreeSpaceOffset, (ushort)newStart);
    WriteU16(OffsetFreeSpaceSize, (ushort)(freeSize - newRowData.Length));
}

    // ---------- Helpers ----------

    private bool IsEmpty()
    {
        // A freshly zeroed page has slotCount = 0 and freeSpaceOffset = 0,
        // which is invalid (offset must be >= header+slots). Treat that as empty.
        var freeOffset = ReadU16(OffsetFreeSpaceOffset);
        return freeOffset == 0;
    }

    private void Initialize()
    {
        Array.Clear(_data);
        WriteU16(OffsetSlotCount, 0);
        WriteU16(OffsetFreeSpaceOffset, Pager.PageSize);
        WriteU16(OffsetFreeSpaceSize, Pager.PageSize - HeaderSize);
        WriteU16(OffsetDeletedSlots, 0);
    }

    private void ValidateHeader()
    {
        var slots = ReadU16(OffsetSlotCount);
        var freeOffset = ReadU16(OffsetFreeSpaceOffset);
        var freeSize = ReadU16(OffsetFreeSpaceSize);

        var slotEnd = HeaderSize + slots * SlotSize;

        if (freeOffset > Pager.PageSize)
            throw new InvalidOperationException(
                $"Corrupt slotted page: freeOffset {freeOffset} > {Pager.PageSize}.");
        if (freeOffset < slotEnd)
            throw new InvalidOperationException(
                $"Corrupt slotted page: freeOffset {freeOffset} < slot end {slotEnd}.");
        if (freeSize != freeOffset - slotEnd)
            throw new InvalidOperationException(
                $"Corrupt slotted page: freeSize {freeSize} != freeOffset {freeOffset} - slotEnd {slotEnd}.");
    }

    private (ushort offset, ushort length) ReadSlot(ushort slotId)
    {
        var baseOffset = HeaderSize + slotId * SlotSize;
        return (ReadU16(baseOffset), ReadU16(baseOffset + 2));
    }

    private ushort ReadU16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(offset));
    private void WriteU16(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(_data.AsSpan(offset), value);

    // These two helpers are awkward. Let me simplify Compact below.
    private static bool IsSlotDeletedOriginal(
        ushort i, (ushort offset, ushort length)[] entries, List<(ushort slot, byte[] bytes)> live)
        => !live.Exists(t => t.slot == i);

    private static (ushort offset, ushort length) FindSlotEntry(
        ushort i, List<(ushort slot, byte[] bytes)> live, (ushort offset, ushort length)[] entries)
    {
        for (var j = 0; j < live.Count; j++)
            if (live[j].slot == i)
                return entries[j];
        throw new InvalidOperationException($"BUG: slot {i} live but no entry");
    }
}