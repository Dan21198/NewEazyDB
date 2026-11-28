using System.Buffers.Binary;
using System.Text;

namespace NewEazyDB.Sql.Rows.Codecs;

using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Rows;

internal sealed class StringCodec : IColumnCodec
{
    public SqlType Type => SqlType.String;

    public int EncodedSize(object value)
    {
        var s = AsString(value);
        return 2 + Encoding.UTF8.GetByteCount(s);
    }

    public int Encode(byte[] buffer, int offset, object value, int columnIdx)
    {
        var s = AsString(value);
        var utf8 = Encoding.UTF8.GetBytes(s);
        if (utf8.Length > ushort.MaxValue)
            throw new ArgumentException(
                $"Column {columnIdx} string is {utf8.Length} bytes; max is {ushort.MaxValue}.");
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), (ushort)utf8.Length);
        utf8.CopyTo(buffer, offset + 2);
        return offset + 2 + utf8.Length;
    }

    public int Decode(ReadOnlySpan<byte> bytes, int offset, int columnIdx, out object value)
    {
        if (offset < 0 || offset + 2 > bytes.Length)
            throw new ArgumentException(
                $"Column {columnIdx}: need 2 bytes at offset {offset}, have {bytes.Length - offset}.");
        var len = BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
        if (offset + 2 + len > bytes.Length)
            throw new ArgumentException(
                $"Column {columnIdx}: need {len} bytes at offset {offset + 2}, have {bytes.Length - offset - 2}.");
        value = len == 0
            ? string.Empty
            : Encoding.UTF8.GetString(bytes.Slice(offset + 2, len));
        return offset + 2 + len;
    }

    private static string AsString(object value) =>
        value as string ?? throw new ArgumentException(
            $"Expected string, got {value?.GetType().Name ?? "null"}.");
}