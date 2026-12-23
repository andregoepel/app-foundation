using System.Net;
using AndreGoepel.AppFoundation.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using HostingInit = AndreGoepel.AppFoundation.Hosting.Initialization;

namespace AndreGoepel.AppFoundation.Tests.Hosting;

public sealed class IdentityRateLimiterTests
{
    [Fact]
    public async Task IdentityHttpEndpoint_OverThreshold_Returns429WithRetryAfter()
    {
        // Arrange — 3 requests per window per IP; a window long enough that nothing replenishes mid-test.
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = await CreateServerHostAsync(
            new IdentityRateLimitOptions { PermitLimit = 3, Window = TimeSpan.FromMinutes(5) }
        );
        var client = host.GetTestClient();

        // Act / Assert — the first three POSTs pass, the fourth is throttled.
        for (var i = 0; i < 3; i++)
        {
            var allowed = await client.PostAsync(
                "/Account/PasskeyAssertion",
                content: null,
                cancellationToken
            );
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var throttled = await client.PostAsync(
            "/Account/PasskeyAssertion",
            content: null,
            cancellationToken
        );
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.NotNull(throttled.Headers.RetryAfter);
    }

    [Fact]
    public async Task NonIdentityEndpoint_IsNeverThrottled()
    {
        // Arrange — a tight limit that any identity endpoint would trip almost immediately.
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = await CreateServerHostAsync(
            new IdentityRateLimitOptions { PermitLimit = 1, Window = TimeSpan.FromMinutes(5) }
        );
        var client = host.GetTestClient();

        // Act / Assert — requests off the /Account group bypass the limiter regardless of volume.
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostAsync("/api/widgets", content: null, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task IdentityPageRender_IsNotThrottled()
    {
        // Arrange — the interactive /Account Razor pages are GET renders over the circuit, not HTTP endpoints.
        var cancellationToken = TestContext.Current.CancellationToken;
        using var host = await CreateServerHostAsync(
            new IdentityRateLimitOptions { PermitLimit = 1, Window = TimeSpan.FromMinutes(5) }
        );
        var client = host.GetTestClient();

        // Act / Assert — repeatedly fetching the login page is never throttled.
        for (var i = 0; i < 5; i++)
        {
            var response = await client.GetAsync("/Account/Login", cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("POST", "/Account/Logout", true)]
    [InlineData("POST", "/Account/PasskeyRequestOptions", true)]
    [InlineData("POST", "/Account/PasskeyAssertion", true)]
    [InlineData("POST", "/Account/Manage/PasskeyAttestation", true)]
    [InlineData("POST", "/Account/Manage/ResetAuthenticator/ConfirmReset", true)]
    [InlineData("POST", "/Account/Manage/DownloadPersonalData", true)]
    [InlineData("GET", "/Account/SignOutAndRedirect", true)]
    [InlineData("GET", "/Account/Login", false)]
    [InlineData("GET", "/Account/Manage", false)]
    [InlineData("POST", "/api/widgets", false)]
    [InlineData("POST", "/", false)]
    [InlineData("POST", "/AccountSettings", false)]
    public void IsIdentityHttpEndpoint_MatchesOnlyTheHttpEndpoints(
        string method,
        string path,
        bool expected
    )
    {
        // Arrange
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;

        // Act
        var result = HostingInit.IsIdentityHttpEndpoint(context.Request);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void MergeIdentityRateLimitConfiguration_BindsAndOverridesDefaults()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["AppFoundation:IdentityRateLimit:Enabled"] = "false",
                    ["AppFoundation:IdentityRateLimit:PermitLimit"] = "7",
                    ["AppFoundation:IdentityRateLimit:Window"] = "00:00:30",
                    ["AppFoundation:IdentityRateLimit:QueueLimit"] = "2",
                }
            )
            .Build();
        var options = new AppFoundationOptions();

        // Act
        HostingInit.MergeIdentityRateLimitConfiguration(configuration, options);

        // Assert
        Assert.False(options.IdentityRateLimit.Enabled);
        Assert.Equal(7, options.IdentityRateLimit.PermitLimit);
        Assert.Equal(TimeSpan.FromSeconds(30), options.IdentityRateLimit.Window);
        Assert.Equal(2, options.IdentityRateLimit.QueueLimit);
    }

    [Fact]
    public void IdentityRateLimitOptions_HasSecureDefaults()
    {
        // Arrange / Act
        var options = new IdentityRateLimitOptions();

        // Assert
        Assert.True(options.Enabled);
        Assert.Equal(60, options.PermitLimit);
        Assert.Equal(TimeSpan.FromMinutes(1), options.Window);
        Assert.Equal(0, options.QueueLimit);
    }

    [Fact]
    public void AddAppFoundation_ByDefault_RegistersTheIdentityRateLimiter()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation();

        // Assert — AddRateLimiter configures RateLimiterOptions; nothing else in the foundation does.
        Assert.Contains(builder.Services, descriptor =>
            descriptor.ServiceType == typeof(IConfigureOptions<RateLimiterOptions>)
        );
    }

    [Fact]
    public void AddAppFoundation_WhenDisabled_DoesNotRegisterTheRateLimiter()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation(options => options.IdentityRateLimit.Enabled = false);

        // Assert
        Assert.DoesNotContain(builder.Services, descriptor =>
            descriptor.ServiceType == typeof(IConfigureOptions<RateLimiterOptions>)
        );
    }

    private static async Task<IHost> CreateServerHostAsync(IdentityRateLimitOptions options)
    {
        return await new HostBuilder()
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(services =>
                    services.AddRateLimiter(limiter =>
                        HostingInit.ConfigureIdentityRateLimiter(limiter, options)
                    )
                );
                web.Configure(app =>
                {
                    app.UseRateLimiter();
                    app.Run(context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        return Task.CompletedTask;
                    });
                });
            })
            .StartAsync(TestContext.Current.CancellationToken);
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
