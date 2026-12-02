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

    // ---------- UPDATE ----------

[Test]
public void Update_SingleAssignment_NoWhere()
{
    var stmt = Parse("UPDATE users SET name = 'bob'") as UpdateStatement;
    Assert.That(stmt, Is.Not.Null);
    Assert.That(stmt!.TableName, Is.EqualTo("users"));
    Assert.That(stmt.Assignments.Count, Is.EqualTo(1));
    Assert.That(stmt.Assignments[0].ColumnName, Is.EqualTo("name"));
    Assert.That(stmt.Assignments[0].Value.Value, Is.EqualTo("bob"));
    Assert.That(stmt.Where, Is.Null);
}

[Test]
public void Update_MultipleAssignments()
{
    var stmt = Parse("UPDATE users SET name = 'bob', active = false") as UpdateStatement;
    Assert.That(stmt!.Assignments.Count, Is.EqualTo(2));
    Assert.That(stmt.Assignments[0].ColumnName, Is.EqualTo("name"));
    Assert.That(stmt.Assignments[1].ColumnName, Is.EqualTo("active"));
    Assert.That(stmt.Assignments[1].Value.Value, Is.EqualTo(false));
}

[Test]
public void Update_WithWhere()
{
    var stmt = Parse("UPDATE users SET active = true WHERE id = 1") as UpdateStatement;
    Assert.That(stmt!.Where, Is.InstanceOf<BinaryExpr>());
    var expr = (BinaryExpr)stmt.Where!;
    Assert.That(expr.Op, Is.EqualTo(ComparisonOp.Eq));
}

[Test]
public void Update_MultipleAssignments_WithWhere()
{
    var stmt = Parse("UPDATE users SET name = 'bob', active = false WHERE id = 1") as UpdateStatement;
    Assert.That(stmt!.Assignments.Count, Is.EqualTo(2));
    Assert.That(stmt.Where, Is.InstanceOf<BinaryExpr>());
}

[Test]
public void Update_AssignmentToInt()
{
    var stmt = Parse("UPDATE users SET id = 42") as UpdateStatement;
    Assert.That(stmt!.Assignments[0].Value.Value, Is.EqualTo(42));
    Assert.That(stmt.Assignments[0].Value.Value, Is.TypeOf<int>());
}

[Test]
public void Update_MissingSet_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("UPDATE users name = 'bob'"));
}

[Test]
public void Update_MissingValue_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("UPDATE users SET name ="));
}

[Test]
public void Update_MissingColumn_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("UPDATE users SET = 'bob'"));
}

[Test]
public void Update_TrailingComma_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("UPDATE users SET name = 'bob',"));
}

[Test]
public void Update_WithSemicolon_Allowed()
{
    var stmt = Parse("UPDATE users SET name = 'bob';") as UpdateStatement;
    Assert.That(stmt, Is.Not.Null);
}

// ---------- DELETE ----------

[Test]
public void Delete_WithWhere()
{
    var stmt = Parse("DELETE FROM users WHERE id = 1") as DeleteStatement;
    Assert.That(stmt, Is.Not.Null);
    Assert.That(stmt!.TableName, Is.EqualTo("users"));
    Assert.That(stmt.Where, Is.InstanceOf<BinaryExpr>());
}

[Test]
public void Delete_WithWhere_Complex()
{
    var stmt = Parse("DELETE FROM users WHERE name = 'alice'") as DeleteStatement;
    var expr = (BinaryExpr)stmt!.Where!;
    Assert.That(((ColumnRef)expr.Left).Name, Is.EqualTo("name"));
    Assert.That(((Literal)expr.Right).Value, Is.EqualTo("alice"));
}

[Test]
public void Delete_NoWhere()
{
    var stmt = Parse("DELETE FROM users") as DeleteStatement;
    Assert.That(stmt!.TableName, Is.EqualTo("users"));
    Assert.That(stmt.Where, Is.Null);
}

[Test]
public void Delete_MissingFrom_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("DELETE users WHERE id = 1"));
}

[Test]
public void Delete_MissingTable_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("DELETE FROM WHERE id = 1"));
}

[Test]
public void Delete_TrailingGarbage_Throws()
{
    Assert.Throws<SqlParseException>(() => Parse("DELETE FROM users extra"));
}

[Test]
public void Delete_WithSemicolon_Allowed()
{
    var stmt = Parse("DELETE FROM users WHERE id = 1;") as DeleteStatement;
    Assert.That(stmt, Is.Not.Null);
}

// ---------- Lexer additions ----------

[Test]
public void NewKeywords_Recognized()
{
    var tokens = new Lexer("UPDATE DELETE SET").Tokenize();
    Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Update));
    Assert.That(tokens[1].Type, Is.EqualTo(TokenType.Delete));
    Assert.That(tokens[2].Type, Is.EqualTo(TokenType.Set));
}

[Test]
public void NewKeywords_CaseInsensitive()
{
    var tokens = new Lexer("update Delete set").Tokenize();
    Assert.That(tokens[0].Type, Is.EqualTo(TokenType.Update));
    Assert.That(tokens[1].Type, Is.EqualTo(TokenType.Delete));
    Assert.That(tokens[2].Type, Is.EqualTo(TokenType.Set));
}
}