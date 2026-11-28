namespace NewEazyDB.Storage.Buffering;

/// <summary>
/// Caller-facing handle to a page pinned in the buffer pool.
/// Must be disposed to release the latch and pin. Forgetting to dispose
/// will eventually starve the pool — tests enforce this with a timeout.
/// </summary>
public sealed class Page : IDisposable
{
    private readonly Frame _frame;
    private readonly LockMode _mode;
    private bool _disposed;

    internal Page(Frame frame, LockMode mode)
    {
        _frame = frame;
        _mode = mode;
    }

    public int PageId => _frame.PageId;

    /// <summary>Live view of the cached frame's bytes. Do not retain past Dispose.</summary>
    public byte[] Data => _frame.Data;

    /// <summary>True if this handle was opened for writing (marks the page dirty on dispose).</summary>
    public bool IsWriter => _mode == LockMode.Write;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_mode == LockMode.Write)
            _frame.IsDirty = true;

        _frame.ReleaseLatch(_mode);
        _frame.DecrementPin();
    }
}

public enum LockMode { Read, Write }