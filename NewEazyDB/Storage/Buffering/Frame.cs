namespace NewEazyDB.Storage.Buffering;

using NewEazyDB.Storage.Files;

internal sealed class Frame
{
    public int PageId = -1;          // -1 means this frame is unused
    public byte[] Data = new byte[Pager.PageSize];
    public bool IsDirty;
    public bool RefBit;
    public int PinCount;
    public readonly ReaderWriterLockSlim Latch =
        new(LockRecursionPolicy.NoRecursion);

    public bool IsFree => PageId == -1;
    public bool IsPinned => Volatile.Read(ref PinCount) > 0;

    public void Reset(int pageId)
    {
        PageId = pageId;
        Array.Clear(Data);
        IsDirty = false;
        RefBit = true;
        PinCount = 0;
    }

    public void MarkFree()
    {
        PageId = -1;
        IsDirty = false;
        RefBit = false;
        // Do not clear Data — will be zeroed on next Reset.
    }

    public void ReleaseLatch(LockMode mode)
    {
        if (mode == LockMode.Write) Latch.ExitWriteLock();
        else Latch.ExitReadLock();
    }

    public void IncrementPin() => Interlocked.Increment(ref PinCount);
    public void DecrementPin() => Interlocked.Decrement(ref PinCount);
}