using NewEazyDB.Cli;
using NewEazyDB.Sql.Execution;
using NewEazyDB.Sql.Metadata;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;

var dbPath = args.Length > 0 ? args[0] : "neweasydb.db";

var existingFileSize = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0;

using var pager = new Pager(dbPath);
using var pool = new BufferPool(pager, poolSize: 256);

Catalog catalog;
if (existingFileSize == 0)
{
    catalog = Catalog.Create(pool);
}
else
{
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

pool.Flush();