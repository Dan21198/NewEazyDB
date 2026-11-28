using System.Buffers.Binary;

namespace NewEazyDB.Sql.Rows.Codecs;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

internal sealed class LongCodec : IColumnCodec
{
    public SqlType Type => SqlType.Long;

    public int EncodedSize(object value) => 8;

    public int Encode(byte[] buffer, int offset, object value, int columnIdx)
    {
        var v = value switch
        {
            long l => l,
            int i => i,   // implicit widening — SQL allows int literals for BIGINT
            _ => throw new ArgumentException(
                $"Column {columnIdx}: expected long, got {value?.GetType().Name ?? "null"}."),
        };
        BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(offset), v);
        return offset + 8;
    }

    public int Decode(ReadOnlySpan<byte> bytes, int offset, int columnIdx, out object value)
    {
        EnsureAvailable(bytes, offset, 8, columnIdx);
        value = BinaryPrimitives.ReadInt64LittleEndian(bytes[offset..]);
        return offset + 8;
    }

    private static void EnsureAvailable(ReadOnlySpan<byte> bytes, int offset, int needed, int columnIdx)
    {
        if (offset < 0 || offset + needed > bytes.Length)
            throw new ArgumentException(
                $"Column {columnIdx}: need {needed} bytes at offset {offset}, have {bytes.Length - offset}.");
    }
}