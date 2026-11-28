namespace TestEazyDB;

using NewEazyDB.Sql.Execution;
using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Parsing;
using NewEazyDB.Sql.Rows;
using NewEazyDB.Storage.Buffering;
using NewEazyDB.Storage.Files;

public sealed class ExecutorTests
{
    private string _path = null!;
    private static readonly string[] Expected = ["id", "name"];

    [SetUp]
    public void SetUp() =>
        _path = Path.Combine(Path.GetTempPath(), $"exec_test_{Guid.NewGuid():N}.db");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private (Pager pager, BufferPool pool, Executor exec) Setup()
    {
        var pager = new Pager(_path);
        var pool = new BufferPool(pager, poolSize: 32);
        var catalog = Catalog.Create(pool);
        return (pager, pool, new Executor(catalog));
    }

    private static ResultSet Run(Executor exec, string sql)
        => exec.Execute(Parser.Parse(sql));

    // ---------- CREATE TABLE ----------

    [Test]
    public void CreateTable_Succeeds()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            var result = Run(exec, "CREATE TABLE users (id INT, name STRING)");
            Assert.That(result.Message, Does.Contain("created"));
        }
    }

    [Test]
    public void CreateTable_DuplicateName_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT)");
            Assert.Throws<SqlExecutionException>(() => Run(exec, "CREATE TABLE users (x INT)"));
        }
    }

    // ---------- INSERT ----------

    [Test]
    public void Insert_RowSucceeds()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING, active BOOL)");
            var result = Run(exec, "INSERT INTO users VALUES (1, 'alice', true)");
            Assert.That(result.Message, Does.Contain("1 row"));
        }
    }

    [Test]
    public void Insert_MissingTable_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Assert.Throws<SqlExecutionException>(() => Run(exec, "INSERT INTO missing VALUES (1)"));
        }
    }

    [Test]
    public void Insert_WrongColumnCount_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING)");
            Assert.Throws<SqlExecutionException>(() => Run(exec, "INSERT INTO users VALUES (1)"));
            Assert.Throws<SqlExecutionException>(() => Run(exec, "INSERT INTO users VALUES (1, 'a', 3)"));
        }
    }

    [Test]
    public void Insert_WrongType_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT)");
            Assert.Throws<SqlExecutionException>(() => Run(exec, "INSERT INTO users VALUES ('alice')"));
        }
    }

    // ---------- SELECT ----------

    [Test]
    public void Select_EmptyTable_ReturnsZeroRows()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING)");
            var result = Run(exec, "SELECT * FROM users");
            Assert.That(result.Rows, Is.Empty);
            Assert.That(result.ColumnNames, Is.EqualTo(Expected));
        }
    }

    [Test]
    public void Select_Star_ReturnsAllRows()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING)");
            Run(exec, "INSERT INTO users VALUES (1, 'alice')");
            Run(exec, "INSERT INTO users VALUES (2, 'bob')");

            var result = Run(exec, "SELECT * FROM users");
            Assert.That(result.Rows.Count, Is.EqualTo(2));
            Assert.That(result.Rows[0][0], Is.EqualTo(1));
            Assert.That(result.Rows[0][1], Is.EqualTo("alice"));
            Assert.That(result.Rows[1][0], Is.EqualTo(2));
            Assert.That(result.Rows[1][1], Is.EqualTo("bob"));
        }
    }

    [Test]
    public void Select_SpecificColumns_Projects()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING, active BOOL)");
            Run(exec, "INSERT INTO users VALUES (1, 'alice', true)");

            var result = Run(exec, "SELECT id, name FROM users");
            Assert.That(result.ColumnNames, Is.EqualTo(new[] { "id", "name" }));
            Assert.That(result.Rows[0].Count, Is.EqualTo(2));
        }
    }

    [Test]
    public void Select_UnknownColumn_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT)");
            Assert.Throws<SqlExecutionException>(() => Run(exec, "SELECT missing FROM users"));
        }
    }

    // ---------- WHERE ----------

    [Test]
    public void Select_WhereIntEq_FiltersCorrectly()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING)");
            Run(exec, "INSERT INTO users VALUES (1, 'alice')");
            Run(exec, "INSERT INTO users VALUES (2, 'bob')");
            Run(exec, "INSERT INTO users VALUES (3, 'carol')");

            var result = Run(exec, "SELECT * FROM users WHERE id = 2");
            Assert.That(result.Rows.Count, Is.EqualTo(1));
            Assert.That(result.Rows[0][1], Is.EqualTo("bob"));
        }
    }

    [Test]
    public void Select_WhereStringEq_FiltersCorrectly()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, name STRING)");
            Run(exec, "INSERT INTO users VALUES (1, 'alice')");
            Run(exec, "INSERT INTO users VALUES (2, 'bob')");

            var result = Run(exec, "SELECT * FROM users WHERE name = 'alice'");
            Assert.That(result.Rows.Count, Is.EqualTo(1));
            Assert.That(result.Rows[0][0], Is.EqualTo(1));
        }
    }

    [Test]
    public void Select_WhereLt_FiltersCorrectly()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE nums (n INT)");
            for (var i = 1; i <= 5; i++) Run(exec, $"INSERT INTO nums VALUES ({i})");

            var result = Run(exec, "SELECT * FROM nums WHERE n < 3");
            Assert.That(result.Rows.Count, Is.EqualTo(2));
            Assert.That(result.Rows.Select(r => r[0]).ToArray(), Is.EqualTo(new object[] { 1, 2 }));
        }
    }

    [Test]
    public void Select_WhereBoolEq_FiltersCorrectly()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT, active BOOL)");
            Run(exec, "INSERT INTO users VALUES (1, true)");
            Run(exec, "INSERT INTO users VALUES (2, false)");
            Run(exec, "INSERT INTO users VALUES (3, true)");

            var result = Run(exec, "SELECT * FROM users WHERE active = true");
            Assert.That(result.Rows.Count, Is.EqualTo(2));
        }
    }

    [Test]
    public void Select_WhereUnknownColumn_Throws()
    {
        var (pager, pool, exec) = Setup();
        using (pager) using (pool)
        {
            Run(exec, "CREATE TABLE users (id INT)");
            Assert.Throws<SqlExecutionException>(() => Run(exec, "SELECT * FROM users WHERE missing = 1"));
        }
    }

    // ---------- Persistence ----------

    [Test]
    public void FullWorkflow_SurvivesReopen()
    {
        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 32))
        {
            var catalog = Catalog.Create(pool);
            var exec = new Executor(catalog);
            Run(exec, "CREATE TABLE users (id INT, name STRING, active BOOL)");
            Run(exec, "INSERT INTO users VALUES (1, 'alice', true)");
            Run(exec, "INSERT INTO users VALUES (2, 'bob', false)");
        }

        using (var pager = new Pager(_path))
        using (var pool = new BufferPool(pager, poolSize: 32))
        {
            var catalog = Catalog.Open(pool);
            var exec = new Executor(catalog);
            var result = Run(exec, "SELECT * FROM users WHERE active = true");

            Assert.That(result.Rows.Count, Is.EqualTo(1));
            Assert.That(result.Rows[0][1], Is.EqualTo("alice"));
        }
    }
}