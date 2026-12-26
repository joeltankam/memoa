using FluentAssertions;
using Cassy.Internal;
using NUnit.Framework;

namespace Cassy.Tests;

[TestFixture(TestOf = typeof(ResponseCaptureStream))]
internal class ResponseCaptureStreamTests
{
    [Test]
    public async Task WriteAsync_ShouldForwardToInnerStream()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 1024);
        var data = "Hello, World!"u8.ToArray();

        // Act
        await sut.WriteAsync(data);
        await sut.FlushAsync();

        // Assert
        inner.ToArray().Should().Equal(data);
    }

    [Test]
    public async Task WriteAsync_ShouldCaptureWrittenBytes()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 1024);
        var data = "Hello, World!"u8.ToArray();

        // Act
        await sut.WriteAsync(data);

        // Assert
        sut.CapturedBytes.ToArray().Should().Equal(data);
        sut.Truncated.Should().BeFalse();
    }

    [Test]
    public async Task WriteAsync_ShouldTruncateCapture_WhenExceedingMaxSize()
    {
        // Arrange
        using var inner = new MemoryStream();
        var maxSize = 5;
        using var sut = new ResponseCaptureStream(inner, maxSize);
        var data = "Hello, World!"u8.ToArray();

        // Act
        await sut.WriteAsync(data);

        // Assert
        sut.CapturedBytes.Length.Should().Be(maxSize);
        sut.CapturedBytes.ToArray().Should().Equal("Hello"u8.ToArray());
        sut.Truncated.Should().BeTrue();
    }

    [Test]
    public async Task WriteAsync_ShouldStillForwardAllDataToInner_WhenTruncated()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 5);
        var data = "Hello, World!"u8.ToArray();

        // Act
        await sut.WriteAsync(data);
        await sut.FlushAsync();

        // Assert — inner stream gets ALL the data
        inner.ToArray().Should().Equal(data);
        // But capture is truncated
        sut.CapturedBytes.Length.Should().Be(5);
    }

    [Test]
    public async Task WriteAsync_ShouldAccumulateMultipleWrites()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 1024);

        // Act
        await sut.WriteAsync("Hello"u8.ToArray());
        await sut.WriteAsync(", "u8.ToArray());
        await sut.WriteAsync("World!"u8.ToArray());

        // Assert
        sut.CapturedBytes.ToArray().Should().Equal("Hello, World!"u8.ToArray());
    }

    [Test]
    public async Task WriteAsync_ShouldTruncateAcrossMultipleWrites()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 8);

        // Act
        await sut.WriteAsync("Hello"u8.ToArray()); // 5 bytes
        await sut.WriteAsync(", World!"u8.ToArray()); // 8 bytes, only 3 fit

        // Assert
        sut.CapturedBytes.ToArray().Should().Equal("Hello, W"u8.ToArray());
        sut.Truncated.Should().BeTrue();
    }

    [TestCase(0, "")]
    [TestCase(2, "ab")]
    [TestCase(3, "abc")]
    [TestCase(6, "abcdef")]
    public async Task ReadResponse_ReportsFullByteCountAcrossWrites(int limit, string prefix)
    {
        var options = new CassyCaptureOptions { MaxResponseBodySizeBytes = limit };
        using var stream = new ResponseCaptureStream(Stream.Null, limit);

        stream.Write("ab"u8);
        await stream.WriteAsync("cd"u8.ToArray());
        stream.Write("ef"u8);

        var body = BodyCapture.ReadResponse(stream, "text/plain", options);

        body.Length.Should().Be(6);
        body.Text.Should().Be(prefix);
        body.Truncated.Should().Be(limit < 6);
    }

    [Test]
    public async Task ReadResponse_CanReadCaptureAfterDownstreamWriterClosesStream()
    {
        var options = new CassyCaptureOptions { MaxResponseBodySizeBytes = 3 };
        using var stream = new ResponseCaptureStream(Stream.Null, options.MaxResponseBodySizeBytes);
        await using (var writer = new StreamWriter(stream))
        {
            await writer.WriteAsync("abcdef");
        }

        var body = BodyCapture.ReadResponse(stream, "text/plain", options);

        body.Text.Should().Be("abc");
        body.Length.Should().Be(6);
        body.Truncated.Should().BeTrue();
    }

    [Test]
    public void Write_ShouldCaptureAndForward()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 1024);
        var data = "Test"u8.ToArray();

        // Act
        sut.Write(data, 0, data.Length);

        // Assert
        inner.ToArray().Should().Equal(data);
        sut.CapturedBytes.ToArray().Should().Equal(data);
    }

    [Test]
    public async Task EmptyWritesAtCaptureLimit_DoNotIndicateTruncation()
    {
        using var inner = new MemoryStream();
        using var stream = new ResponseCaptureStream(inner, 3);

        await stream.WriteAsync("abc"u8.ToArray());
        await stream.WriteAsync(ReadOnlyMemory<byte>.Empty);
        stream.Write(ReadOnlySpan<byte>.Empty);

        stream.Truncated.Should().BeFalse();
        stream.CapturedBytes.ToArray().Should().Equal("abc"u8.ToArray());
    }

    [Test]
    public void Properties_ShouldDelegateToInnerStream()
    {
        // Arrange
        using var inner = new MemoryStream();
        using var sut = new ResponseCaptureStream(inner, 1024);

        // Assert
        sut.CanRead.Should().Be(inner.CanRead);
        sut.CanSeek.Should().Be(inner.CanSeek);
        sut.CanWrite.Should().Be(inner.CanWrite);
    }
}
