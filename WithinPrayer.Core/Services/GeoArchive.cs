using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace WithinPrayer.Core.Services;

/// <summary>Verify the downloaded gzip bytes before decoding; bound decoded size to the manifest.</summary>
public static class GeoArchive {
    public static async Task<string> DecodeAsync(byte[] bytes, string sha256, long compressedBytes, long uncompressedBytes, CancellationToken token = default) {
        if (compressedBytes != bytes.Length || sha256 != Convert.ToHexStringLower(SHA256.HashData(bytes)))
            throw new InvalidDataException("Country chunk verification failed.");
        if (uncompressedBytes is <= 0 or > 20_000_000) throw new InvalidDataException("Invalid country chunk size.");
        using var input = new MemoryStream(bytes);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await gzip.ReadAsync(buffer, token).ConfigureAwait(false)) > 0) {
            if (decoded.Length + count > uncompressedBytes) throw new InvalidDataException("Country chunk is too large.");
            decoded.Write(buffer, 0, count);
        }
        if (decoded.Length != uncompressedBytes) throw new InvalidDataException("Country chunk size mismatch.");
        return new UTF8Encoding(false, true).GetString(decoded.ToArray());
    }
}
