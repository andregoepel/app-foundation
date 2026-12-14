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
            "99f795b42a4d1ae654293a022cada2858a4f646fe631218d2b94269868536335",
            fingerprint
        );
    }
}
