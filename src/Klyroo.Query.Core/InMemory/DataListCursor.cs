using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Klyroo.Query;

/// <summary>
/// The cursor of the in-memory and IQueryable executors: by default, URL-safe base64 of a JSON array
/// <c>[version, sortSignature, rowKey, sortValue...]</c> describing the boundary row of the page. When a schema registers an
/// <see cref="IDataListCursorCodec"/>, the raw UTF-8 JSON bytes are passed through that codec (for example HMAC signing or encryption).
/// A cursor that does not decode, or that was made for another sort, ends the walk: the executors return an empty page and no next cursor.
/// </summary>
internal static class DataListCursor
{
    private const string Version = "1";
    private const int MaxLength = 4096;

    public static string Encode(string signature, string rowKey, IReadOnlyList<string?> values, IDataListCursorCodec? codec = null)
    {
        var parts = new string?[3 + values.Count];
        parts[0] = Version;
        parts[1] = signature;
        parts[2] = rowKey;
        for (var i = 0; i < values.Count; i++) parts[3 + i] = values[i];
        var bytes = JsonSerializer.SerializeToUtf8Bytes(parts, CursorJsonContext.Default.StringArray);
        return codec is null ? Base64Url.EncodeToString(bytes) : codec.Encode(bytes);
    }

    public static bool TryDecode(
        string cursor,
        string signature,
        int valueCount,
        out string rowKey,
        out string?[] values,
        IDataListCursorCodec? codec = null)
    {
        rowKey = "";
        values = [];
        if (string.IsNullOrEmpty(cursor) || cursor.Length > MaxLength) return false;
        try
        {
            byte[] bytes;
            if (codec is null)
            {
                bytes = Base64Url.DecodeFromChars(cursor);
            }
            else if (!codec.TryDecode(cursor, out bytes) || bytes is null)
            {
                return false;
            }
            var parts = JsonSerializer.Deserialize(bytes, CursorJsonContext.Default.StringArray);
            if (parts is null || parts.Length != 3 + valueCount || parts[0] != Version || parts[1] != signature || parts[2] is null) return false;
            rowKey = parts[2]!;
            values = parts[3..];
            return true;
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException or DecoderFallbackException)
        {
            return false;
        }
    }
}

/// <summary>
/// The JSON metadata of the cursor alone. The cursor does not use <see cref="DataListJsonContext"/>, so that running a request (cursor paging included)
/// never pulls the whole wire model into a NativeAOT image.
/// </summary>
[JsonSerializable(typeof(string[]))]
internal sealed partial class CursorJsonContext : JsonSerializerContext
{
}
