namespace Klyroo.Query;

/// <summary>
/// Encodes and decodes opaque keyset cursor payloads for a <see cref="DataListSchema{T}"/>.
/// Implement this interface to sign (e.g. HMAC) or encrypt cursors, or to customize cursor wire framing.
/// </summary>
public interface IDataListCursorCodec
{
    /// <summary>Encodes the raw UTF-8 cursor payload bytes into an opaque cursor string.</summary>
    /// <param name="payload">The serialized cursor payload bytes.</param>
    /// <returns>The encoded cursor string.</returns>
    string Encode(ReadOnlySpan<byte> payload);

    /// <summary>
    /// Attempts to decode an opaque cursor string back into the raw UTF-8 payload bytes.
    /// Return <see langword="false"/> if the cursor is malformed, tampered, or fails authentication.
    /// </summary>
    /// <param name="cursor">The encoded cursor string.</param>
    /// <param name="payload">The decoded payload bytes when decoding succeeds.</param>
    /// <returns><see langword="true"/> if decoding succeeded; otherwise <see langword="false"/>.</returns>
    bool TryDecode(string cursor, out byte[] payload);
}
