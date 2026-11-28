using System.Text;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;
using NewEazyDB.Storage.Tables;

using var pager = new Pager("data.db");
using var pool = new BufferPool(pager, poolSize: 64);
var table = pager.PageCount == 0
    ? TableHeap.Create(pool)
    : new TableHeap(pool, headerPageId: 0);

var rid1 = table.Insert(Encoding.UTF8.GetBytes("alice|30"));
var rid2 = table.Insert(Encoding.UTF8.GetBytes("bob|25"));
var rid3 = table.Insert(Encoding.UTF8.GetBytes("Dan: 25"));

Console.WriteLine(Encoding.UTF8.GetString(table.Get(rid1)));  // "alice|30"
Console.WriteLine(Encoding.UTF8.GetString(table.Get(rid2)));  // "bob|25"
Console.WriteLine(Encoding.UTF8.GetString(table.Get(rid3)));  // "Dan: 25"

table.Delete(rid2);

using var iter = table.Scan();
while (iter.MoveNext())
    Console.WriteLine(Encoding.UTF8.GetString(iter.CurrentData));