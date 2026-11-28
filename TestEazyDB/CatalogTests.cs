namespace TestEazyDB;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;
using NewEazyDB.Storage.Pages;
using NewEazyDB.Storage.Tables;

public sealed class CatalogTests
{
    private string _path = null!;
    private static readonly string[] Expected = ["orders", "products", "users"];
    private static readonly string[] ExpectedArray = ["users"];

    [SetUp]
    public void SetUp() =>
        _path = Path.Combine(Path.GetTempPath(), $"cat_test_{Guid.NewGuid():N}.db");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static Schema UserSchema() => new([
        new ColumnDef("id", SqlType.Int),
        new ColumnDef("name", SqlType.String),
        new ColumnDef("active", SqlType.Bool)
    ]);

    // ---------- Create / Open ----------

    [Test]
    public void Create_EmptyCatalog_HasNoTables()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var catalog = Catalog.Create(pool);

        Assert.That(catalog.ListTables(), Is.Empty);
    }

    [Test]
    public void Create_ThenOpen_RoundTrips()
    {
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Create(pool);
            catalog.CreateTable("users", UserSchema());
            pool.Flush();
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Open(pool);
            Assert.That(catalog.ListTables().ToArray(), Is.EqualTo(ExpectedArray));

            var users = catalog.GetTable("users");
            Assert.That(users.Schema.ColumnCount, Is.EqualTo(3));
            Assert.That(users.Schema.GetColumn("name").Type, Is.EqualTo(SqlType.String));
        }
    }

    [Test]
    public void Open_NonCatalogPage_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        pool.NewPage().Dispose();  // page 0 with all zeros — invalid magic

        Assert.Throws<InvalidOperationException>(() => Catalog.Open(pool));
    }

    // ---------- CreateTable ----------

    [Test]
    public void CreateTable_ReturnsWorkingTableHeap()
    {
        RowId rid;
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Create(pool);
            var meta = catalog.CreateTable("users", UserSchema());
            var row = new Row([1, "alice", true]);
            rid = meta.Heap.Insert(meta.Schema.Encode(row));
        }   // pool disposed -> flushes -> pager disposed -> closes

        using (var pager2 = new Pager(_path))
        using (var pool2 = new BufferPool(pager2, poolSize: 16))
        {
            var catalog2 = Catalog.Open(pool2);
            var meta2 = catalog2.GetTable("users");
            var decoded = meta2.Schema.Decode(meta2.Heap.Get(rid));

            Assert.That(decoded[0], Is.EqualTo(1));
            Assert.That(decoded[1], Is.EqualTo("alice"));
            Assert.That(decoded[2], Is.EqualTo(true));
        }
    }

    [Test]
    public void CreateTable_DuplicateName_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var catalog = Catalog.Create(pool);

        catalog.CreateTable("users", UserSchema());
        Assert.Throws<InvalidOperationException>(() => catalog.CreateTable("users", UserSchema()));
        Assert.Throws<InvalidOperationException>(() => catalog.CreateTable("USERS", UserSchema()));
    }

    [Test]
    public void CreateTable_CaseInsensitiveNames()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var catalog = Catalog.Create(pool);

        catalog.CreateTable("Users", UserSchema());
        Assert.That(catalog.TableExists("users"), Is.True);
        Assert.That(catalog.TableExists("USERS"), Is.True);
        Assert.That(catalog.TableExists("Users"), Is.True);
        Assert.That(catalog.GetTable("USERS").Name, Is.EqualTo("Users"));   // preserves original case
    }

    // ---------- GetTable ----------

    [Test]
    public void GetTable_Missing_Throws()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var catalog = Catalog.Create(pool);

        Assert.Throws<InvalidOperationException>(() => catalog.GetTable("missing"));
    }

    // ---------- Multiple tables ----------

    [Test]
    public void MultipleTables_AllPersistAndAreDistinct()
    {
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Create(pool);
            catalog.CreateTable("users", UserSchema());
            catalog.CreateTable("orders", new Schema([
                new ColumnDef("order_id", SqlType.Long),
                new ColumnDef("user_id", SqlType.Int)
            ]));
            catalog.CreateTable("products", new Schema([
                new ColumnDef("sku", SqlType.String)
            ]));
            pool.Flush();
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Open(pool);
            var names = catalog.ListTables().OrderBy(n => n).ToArray();
            Assert.That(names, Is.EqualTo(Expected));

            // Each table's schema survives independently.
            Assert.That(catalog.GetTable("users").Schema.ColumnCount, Is.EqualTo(3));
            Assert.That(catalog.GetTable("orders").Schema.ColumnCount, Is.EqualTo(2));
            Assert.That(catalog.GetTable("products").Schema.ColumnCount, Is.EqualTo(1));
        }
    }

    [Test]
    public void MultipleTables_DataIsIsolated()
    {
        using var pager = new Pager(_path);
        using var pool = new BufferPool(pager, poolSize: 16);
        var catalog = Catalog.Create(pool);

        var users = catalog.CreateTable("users", UserSchema());
        var orders = catalog.CreateTable("orders", new Schema([
            new ColumnDef("id", SqlType.Int)
        ]));

        users.Heap.Insert(users.Schema.Encode(new Row([1, "alice", true])));
        orders.Heap.Insert(orders.Schema.Encode(new Row([99])));

        using var userIter = users.Heap.Scan();
        Assert.That(userIter.MoveNext(), Is.True);
        Assert.That(users.Schema.Decode(userIter.CurrentData)[1], Is.EqualTo("alice"));
        Assert.That(userIter.MoveNext(), Is.False);

        using var orderIter = orders.Heap.Scan();
        Assert.That(orderIter.MoveNext(), Is.True);
        Assert.That(orders.Schema.Decode(orderIter.CurrentData)[0], Is.EqualTo(99));
        Assert.That(orderIter.MoveNext(), Is.False);
    }

    // ---------- Corruption detection ----------

    [Test]
    public void Open_TruncatedCatalogPage_Throws()
    {
        // Create a valid catalog, then corrupt the page by shortening the
        // first table's name length field to an absurd value.
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            var catalog = Catalog.Create(pool);
            catalog.CreateTable("users", UserSchema());
            pool.Flush();
        }

        // Corrupt the page: set the first table entry's nameLen to 0xFFFF.
        using (var pager = new Pager(_path))
        {
            var buf = new byte[Pager.PageSize];
            pager.ReadPage(0, buf);
            buf[16] = 0xFF;
            buf[17] = 0xFF;
            pager.WritePage(0, buf);
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 16))
        {
            Assert.Throws<InvalidOperationException>(() => Catalog.Open(pool));
        }
    }
}