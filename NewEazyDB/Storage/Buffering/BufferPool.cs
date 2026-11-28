using System.Collections.Concurrent;

﻿namespace NewEazyDB.Storage.Buffering;

using NewEazyDB.Storage.Files;

public sealed class BufferPool : IDisposable
{
    private readonly int _pinTimeoutMs;
    private readonly Pager _pager;
    private readonly Frame[] _frames;
    private readonly ConcurrentDictionary<int, int> _pageTable;
    private readonly object _clockLock = new();
    private readonly Lock _allocLock = new();

    private int _clockHand;
    private int _nextPageId;
    private bool _disposed;

    public BufferPool(Pager pager, int poolSize = 64, int pinTimeoutMs = 5_000)
    {
        ArgumentNullException.ThrowIfNull(pager);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(poolSize);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pinTimeoutMs);

        _pager = pager;
        _frames = new Frame[poolSize];
        for (var i = 0; i < poolSize; i++) _frames[i] = new Frame();
        _pageTable = new ConcurrentDictionary<int, int>();
        _nextPageId = pager.PageCount;
        _pinTimeoutMs = pinTimeoutMs;
    }

    public int PoolSize => _frames.Length;
    public int PinnedCount { get
    {
        return _frames.Count(f => f.IsPinned);
    } }
    public int DirtyCount { get
    {
        return _frames.Count(f => f.IsDirty);
    } }

    public Page FetchPageRead(int pageId)
        => new Page(AcquireFrame(pageId, LockMode.Read), LockMode.Read);

    public Page FetchPageWrite(int pageId)
        => new Page(AcquireFrame(pageId, LockMode.Write), LockMode.Write);

    public Page NewPage()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        int pageId;
        lock (_allocLock)
        {
            pageId = _nextPageId++;
            _pager.WritePage(pageId, new byte[Pager.PageSize]);
        }

        var frame = AcquireFrameForNew(pageId);
        return new Page(frame, LockMode.Write);
    }

    public void Flush() { ObjectDisposedException.ThrowIf(_disposed, this); FlushCore(); }

    private void FlushCore()
    {
        foreach (var frame in _frames)
        {
            if (frame.PageId < 0 || !Volatile.Read(ref frame.IsDirty)) continue;
            frame.Latch.EnterWriteLock();
            try
            {
                if (frame.PageId < 0 || !frame.IsDirty) continue;
                _pager.WritePage(frame.PageId, frame.Data);
                frame.IsDirty = false;
            }
            finally { frame.Latch.ExitWriteLock(); }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { FlushCore(); }
        finally
        {
            foreach (var f in _frames) f.Latch.Dispose();
            _pager.Dispose();
        }
    }

    // ---------- Internal ----------

    private Frame AcquireFrame(int pageId, LockMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(pageId);

        while (true)
        {
            // Fast path: try the page table.
            if (_pageTable.TryGetValue(pageId, out var idx))
            {
                var frame = _frames[idx];
                EnterLatch(frame, mode);

                // Re-verify under the latch: the frame might have been evicted
                // and reassigned between TryGetValue and EnterLatch.
                if (frame.PageId == pageId)
                {
                    frame.IncrementPin();
                    frame.RefBit = true;
                    return frame;
                }

                frame.ReleaseLatch(mode);
                continue;
            }

            // Slow path: load from disk. Returns null if we lost a race
            // (another thread loaded the same page first).
            var loaded = LoadFromDisk(pageId, mode);
            if (loaded != null) return loaded;
        }
    }

    private Frame? LoadFromDisk(int pageId, LockMode mode)
    {
        if (pageId >= _pager.PageCount)
            throw new ArgumentOutOfRangeException(nameof(pageId),
                $"Page {pageId} does not exist (pager has {_pager.PageCount} pages).");

        var frame = AllocateFrameSlot();
        FlushAndDetach(frame);
        frame.Reset(pageId);
        _pager.ReadPage(pageId, frame.Data);

        if (!_pageTable.TryAdd(pageId, Array.IndexOf(_frames, frame)))
        {
            // Lost the race. Free our frame; caller will retry the fast path.
            lock (_clockLock) { frame.MarkFree(); }
            return null;
        }

        EnterLatch(frame, mode);
        frame.IncrementPin();
        frame.RefBit = true;
        return frame;
    }

    private Frame AcquireFrameForNew(int pageId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var frame = AllocateFrameSlot();
        FlushAndDetach(frame);
        frame.Reset(pageId);
        _pageTable[pageId] = Array.IndexOf(_frames, frame);
        frame.Latch.EnterWriteLock();
        frame.IncrementPin();
        frame.RefBit = true;
        return frame;
    }

    private void FlushAndDetach(Frame frame)
    {
        if (frame.PageId < 0) return;

        int detachedPageId;
        frame.Latch.EnterWriteLock();
        try
        {
            detachedPageId = frame.PageId;
            if (frame.IsDirty)
            {
                _pager.WritePage(detachedPageId, frame.Data);
                frame.IsDirty = false;
            }
        }
        finally { frame.Latch.ExitWriteLock(); }

        _pageTable.TryRemove(detachedPageId, out _);
    }

    private Frame AllocateFrameSlot()
    {
        lock (_clockLock)
        {
            foreach (var f in _frames)
                if (f.IsFree) return f;

            var scanned = 0;
            while (scanned < _frames.Length * 2)
            {
                var frame = _frames[_clockHand];
                _clockHand = (_clockHand + 1) % _frames.Length;

                if (frame.IsFree) return frame;

                if (frame.IsPinned)
                {
                    scanned++;
                    if (scanned >= _frames.Length * 2)
                        throw new InvalidOperationException(
                            "All frames pinned; cannot evict. Did you forget to dispose a Page?");
                    Monitor.Wait(_clockLock, 1);
                    continue;
                }

                if (!frame.RefBit) return frame;
                frame.RefBit = false;
            }

            throw new InvalidOperationException("No evictable frame found.");
        }
    }

    private void EnterLatch(Frame frame, LockMode mode)
    {
        if (mode == LockMode.Write)
        {
            if (!frame.Latch.TryEnterWriteLock(_pinTimeoutMs))
                throw new TimeoutException($"Timed out acquiring write latch on page {frame.PageId}.");
        }
        else
        {
            if (!frame.Latch.TryEnterReadLock(_pinTimeoutMs))
                throw new TimeoutException($"Timed out acquiring read latch on page {frame.PageId}.");
        }
    }
}