using FluentAssertions;
using Memoa.Internal;
using NUnit.Framework;

namespace Memoa.Tests;

[TestFixture(TestOf = typeof(GlobMatcher))]
internal class GlobMatcherTests
{
    [TestCase("Content-Type")]
    [TestCase("/api/values")]
    public void ShouldInclude_AllowsAnyValueWithoutPatterns(string value)
    {
        GlobMatcher.ShouldInclude(value, [], []).Should().BeTrue();
    }

    [TestCase("/api/values", true)]
    [TestCase("/api/private/orders", false)]
    [TestCase("/health", false)]
    [TestCase("X-Request-Id", true)]
    [TestCase("x-secret", false)]
    [TestCase("Authorization", false)]
    public void ShouldInclude_RequiresAnIncludeMatchAndNoExclusion(string value, bool expected)
    {
        GlobMatcher.ShouldInclude(value, ["/api/**", "X-*"], ["/api/private/**", "X-Secret"])
            .Should().Be(expected);
    }

    [TestCase("/api/values", true)]
    [TestCase("/health", false)]
    [TestCase("/healthz", false)]
    [TestCase("/metrics", false)]
    [TestCase("/favicon.ico", false)]
    public void ShouldInclude_AppliesDefaultPathFilters(string path, bool expected)
    {
        var options = new MemoaFilterOptions();
        GlobMatcher.ShouldInclude(path, options.PathIncludePatterns, options.PathExcludePatterns)
            .Should().Be(expected);
    }

    [TestCase("Content-Type", true)]
    [TestCase("Authorization", false)]
    [TestCase("authorization", false)]
    [TestCase("AUTHORIZATION", false)]
    [TestCase("Cookie", false)]
    [TestCase("Set-Cookie", false)]
    [TestCase("Proxy-Authorization", false)]
    [TestCase("X-Api-Key", false)]
    public void ShouldInclude_AppliesDefaultHeaderFilters(string name, bool expected)
    {
        var options = new MemoaCaptureOptions();
        GlobMatcher.ShouldInclude(name, options.HeaderAllowList, options.HeaderDenyList)
            .Should().Be(expected);
    }

    [TestCase("/api/values", "/api/values", true)]
    [TestCase("/api/values", "/api/other", false)]
    [TestCase("/api/values", "/api/*", true)]
    [TestCase("/api/values/123", "/api/*/123", true)]
    [TestCase("/api/values/123", "/api/*", false)]
    [TestCase("/health", "/health*", true)]
    [TestCase("/healthz", "/health*", true)]
    [TestCase("/health/ready", "/health*", false)]
    [TestCase("/a/b/c/d", "/**", true)]
    [TestCase("/api/v1/users/42", "/api/**/42", true)]
    [TestCase("/favicon.ico", "/favicon.ico", true)]
    [TestCase("/Favicon.ICO", "/favicon.ico", true)]
    [TestCase("/ab", "/a?", true)]
    [TestCase("/abc", "/a?", false)]
    public void IsMatch_ShouldReturnExpected(string value, string pattern, bool expected)
    {
        // Act
        var result = GlobMatcher.IsMatch(value, pattern);

        // Assert
        result.Should().Be(expected);
    }

    [Test]
    public void IsMatchAny_ShouldReturnTrue_WhenAnyPatternMatches()
    {
        // Arrange
        var patterns = new List<string> { "/health*", "/metrics*", "/favicon.ico" };

        // Act & Assert
        GlobMatcher.IsMatchAny("/healthz", patterns).Should().BeTrue();
        GlobMatcher.IsMatchAny("/metrics", patterns).Should().BeTrue();
        GlobMatcher.IsMatchAny("/favicon.ico", patterns).Should().BeTrue();
    }

    [Test]
    public void IsMatchAny_ShouldReturnFalse_WhenNoPatternMatches()
    {
        // Arrange
        var patterns = new List<string> { "/health*", "/metrics*" };

        // Act
        var result = GlobMatcher.IsMatchAny("/api/values", patterns);

        // Assert
        result.Should().BeFalse();
    }

    [Test]
    public void IsMatchAny_ShouldReturnFalse_WhenPatternsEmpty()
    {
        // Arrange
        var patterns = new List<string>();

        // Act
        var result = GlobMatcher.IsMatchAny("/anything", patterns);

        // Assert
        result.Should().BeFalse();
    }
}
