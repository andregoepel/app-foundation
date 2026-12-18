using AndreGoepel.AppFoundation.Hosting;
using JasperFx.Events.Daemon;
using Marten;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AndreGoepel.AppFoundation.Tests.Hosting;

public sealed class AddAppFoundationAsyncDaemonTests
{
    [Fact]
    public async Task AddAppFoundation_DefaultOptions_LeavesAsyncDaemonDisabled()
    {
        // Arrange — EnableAsyncDaemon defaults to false, so existing consumers see no
        // behavior change until they opt in (#153).
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation();

        // Assert
        Assert.Equal(DaemonMode.Disabled, await ResolveAsyncMode(builder));
    }

    [Fact]
    public async Task AddAppFoundation_EnableAsyncDaemon_DefaultsToSoloMode()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation(options => options.EnableAsyncDaemon = true);

        // Assert
        Assert.Equal(DaemonMode.Solo, await ResolveAsyncMode(builder));
    }

    [Fact]
    public async Task AddAppFoundation_EnableAsyncDaemonWithExplicitMode_UsesThatMode()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation(options =>
        {
            options.EnableAsyncDaemon = true;
            options.AsyncDaemonMode = DaemonMode.HotCold;
        });

        // Assert
        Assert.Equal(DaemonMode.HotCold, await ResolveAsyncMode(builder));
    }

    [Fact]
    public async Task AddAppFoundation_AsyncDaemonModeWithoutEnabling_HasNoEffect()
    {
        // Arrange — setting the mode alone must not turn the daemon on; EnableAsyncDaemon
        // is the single on/off switch.
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation(options => options.AsyncDaemonMode = DaemonMode.HotCold);

        // Assert
        Assert.Equal(DaemonMode.Disabled, await ResolveAsyncMode(builder));
    }

    private static async Task<DaemonMode> ResolveAsyncMode(WebApplicationBuilder builder)
    {
        await using var provider = builder.Services.BuildServiceProvider();
        var store = provider.GetRequiredService<IDocumentStore>();
        return ((StoreOptions)store.Options).Projections.AsyncMode;
    }

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:appfoundation-database"] =
                    "Host=localhost;Port=5432;Database=test;Username=u;Password=p",
            }
        );
        return builder;
    }
}
