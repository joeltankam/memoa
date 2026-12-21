using System.Diagnostics.Metrics;
using FluentAssertions;
using Memoa.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

namespace Memoa.Tests;

[TestFixture(TestOf = typeof(BackgroundRequestPipeline))]
internal class BackgroundRequestPipelineTests
{
    [Test]
    public async Task SubmitAsync_ShouldDeliverRequestToSink()
    {
        // Arrange
        var delivered = new TaskCompletionSource<RecordedRequest>();
        var sinkMock = new Mock<IRequestSink>(MockBehavior.Strict);
        sinkMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => delivered.SetResult(r))
            .Returns(ValueTask.CompletedTask)
            .Verifiable();

        var options = new MemoaOptions
        {
            Pipeline = new MemoaPipelineOptions
            {
                Mode = PipelineMode.Background,
                ChannelCapacity = 10,
                WorkerCount = 1
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [sinkMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        var request = CreateRecordedRequest();

        // Act
        await sut.StartAsync(CancellationToken.None);
        await sut.SubmitAsync(request, CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await delivered.Task.WaitAsync(cts.Token);

        await sut.StopAsync(CancellationToken.None);

        // Assert
        result.Id.Should().Be(request.Id);
        sinkMock.VerifyAll();
    }

    [Test]
    public async Task StopAsync_ShouldDrainChannel()
    {
        // Arrange
        var count = 0;
        var sinkMock = new Mock<IRequestSink>(MockBehavior.Strict);
        sinkMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) => Interlocked.Increment(ref count))
            .Returns(ValueTask.CompletedTask);

        var options = new MemoaOptions
        {
            Pipeline = new MemoaPipelineOptions
            {
                ChannelCapacity = 100,
                WorkerCount = 1,
                ShutdownTimeout = TimeSpan.FromSeconds(5)
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [sinkMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        // Act
        await sut.StartAsync(CancellationToken.None);
        for (var i = 0; i < 10; i++)
        {
            await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        }

        await sut.StopAsync(CancellationToken.None);

        // Assert
        count.Should().Be(10);
    }

    [Test]
    public async Task SubmitAsync_ShouldNotThrow_WhenChannelIsFullAndModeIsDropWrite()
    {
        // Arrange — tiny channel, no consumers running
        var options = new MemoaOptions
        {
            Pipeline = new MemoaPipelineOptions
            {
                ChannelCapacity = 1,
                FullMode = ChannelFullMode.DropWrite,
                WorkerCount = 1
            }
        };

        var sinkMock = new Mock<IRequestSink>(MockBehavior.Strict);

        using var sut = new BackgroundRequestPipeline(
            [sinkMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        // Do NOT start the pipeline — channel will fill up

        // Act — fill the channel, then try one more
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        var act = async () => await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task Pipeline_ShouldContinueProcessing_WhenSinkThrows()
    {
        // Arrange
        var callCount = 0;
        var sinkMock = new Mock<IRequestSink>(MockBehavior.Strict);
        sinkMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) =>
            {
                var current = Interlocked.Increment(ref callCount);
                if (current == 1)
                {
                    throw new InvalidOperationException("Transient failure");
                }
            })
            .Returns(ValueTask.CompletedTask);

        var secondDelivered = new TaskCompletionSource();
        sinkMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) =>
            {
                var current = Interlocked.Increment(ref callCount);
                if (current == 1)
                {
                    throw new InvalidOperationException("Transient failure");
                }

                secondDelivered.TrySetResult();
            })
            .Returns(ValueTask.CompletedTask);

        var options = new MemoaOptions
        {
            Pipeline = new MemoaPipelineOptions
            {
                ChannelCapacity = 10,
                WorkerCount = 1
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [sinkMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        // Act
        await sut.StartAsync(CancellationToken.None);
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await secondDelivered.Task.WaitAsync(cts.Token);

        await sut.StopAsync(CancellationToken.None);

        // Assert — both requests were processed
        callCount.Should().BeGreaterThanOrEqualTo(2);
    }

    [TestCase(ChannelFullMode.DropWrite, true, "full")]
    [TestCase(ChannelFullMode.DropOldest, false, "full")]
    [TestCase(ChannelFullMode.Wait, true, "timeout")]
    [NonParallelizable]
    public async Task SaturatedQueue_ReportsLossAndDrainsOnlyTheRetainedItem(
        ChannelFullMode mode, bool retainsFirst, string expectedReason)
    {
        long dropped = 0;
        var depth = 0;
        string? reason = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument == MemoaDiagnostics.RequestsDropped || instrument == MemoaDiagnostics.ChannelQueueSize)
            {
                meter.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>((_, delta, _, _) => Interlocked.Add(ref depth, delta));
        listener.SetMeasurementEventCallback<long>((_, delta, tags, _) =>
        {
            Interlocked.Add(ref dropped, delta);
            foreach (var tag in tags)
            {
                if (tag.Key == "memoa.drop.reason") reason = tag.Value as string;
            }
        });
        listener.Start();

        var delivered = new List<Guid>();
        var sink = new Mock<IRequestSink>();
        sink.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((request, _) => delivered.Add(request.Id))
            .Returns(ValueTask.CompletedTask);
        var options = new MemoaOptions
        {
            Pipeline = new() { ChannelCapacity = 1, FullMode = mode, EnqueueTimeout = TimeSpan.FromMilliseconds(20) }
        };
        using var pipeline = new BackgroundRequestPipeline([sink.Object], Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        var first = CreateRecordedRequest();
        var second = CreateRecordedRequest();
        await pipeline.SubmitAsync(first, CancellationToken.None);
        await pipeline.SubmitAsync(second, CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        depth.Should().Be(1);
        dropped.Should().Be(1);
        reason.Should().Be(expectedReason);

        await pipeline.StartAsync(CancellationToken.None);
        await pipeline.StopAsync(CancellationToken.None);
        delivered.Should().Equal(retainsFirst ? first.Id : second.Id);
        depth.Should().Be(0);
    }

    [Test]
    public async Task WaitMode_PropagatesCallerCancellationWhileQueueIsFull()
    {
        var options = new MemoaOptions
        {
            Pipeline = new() { ChannelCapacity = 1, FullMode = ChannelFullMode.Wait, EnqueueTimeout = TimeSpan.FromMinutes(1) }
        };
        using var pipeline = new BackgroundRequestPipeline([], Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);
        await pipeline.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var pending = pipeline.SubmitAsync(CreateRecordedRequest(), cancellation.Token).AsTask();
        pending.IsCompleted.Should().BeFalse();
        await cancellation.CancelAsync();
        Func<Task> wait = () => pending.WaitAsync(TimeSpan.FromSeconds(5));
        await wait.Should().ThrowAsync<OperationCanceledException>();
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
