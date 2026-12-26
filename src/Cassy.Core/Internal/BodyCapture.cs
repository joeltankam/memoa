using System.Buffers;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Cassy.Internal;

/// <summary>Reads bounded request and response data and applies the same recording policy to both.</summary>
internal static class BodyCapture
{
    public static async Task<RecordedBody?> ReadRequestAsync(HttpRequest request, long? bodyLength, CassyCaptureOptions options)
    {
        request.EnableBuffering();

        // Probe one extra byte only when the declared length cannot tell us about truncation.
        var limit = options.MaxBodySizeBytes;
        var readLimit = bodyLength is long length ? Math.Min(length, limit) : (long)limit + 1;
        var buffer = new ArrayBufferWriter<byte>();
        var stream = request.Body;
        var position = stream.Position;
        try
        {
            stream.Position = 0;
            while (buffer.WrittenCount < readLimit)
            {
                var chunk = (int)Math.Min(81920, readLimit - buffer.WrittenCount);
                var memory = buffer.GetMemory(chunk)[..chunk];
                var read = await stream.ReadAsync(memory, request.HttpContext.RequestAborted).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                buffer.Advance(read);
            }
        }
        finally
        {
            stream.Position = position;
        }

        if (bodyLength is null && buffer.WrittenCount == 0)
        {
            return null;
        }

        var captured = Math.Min(limit, buffer.WrittenCount);
        var observed = bodyLength ?? buffer.WrittenCount;
        return BuildBody(buffer.WrittenSpan[..captured], observed, observed > captured,
            request.ContentType, options, options.MaxBodySizeBytes);
    }

    public static RecordedBody ReadResponse(ResponseCaptureStream stream, string? contentType, CassyCaptureOptions options)
    {
        return BuildBody(stream.CapturedBytes, stream.TotalBytesWritten, stream.Truncated,
            contentType, options, options.MaxResponseBodySizeBytes);
    }

    private static RecordedBody BuildBody(ReadOnlySpan<byte> data, long length, bool truncated,
        string? contentType, CassyCaptureOptions options, int maxBytes)
    {
        string? text = null;
        string? binary = null;
        var redacted = false;

        // Filtering takes precedence even if a custom binary pattern matches JSON.
        if (options.JsonPropertyDenyList.Count > 0 && JsonBodyFilter.IsJson(contentType))
        {
            if (truncated)
            {
                redacted = true;
            }
            else
            {
                (text, redacted) = JsonBodyFilter.Filter(data, options.JsonPropertyDenyList, maxBytes);
            }
        }
        else if (new ContentTypeClassifier(options.BinaryContentTypePatterns).IsBinary(contentType))
        {
            binary = Convert.ToBase64String(data);
        }
        else
        {
            text = Encoding.UTF8.GetString(data);
        }

        return new RecordedBody
        {
            ContentType = contentType,
            Length = length,
            Text = text,
            Base64Bytes = binary,
            Truncated = truncated,
            Redacted = redacted
        };
    }
}
