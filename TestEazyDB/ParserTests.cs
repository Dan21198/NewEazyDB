namespace TestEazyDB;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Parsing;

public sealed class ParserTests
{
    private static Statement Parse(string sql) => Parser.Parse(sql);

    // ---------- CREATE TABLE ----------

    [Test]
    public void CreateTable_Minimal()
    {
        var stmt = Parse("CREATE TABLE users (id INT)") as CreateTableStatement;
        Assert.That(stmt, Is.Not.Null);
        Assert.That(stmt!.TableName, Is.EqualTo("users"));
        Assert.That(stmt.Columns.Count, Is.EqualTo(1));
        Assert.That(stmt.Columns[0].Name, Is.EqualTo("id"));
        Assert.That(stmt.Columns[0].Type, Is.EqualTo(SqlType.Int));
    }

    [Test]
    public void CreateTable_MultipleColumns()
    {
        var stmt = Parse("CREATE TABLE t (a INT, b STRING, c BOOL, d LONG)") as CreateTableStatement;
        Assert.That(stmt!.Columns.Count, Is.EqualTo(4));
        Assert.That(stmt.Columns[0].Type, Is.EqualTo(SqlType.Int));
        Assert.That(stmt.Columns[1].Type, Is.EqualTo(SqlType.String));
        Assert.That(stmt.Columns[2].Type, Is.EqualTo(SqlType.Bool));
        Assert.That(stmt.Columns[3].Type, Is.EqualTo(SqlType.Long));
    }

    [Test]
    public void CreateTable_TrailingSemicolon_Allowed()
    {
        var stmt = Parse("CREATE TABLE t (x INT);") as CreateTableStatement;
        Assert.That(stmt, Is.Not.Null);
    }

    [Test]
    public void CreateTable_MissingParen_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("CREATE TABLE t x INT"));
    }

    [Test]
    public void CreateTable_UnknownType_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("CREATE TABLE t (x DOUBLE)"));
    }

    // ---------- INSERT ----------

    [Test]
    public void Insert_ParsesLiterals()
    {
        var stmt = Parse("INSERT INTO users VALUES (1, 'alice', true)") as InsertStatement;
        Assert.That(stmt, Is.Not.Null);
        Assert.That(stmt!.TableName, Is.EqualTo("users"));
        Assert.That(stmt.Values.Count, Is.EqualTo(3));
        Assert.That(stmt.Values[0].Value, Is.EqualTo(1));
        Assert.That(stmt.Values[1].Value, Is.EqualTo("alice"));
        Assert.That(stmt.Values[2].Value, Is.EqualTo(true));
    }

    [Test]
    public void Insert_LargeInteger_BecomesLong()
    {
        var stmt = Parse("INSERT INTO t VALUES (9999999999)") as InsertStatement;
        Assert.That(stmt!.Values[0].Value, Is.TypeOf<long>());
        Assert.That(stmt.Values[0].Value, Is.EqualTo(9999999999L));
    }

    [Test]
    public void Insert_SmallInteger_StaysInt()
    {
        var stmt = Parse("INSERT INTO t VALUES (42)") as InsertStatement;
        Assert.That(stmt!.Values[0].Value, Is.TypeOf<int>());
    }

    [Test]
    public void Insert_IntegerOverflow_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("INSERT INTO t VALUES (99999999999999999999)"));
    }

    [Test]
    public void Insert_EmptyValues_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("INSERT INTO t VALUES ()"));
    }

    // ---------- SELECT ----------

    [Test]
    public void Select_Star()
    {
        var stmt = Parse("SELECT * FROM users") as SelectStatement;
        Assert.That(stmt!.Columns, Is.Empty);   // empty = *
        Assert.That(stmt.TableName, Is.EqualTo("users"));
        Assert.That(stmt.Where, Is.Null);
    }

    [Test]
    public void Select_SpecificColumns()
    {
        var stmt = Parse("SELECT id, name FROM users") as SelectStatement;
        Assert.That(stmt!.Columns, Is.EqualTo(new[] { "id", "name" }));
    }

    [Test]
    public void Select_WithWhere_Eq()
    {
        var stmt = Parse("SELECT * FROM users WHERE id = 1") as SelectStatement;
        Assert.That(stmt!.Where, Is.InstanceOf<BinaryExpr>());
        var expr = (BinaryExpr)stmt.Where!;
        Assert.That(expr.Left, Is.InstanceOf<ColumnRef>());
        Assert.That(((ColumnRef)expr.Left).Name, Is.EqualTo("id"));
        Assert.That(expr.Op, Is.EqualTo(ComparisonOp.Eq));
        Assert.That(expr.Right, Is.InstanceOf<Literal>());
        Assert.That(((Literal)expr.Right).Value, Is.EqualTo(1));
    }

    [Test]
    public void Select_WithWhere_Lt()
    {
        var stmt = Parse("SELECT * FROM t WHERE a < 5") as SelectStatement;
        var expr = (BinaryExpr)stmt!.Where!;
        Assert.That(expr.Op, Is.EqualTo(ComparisonOp.Lt));
    }

    [Test]
    public void Select_WithWhere_StringLiteral()
    {
        var stmt = Parse("SELECT * FROM t WHERE name = 'bob'") as SelectStatement;
        var expr = (BinaryExpr)stmt!.Where!;
        Assert.That(((Literal)expr.Right).Value, Is.EqualTo("bob"));
    }

    [Test]
    public void Select_WithWhere_BoolLiteral()
    {
        var stmt = Parse("SELECT * FROM t WHERE active = true") as SelectStatement;
        var expr = (BinaryExpr)stmt!.Where!;
        Assert.That(((Literal)expr.Right).Value, Is.EqualTo(true));
    }

    // ---------- Errors ----------

    [Test]
    public void EmptyStatement_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse(""));
        Assert.Throws<SqlParseException>(() => Parse("   "));
    }

    [Test]
    public void GarbageInput_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("UPDATE users"));
    }

    [Test]
    public void MissingFrom_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("SELECT * users"));
    }

    [Test]
    public void TrailingGarbage_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("SELECT * FROM users extra"));
    }

    [Test]
    public void WhereAfterFrom_ButNoOperand_Throws()
    {
        Assert.Throws<SqlParseException>(() => Parse("SELECT * FROM users WHERE"));
    }
}