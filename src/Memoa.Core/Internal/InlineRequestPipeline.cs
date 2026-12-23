using Microsoft.Extensions.Logging;

namespace Memoa.Internal;

/// <summary>Await delivery to each sink within the HTTP request lifetime.</summary>
internal sealed class InlineRequestPipeline : IRequestPipeline
{
    private readonly SinkWriter _writer;

    public InlineRequestPipeline(IEnumerable<IRequestSink> sinks, ILogger<InlineRequestPipeline> logger)
    {
        _writer = new SinkWriter(sinks, logger);
    }

    public ValueTask SubmitAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        return _writer.WriteAsync(request, cancellationToken);
    }
}
