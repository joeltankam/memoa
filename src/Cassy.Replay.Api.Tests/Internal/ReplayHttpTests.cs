using FluentAssertions;
using NUnit.Framework;

namespace Cassy.Replay.Api.Tests.Internal;

[TestFixture(TestOf = typeof(ReplayHttp))]
internal class ReplayHttpTests
{
    [TestCase("https://test.invalid", true)]
    [TestCase("http://localhost:5050/", true)]
    [TestCase("https://user:pass@test.invalid", false)]
    [TestCase("https://test.invalid/replay", false)]
    [TestCase("https://test.invalid/?a=1", false)]
    [TestCase("https://test.invalid/#details", false)]
    [TestCase("file:///tmp", false)]
    public void ReplayOriginAcceptsOnlyAnHttpOrigin(string target, bool valid)
    {
        ReplayHttp.TryOrigin(target, out _).Should().Be(valid);
    }

    [Test]
    public void ReplayHttpDisablesRedirectsAndCrossRequestCookies()
    {
        using var handler = ReplayHttp.CreateHandler();

        handler.AllowAutoRedirect.Should().BeFalse();
        handler.UseCookies.Should().BeFalse();
    }
}
