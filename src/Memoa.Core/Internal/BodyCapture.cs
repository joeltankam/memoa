using System.Buffers;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Memoa.Internal;

/// <summary>Reads bounded request and response data and applies the same recording policy to both.</summary>
internal static class BodyCapture
{
    public static async Task<RecordedBody> ReadRequestAsync(HttpRequest request, long bodyLength, MemoaCaptureOptions options)
    {
        request.EnableBuffering();

        // Content-Length is known. Grow in chunks for large declarations and never
        // read beyond the capture limit just to determine whether truncation occurred.
        var limit = (int)Math.Min(bodyLength, Math.Max(0, options.MaxBodySizeBytes));
        var buffer = new ArrayBufferWriter<byte>();
        var stream = request.Body;
        stream.Position = 0;
        try
        {
            while (buffer.WrittenCount < limit)
            {
                var chunk = Math.Min(81920, limit - buffer.WrittenCount);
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
            stream.Position = 0;
        }

        return BuildBody(buffer.WrittenSpan, bodyLength, bodyLength > buffer.WrittenCount,
            request.ContentType, options, options.MaxBodySizeBytes);
    }

    public static RecordedBody ReadResponse(ResponseCaptureStream stream, string? contentType, MemoaCaptureOptions options)
    {
        var bytes = stream.CapturedBytes;
        return BuildBody(bytes, bytes.Length, stream.Truncated, contentType, options, options.MaxResponseBodySizeBytes);
    }

    private static RecordedBody BuildBody(ReadOnlySpan<byte> data, long length, bool truncated,
        string? contentType, MemoaCaptureOptions options, int maxBytes)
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
