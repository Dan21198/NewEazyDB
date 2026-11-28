namespace NewEazyDB.Storage.Pages;

/// <summary>
/// Physical row identifier: the page the row lives on and the slot index within it.
/// Cheap value type (6 bytes padded to 8). Slot IDs are bounded by the slot array
/// in a page: 2 bytes each, so up to 65535 slots per page.
/// </summary>
public readonly record struct RowId(int PageId, ushort SlotId)
{
    public override string ToString() => $"({PageId}, {SlotId})";
}