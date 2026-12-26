using Microsoft.Extensions.Logging;

namespace Cassy.Internal;

/// <summary>Await delivery to each writer within the HTTP request lifetime.</summary>
internal sealed class InlineRequestPipeline : IRequestPipeline
{
    private readonly RequestDispatcher _dispatcher;

    public InlineRequestPipeline(IEnumerable<IRequestWriter> writers, ILogger<InlineRequestPipeline> logger)
    {
        _dispatcher = new RequestDispatcher(writers, logger);
    }

    public ValueTask SubmitAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        return _dispatcher.WriteAsync(request, cancellationToken);
    }
}
