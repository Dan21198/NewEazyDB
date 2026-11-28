using NewEazyDB.Cli;
using NewEazyDB.Sql.Execution;
using NewEazyDB.Sql.Metadata;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;

var dbPath = args.Length > 0 ? args[0] : "neweasydb.db";

using var pager = new Pager(dbPath);
using var pool = new BufferPool(pager, poolSize: 256);

var catalog = File.Exists(dbPath) && pager.PageCount > 0
    ? Catalog.Open(pool)
    : Catalog.Create(pool);

var executor = new Executor(catalog);
var repl = new Repl(executor, catalog);
repl.Run();

// Flush on exit.
pool.Flush();