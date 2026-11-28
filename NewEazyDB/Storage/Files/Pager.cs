namespace NewEazyDB.Storage.Files;

using Microsoft.Win32.SafeHandles;

/// <summary>
/// Low-level page I/O. Reads and writes fixed-size pages to a file at
/// page-aligned offsets using positioned I/O (RandomAccess). Holds no
/// shared mutable state, so all methods are safe for concurrent use.
/// </summary>
/// <remarks>
/// Thread safety:
///   * Concurrent calls to ReadPage / WritePage / PageCount are safe.
///   * The caller must not pass the same byte[] buffer to two concurrent calls.
///   * The PageCount check and the subsequent I/O are not a single atomic
///     operation; a concurrent WritePage may extend the file in between.
///     A higher layer (BufferPool) is responsible for any stronger guarantee.
/// </remarks>
public sealed class Pager : IDisposable
{
    public const int PageSize = 4096;

    private readonly SafeFileHandle _handle;
    private bool _disposed;

    public Pager(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        _handle = File.OpenHandle(
            path,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.ReadWrite,
            FileOptions.None);
    }

    /// <summary>Number of full pages currently in the file.</summary>
    public int PageCount
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return (int)(RandomAccess.GetLength(_handle) / PageSize);
        }
    }

    /// <summary>
    /// Read page <paramref name="pageId"/> into <paramref name="buffer"/>.
    /// <paramref name="buffer"/> must be exactly <see cref="PageSize"/> bytes and
    /// must not be concurrently accessed by the caller.
    /// </summary>
    public void ReadPage(int pageId, byte[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length != PageSize)
            throw new ArgumentException($"Buffer must be exactly {PageSize} bytes.", nameof(buffer));
        ArgumentOutOfRangeException.ThrowIfNegative(pageId);

        var offset = (long)pageId * PageSize;
        var length = RandomAccess.GetLength(_handle);
        if (offset + PageSize > length)
            throw new ArgumentOutOfRangeException(nameof(pageId),
                $"Page {pageId} does not exist (file has {(int)(length / PageSize)} pages).");

        var totalRead = 0;
        while (totalRead < PageSize)
        {
            var n = RandomAccess.Read(_handle, buffer.AsSpan(totalRead), offset + totalRead);
            if (n == 0)
                throw new IOException($"Unexpected end of file while reading page {pageId}.");
            totalRead += n;
        }
    }

    /// <summary>
    /// Write <paramref name="buffer"/> to page <paramref name="pageId"/>.
    /// Writing at <c>pageId == PageCount</c> appends a new page; writing beyond
    /// that is rejected. <paramref name="buffer"/> must not be concurrently
    /// accessed by the caller.
    /// </summary>
    public void WritePage(int pageId, byte[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(buffer);
        if (buffer.Length != PageSize)
            throw new ArgumentException($"Buffer must be exactly {PageSize} bytes.", nameof(buffer));
        ArgumentOutOfRangeException.ThrowIfNegative(pageId);

        var offset = (long)pageId * PageSize;
        var length = RandomAccess.GetLength(_handle);
        if (offset > length)
            throw new ArgumentOutOfRangeException(nameof(pageId),
                $"Cannot write page {pageId} (file has {(int)(length / PageSize)} pages); only sequential append is allowed.");

        RandomAccess.Write(_handle, buffer.AsSpan(), offset);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }
}