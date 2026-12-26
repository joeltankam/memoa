using System.Diagnostics.Metrics;
using FluentAssertions;
using Cassy.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

namespace Cassy.Tests;

[TestFixture(TestOf = typeof(BackgroundRequestPipeline))]
internal class BackgroundRequestPipelineTests
{
    [Test]
    public async Task ShutdownDeadlineCancelsPendingProviderWrite()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = new Mock<IRequestWriter>();
        writer.Setup(w => w.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(async (RecordedRequest _, CancellationToken token) =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    cancelled.TrySetResult();
                    throw;
                }
            });
        var options = new CassyOptions { Pipeline = new() { ShutdownTimeout = TimeSpan.Zero } };
        using var pipeline = new BackgroundRequestPipeline([writer.Object], Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await pipeline.StartAsync(deadline.Token);
        await pipeline.SubmitAsync(CreateRecordedRequest(), deadline.Token);
        await started.Task.WaitAsync(deadline.Token);
        await pipeline.StopAsync(deadline.Token);
        await cancelled.Task.WaitAsync(deadline.Token);
    }

    [Test]
    public async Task SubmitAsync_ShouldDeliverRequestToProvider()
    {
        var delivered = new TaskCompletionSource<RecordedRequest>();
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => delivered.SetResult(r))
            .Returns(ValueTask.CompletedTask)
            .Verifiable();

        var options = new CassyOptions
        {
            Pipeline = new CassyPipelineOptions
            {
                Mode = PipelineMode.Background,
                ChannelCapacity = 10,
                WorkerCount = 1
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [writerMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        var request = CreateRecordedRequest();

        await sut.StartAsync(CancellationToken.None);
        await sut.SubmitAsync(request, CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await delivered.Task.WaitAsync(cts.Token);

        await sut.StopAsync(CancellationToken.None);

        result.Id.Should().Be(request.Id);
        writerMock.VerifyAll();
    }

    [Test]
    public async Task StopAsync_ShouldDrainChannel()
    {
        var count = 0;
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) => Interlocked.Increment(ref count))
            .Returns(ValueTask.CompletedTask);

        var options = new CassyOptions
        {
            Pipeline = new CassyPipelineOptions
            {
                ChannelCapacity = 100,
                WorkerCount = 1,
                ShutdownTimeout = TimeSpan.FromSeconds(5)
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [writerMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        await sut.StartAsync(CancellationToken.None);
        for (var i = 0; i < 10; i++)
        {
            await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        }

        await sut.StopAsync(CancellationToken.None);

        count.Should().Be(10);
    }

    [Test]
    public async Task SubmitAsync_ShouldNotThrow_WhenChannelIsFullAndModeIsDropWrite()
    {
        var options = new CassyOptions
        {
            Pipeline = new CassyPipelineOptions
            {
                ChannelCapacity = 1,
                FullMode = ChannelFullMode.DropWrite,
                WorkerCount = 1
            }
        };

        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);

        using var sut = new BackgroundRequestPipeline(
            [writerMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        // Leave the worker stopped to make saturation deterministic.
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        var act = async () => await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task Pipeline_ShouldContinueProcessing_WhenProviderThrows()
    {
        var callCount = 0;
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        var secondDelivered = new TaskCompletionSource();
        writerMock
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

        var options = new CassyOptions
        {
            Pipeline = new CassyPipelineOptions
            {
                ChannelCapacity = 10,
                WorkerCount = 1
            }
        };

        using var sut = new BackgroundRequestPipeline(
            [writerMock.Object],
            Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);

        await sut.StartAsync(CancellationToken.None);
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        await sut.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await secondDelivered.Task.WaitAsync(cts.Token);

        await sut.StopAsync(CancellationToken.None);

        callCount.Should().Be(2);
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
            if (instrument == CassyDiagnostics.RequestsDropped || instrument == CassyDiagnostics.ChannelQueueSize)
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
                if (tag.Key == "cassy.drop.reason")
                {
                    reason = tag.Value as string;
                }
            }
        });
        listener.Start();

        var delivered = new List<Guid>();
        var writer = new Mock<IRequestWriter>();
        writer.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((request, _) => delivered.Add(request.Id))
            .Returns(ValueTask.CompletedTask);
        var options = new CassyOptions
        {
            Pipeline = new() { ChannelCapacity = 1, FullMode = mode, EnqueueTimeout = TimeSpan.FromMilliseconds(20) }
        };
        using var pipeline = new BackgroundRequestPipeline([writer.Object], Options.Create(options),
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
        var options = new CassyOptions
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

    [TestCase(0, 1, 1)]
    [TestCase(2, 1, 2)]
    [TestCase(2, 5, 3)]
    public async Task TransientFault_RetriesOnlyTheFailingProvider(int retries, int failures, int expectedAttempts)
    {
        var ids = new List<Guid>();
        var flaky = new Mock<IRequestWriter>();
        flaky.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns((RecordedRequest request, CancellationToken _) =>
            {
                ids.Add(request.Id);
                return ids.Count <= failures ? ValueTask.FromException(new IOException("storage offline")) : ValueTask.CompletedTask;
            });
        var healthy = new Mock<IRequestWriter>();
        healthy.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        var options = new CassyOptions { Pipeline = new() { MaxProviderRetries = retries } };
        using var pipeline = new BackgroundRequestPipeline([healthy.Object, flaky.Object], Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);
        var record = CreateRecordedRequest();
        await pipeline.StartAsync(CancellationToken.None);
        await pipeline.SubmitAsync(record, CancellationToken.None);
        await pipeline.StopAsync(CancellationToken.None);

        ids.Should().Equal(Enumerable.Repeat(record.Id, expectedAttempts));
        healthy.Verify(s => s.WriteAsync(record, It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task ProviderCancellation_DoesNotTerminateTheWorkerOrSkipOtherProviders(int retries)
    {
        var faulty = new Mock<IRequestWriter>();
        faulty.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException("writer-local timeout"));
        var healthy = new Mock<IRequestWriter>();
        healthy.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        var options = new CassyOptions { Pipeline = new() { MaxProviderRetries = retries, ShouldRetry = (_, _) => false } };
        using var pipeline = new BackgroundRequestPipeline([faulty.Object, healthy.Object], Options.Create(options),
            NullLogger<BackgroundRequestPipeline>.Instance);
        await pipeline.StartAsync(CancellationToken.None);
        await pipeline.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        await pipeline.SubmitAsync(CreateRecordedRequest(), CancellationToken.None);
        await pipeline.StopAsync(CancellationToken.None);

        healthy.Verify(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        faulty.Verify(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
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
