namespace NewEazyDB.Sql.Rows;

using NewEazyDB.Sql.Metadata;

/// <summary>
/// Encodes and decodes a single column value of one specific <see cref="SqlType"/>.
/// Implementations must be stateless and thread-safe.
/// </summary>
internal interface IColumnCodec
{
    SqlType Type { get; }

    /// <summary>Number of bytes the given value will occupy when encoded.</summary>
    int EncodedSize(object value);

    /// <summary>Write the value at <paramref name="offset"/>. Returns the new offset.</summary>
    int Encode(byte[] buffer, int offset, object value, int columnIdx);

    /// <summary>Read the value at <paramref name="offset"/>. Returns the new offset.</summary>
    int Decode(ReadOnlySpan<byte> bytes, int offset, int columnIdx, out object value);
}