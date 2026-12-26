using FluentAssertions;
using Cassy.Providers.AzureBlobStorage;
using NUnit.Framework;

namespace Cassy.Providers.AzureBlobStorage.Tests;

[TestFixture(TestOf = typeof(AzureBlobStorageProviderOptions))]
internal class AzureBlobStorageProviderOptionsTests
{
    [Test]
    public void Defaults_ShouldHaveExpectedValues()
    {
        // Arrange & Act
        var options = new AzureBlobStorageProviderOptions();

        // Assert
        options.ContainerName.Should().Be("cassy-requests");
        options.BlobPrefix.Should().BeNull();
        options.CreateContainerIfNotExists.Should().BeTrue();
        options.BlobNameFormat.Should().Be("{year}/{month}/{day}/{hour}/{id}.json");
        options.ConnectionString.Should().BeNull();
        options.ServiceUri.Should().BeNull();
    }
}
