using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Cassy.Internal;

internal static class JsonBodyFilter
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static bool IsJson(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType)) return false;
        var separator = contentType.IndexOf(';');
        var type = contentType.AsSpan(0, separator < 0 ? contentType.Length : separator).Trim();
        return type.EndsWith("/json", StringComparison.OrdinalIgnoreCase) ||
            type.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    // Only copy spans around denied values. Preserve duplicate keys, numeric
    // representations and formatting of all other properties.
    public static (string? Text, bool Redacted) Filter(
        ReadOnlySpan<byte> data, IReadOnlyList<string> denied, int maxBytes)
    {
        try
        {
            var reader = new Utf8JsonReader(data);
            ArrayBufferWriter<byte>? output = null;
            var offset = 0;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName ||
                    !denied.Contains(reader.GetString()!, StringComparer.OrdinalIgnoreCase))
                    continue;

                if (!reader.Read()) return (null, true);
                var start = (int)reader.TokenStartIndex;
                reader.Skip();
                output ??= new ArrayBufferWriter<byte>();
                output.Write(data[offset..start]);
                output.Write("null"u8);
                if (output.WrittenCount > maxBytes) return (null, true);
                offset = (int)reader.BytesConsumed;
            }

            if (output is null) return (StrictUtf8.GetString(data), false);
            if (data.Length - offset > maxBytes - output.WrittenCount) return (null, true);
            output.Write(data[offset..]);
            return (StrictUtf8.GetString(output.WrittenSpan), true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or DecoderFallbackException)
        {
            // Never store the original body or log parser details on failure.
            return (null, true);
        }
    }
}
