using NewEazyDB.Cli;
using NewEazyDB.Sql.Execution;
using NewEazyDB.Sql.Metadata;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;

var dbPath = args.Length > 0 ? args[0] : "neweasydb.db";

// Check file state BEFORE opening it, so we don't confuse "empty file" with
// "file with existing data but no catalog."
var existingFileSize = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0;

using var pager = new Pager(dbPath);
using var pool = new BufferPool(pager, poolSize: 256);

Catalog catalog;
if (existingFileSize == 0)
{
    // Fresh database (either a new file or a zero-byte file).
    catalog = Catalog.Create(pool);
}
else
{
    // Existing file — try to open it. If page 0 isn't a catalog, this throws
    // with a clear message instead of crashing on a null.
    try
    {
        catalog = Catalog.Open(pool);
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine($"Cannot open '{dbPath}': {ex.Message}");
        Console.Error.WriteLine("The file exists but is not a valid NewEazyDB database.");
        return;
    }
}

var executor = new Executor(catalog);
var repl = new Repl(executor, catalog);
repl.Run();

// Flush on exit (belt-and-suspenders: BufferPool.Dispose also flushes).
pool.Flush();