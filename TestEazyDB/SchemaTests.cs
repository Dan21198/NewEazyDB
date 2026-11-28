namespace TestEazyDB;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

public sealed class SchemaTests
{
    // ---------- Schema construction ----------

    [Test]
    public void Schema_RequiresAtLeastOneColumn()
    {
        Assert.Throws<ArgumentException>(() =>
        {
            var schema = new Schema(Array.Empty<ColumnDef>());
        });
    }

    [Test]
    public void Schema_RejectsDuplicateColumnNames()
    {
        var cols = new[]
        {
            new ColumnDef("id", SqlType.Int),
            new ColumnDef("ID", SqlType.Int),   // case-insensitive duplicate
        };
        Assert.Throws<ArgumentException>(() =>
        {
            var schema = new Schema(cols);
        });
    }

    [Test]
    public void Schema_RejectsEmptyColumnName()
    {
        Assert.Throws<ArgumentException>(() =>
        {
            var schema = new Schema([new ColumnDef("", SqlType.Int)]);
        });
    }

    [Test]
    public void Schema_ColumnLookup_IsCaseInsensitive()
    {
        var schema = new Schema([
            new ColumnDef("id", SqlType.Int),
            new ColumnDef("name", SqlType.String)
        ]);

        Assert.That(schema.IndexOf("ID"), Is.EqualTo(0));
        Assert.That(schema.IndexOf("Name"), Is.EqualTo(1));
        Assert.That(schema.IndexOf("missing"), Is.EqualTo(-1));
        Assert.That(schema.GetColumn("name").Type, Is.EqualTo(SqlType.String));
    }

    // ---------- Round-trip: all types ----------

    [Test]
    public void RoundTrip_Int()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        var row = new Row([42]);
        var bytes = schema.Encode(row);
        var back = schema.Decode(bytes);

        Assert.That(bytes.Length, Is.EqualTo(4));
        Assert.That(back[0], Is.EqualTo(42));
    }

    [Test]
    public void RoundTrip_Int_MinMax()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        foreach (var v in new[] { int.MinValue, -1, 0, 1, int.MaxValue })
        {
            var bytes = schema.Encode(new Row([v]));
            Assert.That(schema.Decode(bytes)[0], Is.EqualTo(v), $"Failed for {v}");
        }
    }

    [Test]
    public void RoundTrip_Long()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Long)]);
        var bytes = schema.Encode(new Row([long.MaxValue]));
        Assert.That(bytes.Length, Is.EqualTo(8));
        Assert.That(schema.Decode(bytes)[0], Is.EqualTo(long.MaxValue));
    }

    [Test]
    public void RoundTrip_Long_AcceptsIntLiteral()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Long)]);
        var bytes = schema.Encode(new Row([42]));  // int, not long
        var back = schema.Decode(bytes);
        Assert.That(back[0], Is.EqualTo(42L));
    }

    [Test]
    public void RoundTrip_Bool()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Bool)]);
        foreach (var v in new[] { true, false })
        {
            var bytes = schema.Encode(new Row([v]));
            Assert.That(bytes.Length, Is.EqualTo(1));
            Assert.That(schema.Decode(bytes)[0], Is.EqualTo(v));
        }
    }

    [Test]
    public void RoundTrip_String()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.String)]);
        foreach (var s in new[] { "", "hello", "Příliš žluťoučký kůň 🐎" })
        {
            var bytes = schema.Encode(new Row([s]));
            Assert.That(schema.Decode(bytes)[0], Is.EqualTo(s), $"Failed for '{s}'");
        }
    }

    [Test]
    public void RoundTrip_MixedColumns()
    {
        var schema = new Schema([
            new ColumnDef("id", SqlType.Int),
            new ColumnDef("name", SqlType.String),
            new ColumnDef("score", SqlType.Long),
            new ColumnDef("active", SqlType.Bool)
        ]);
        var row = new Row([1, "alice", 123456789012L, true]);
        var bytes = schema.Encode(row);
        var back = schema.Decode(bytes);

        Assert.That(back[0], Is.EqualTo(1));
        Assert.That(back[1], Is.EqualTo("alice"));
        Assert.That(back[2], Is.EqualTo(123456789012L));
        Assert.That(back[3], Is.True);
    }

    // ---------- Row count mismatch ----------

    [Test]
    public void Encode_WrongValueCount_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        Assert.Throws<ArgumentException>(() => schema.Encode(new Row([1, 2])));
    }

    [Test]
    public void Encode_WrongType_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        Assert.Throws<ArgumentException>(() => schema.Encode(new Row(["hello"])));
    }

    [Test]
    public void Encode_NullValue_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        Assert.Throws<ArgumentException>(() => schema.Encode(new Row([null!])));
    }

    // ---------- Decode error cases ----------

    [Test]
    public void Decode_TooFewBytes_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        Assert.Throws<ArgumentException>(() => schema.Decode(new byte[3]));
    }

    [Test]
    public void Decode_TrailingBytes_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Int)]);
        var row = schema.Encode(new Row([1]));
        var padded = row.Concat(new byte[] { 0xFF }).ToArray();
        Assert.Throws<ArgumentException>(() => schema.Decode(padded));
    }

    [Test]
    public void Decode_StringLengthOverflowsBuffer_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.String)]);
        // Length prefix says 100 bytes but only 3 follow.
        var bad = "d\0abc"u8.ToArray();
        Assert.Throws<ArgumentException>(() => schema.Decode(bad));
    }

    [Test]
    public void Decode_InvalidBoolByte_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.Bool)]);
        Assert.Throws<ArgumentException>(() => schema.Decode([2]));
    }

    // ---------- Long strings ----------

    [Test]
    public void Encode_StringTooLong_Throws()
    {
        var schema = new Schema([new ColumnDef("x", SqlType.String)]);
        // Max is 65535 UTF-8 bytes.
        var s = new string('a', ushort.MaxValue + 1);
        Assert.Throws<ArgumentException>(() => schema.Encode(new Row([s])));
    }

    [Test]
    public void Schema_UnsupportedSqlType_ThrowsAtConstruction()
    {
        var badType = (SqlType)99;
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new Schema([new ColumnDef("x", badType)]));
    }
}