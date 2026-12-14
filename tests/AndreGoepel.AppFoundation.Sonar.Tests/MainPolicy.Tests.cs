using System.Text.Json;
using AndreGoepel.AppFoundation.Sonar;
using Xunit;

namespace AndreGoepel.AppFoundation.Sonar.Tests;

public sealed class MainPolicyTests
{
    [Fact]
    public async Task Fingerprint_ReviewedStandbyPolicy_MatchesExpectedDigestOnEveryPlatform()
    {
        // Arrange
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (
            directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "scripts/sonar/main-policy.json"))
        )
            directory = directory.Parent;
        Assert.NotNull(directory);
        var policy = JsonSerializer.Deserialize<MainPolicy>(
            await File.ReadAllTextAsync(
                Path.Combine(directory.FullName, "scripts/sonar/main-policy.json"),
                TestContext.Current.CancellationToken
            ),
            JsonFormat.Options
        )!;

        // Act
        var fingerprint = policy.Fingerprint();

        // Assert
        Assert.Equal(
            "1ab37a7814bf8b92e804c67a06e7a6b10dcf9a6e77b3146be730d36420ef8b6c",
            fingerprint
        );
    }
}
