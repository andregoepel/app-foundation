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
            "adbbe2768a25fb236ade3957c40b465dc6f0d9c61f4d6532898c936f7c0e855f",
            fingerprint
        );
    }
}
