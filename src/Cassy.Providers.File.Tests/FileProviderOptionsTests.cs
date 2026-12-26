using FluentAssertions;
using Cassy.Providers.File;
using NUnit.Framework;

namespace Cassy.Providers.File.Tests;

[TestFixture(TestOf = typeof(FileProviderOptions))]
internal class FileProviderOptionsTests
{
    [Test]
    public void Defaults_ShouldHaveExpectedValues()
    {
        // Act
        var options = new FileProviderOptions();

        // Assert
        options.OutputDirectory.Should().Be("./cassy-requests");
        options.FileNameFormat.Should().Be("{year}/{month}/{day}/{hour}/{id}.json");
        options.IndentJson.Should().BeTrue();
    }

    [Test]
    public void OutputDirectory_CanBeChanged()
    {
        // Arrange
        var options = new FileProviderOptions();

        // Act
        options.OutputDirectory = "/custom/path";

        // Assert
        options.OutputDirectory.Should().Be("/custom/path");
    }

    [Test]
    public void FileNameFormat_CanBeChanged()
    {
        // Arrange
        var options = new FileProviderOptions();

        // Act
        options.FileNameFormat = "{method}/{id}.json";

        // Assert
        options.FileNameFormat.Should().Be("{method}/{id}.json");
    }

    [Test]
    public void IndentJson_CanBeDisabled()
    {
        // Arrange
        var options = new FileProviderOptions();

        // Act
        options.IndentJson = false;

        // Assert
        options.IndentJson.Should().BeFalse();
    }
}
