using FluentAssertions;
using Cassy.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

namespace Cassy.Tests;

[TestFixture(TestOf = typeof(InlineRequestPipeline))]
internal class InlineRequestPipelineTests
{
    [Test]
    public async Task SubmitAsync_WritesInRegistrationOrder()
    {
        var request = CreateRecordedRequest();
        var calls = new List<string>();
        var first = new Mock<IRequestWriter>();
        var second = new Mock<IRequestWriter>();
        first.Setup(s => s.WriteAsync(request, CancellationToken.None))
            .Callback(() => calls.Add("first")).Returns(ValueTask.CompletedTask);
        second.Setup(s => s.WriteAsync(request, CancellationToken.None))
            .Callback(() => calls.Add("second")).Returns(ValueTask.CompletedTask);

        await CreatePipeline(first.Object, second.Object).SubmitAsync(request, CancellationToken.None);

        calls.Should().Equal("first", "second");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SubmitAsync_ContinuesAfterProviderFailureOrLocalTimeout(bool localTimeout)
    {
        var request = CreateRecordedRequest();
        var failing = new Mock<IRequestWriter>();
        var healthy = new Mock<IRequestWriter>();
        Exception failure = localTimeout ? new OperationCanceledException("Provider timeout") : new IOException("Provider failure");
        failing.Setup(s => s.WriteAsync(request, CancellationToken.None)).ThrowsAsync(failure);
        healthy.Setup(s => s.WriteAsync(request, CancellationToken.None)).Returns(ValueTask.CompletedTask);

        await CreatePipeline(failing.Object, healthy.Object).SubmitAsync(request, CancellationToken.None);

        failing.Verify(s => s.WriteAsync(request, CancellationToken.None), Times.Once);
        healthy.Verify(s => s.WriteAsync(request, CancellationToken.None), Times.Once);
    }

    [Test]
    public async Task SubmitAsync_PropagatesCallerCancellationBeforeLaterProviders()
    {
        using var cancellation = new CancellationTokenSource();
        var request = CreateRecordedRequest();
        var first = new Mock<IRequestWriter>();
        var second = new Mock<IRequestWriter>();
        first.Setup(s => s.WriteAsync(request, cancellation.Token))
            .Returns(async () => await cancellation.CancelAsync());

        var pipeline = CreatePipeline(first.Object, second.Object);
        Func<Task> submit = () => pipeline.SubmitAsync(request, cancellation.Token).AsTask();
        await submit.Should().ThrowAsync<OperationCanceledException>();
        second.VerifyNoOtherCalls();
    }

    [Test]
    public async Task SubmitAsync_HandlesNoProviders()
    {
        await CreatePipeline().SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
    }

    private static InlineRequestPipeline CreatePipeline(params IRequestWriter[] writers)
    {
        return new InlineRequestPipeline(writers, NullLogger<InlineRequestPipeline>.Instance);
    }

    private static RecordedRequest CreateRecordedRequest()
    {
        return new RecordedRequest
        {
            Id = Guid.NewGuid(),
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Method = "GET",
            Scheme = "https",
            Host = "localhost",
            Path = "/api/test",
            Protocol = "HTTP/1.1"
        };
    }
}
