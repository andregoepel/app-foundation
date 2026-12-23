using AndreGoepel.AppFoundation.MailService;
using AndreGoepel.Marten.Testing;
using JasperFx;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Marten;
using Wolverine.Runtime;
using HostingSeam = AndreGoepel.AppFoundation.Hosting.Initialization;
using Infrastructure = AndreGoepel.AppFoundation.IntegrationTests.Infrastructure;

namespace AndreGoepel.AppFoundation.IntegrationTests.Hosting;

// MailMessage is dispatched to an in-process handler, so Wolverine routes it to a local queue.
// Local queues default to BufferedInMemory and are lost on a crash/restart; only
// UseDurableLocalQueues() persists them. These tests prove the foundation enrolls that queue into
// durability and that the two "OnAll" policies alone do not — the gap that lost token mails (#370).
[Collection(Infrastructure.IntegrationCollection.Name)]
public sealed class MailQueueDurabilityTests(MartenFixture fixture)
{
    [Fact]
    public async Task ConfigureMessagingDurability_EnrollsMailMessageLocalQueueIntoDurability()
    {
        // Arrange
        var ct = TestContext.Current.CancellationToken;

        // Act
        using var host = await StartMailHostAsync(
            "mail_durable_queue",
            HostingSeam.ConfigureMessagingDurability,
            ct
        );

        // Assert
        Assert.Equal(EndpointMode.Durable, MailQueueMode(host));
        await host.StopAsync(ct);
    }

    [Fact]
    public async Task OnAllPoliciesAlone_LeaveMailMessageLocalQueueBuffered_Baseline()
    {
        // Arrange — the two "OnAll" policies on their own, as the foundation was wired before #370.
        var ct = TestContext.Current.CancellationToken;

        // Act
        using var host = await StartMailHostAsync(
            "mail_buffered_queue",
            wolverine =>
            {
                wolverine.Policies.UseDurableInboxOnAllListeners();
                wolverine.Policies.UseDurableOutboxOnAllSendingEndpoints();
            },
            ct
        );

        // Assert — neither policy touches local queues, so the mail queue stays in-memory: the gap #370 closes.
        Assert.Equal(EndpointMode.BufferedInMemory, MailQueueMode(host));
        await host.StopAsync(ct);
    }

    // The mode Wolverine resolves for the local queue MailMessage is routed to, read after startup
    // so endpoint policies have been applied.
    private static EndpointMode MailQueueMode(IHost host)
    {
        var bus = host.MessageBus();
        var runtime = host.Services.GetRequiredService<IWolverineRuntime>();

        var preview = bus.PreviewSubscriptions(
            new MailMessage("recipient@example.test", "Subject", "Body")
        );
        var destination = Assert.Single(preview).Destination;
        Assert.NotNull(destination);

        var endpoint = runtime.Endpoints.EndpointFor(destination);
        Assert.NotNull(endpoint);
        return endpoint.Mode;
    }

    private async Task<IHost> StartMailHostAsync(
        string schema,
        Action<WolverineOptions> configurePolicies,
        CancellationToken cancellationToken
    )
    {
        var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton<IEmailSender, NoopEmailSender>();
                services
                    .AddMarten(marten =>
                    {
                        marten.Connection(fixture.ConnectionString);
                        marten.DatabaseSchemaName = schema;
                        marten.AutoCreateSchemaObjects = AutoCreate.All;
                    })
                    .IntegrateWithWolverine();
            })
            .UseWolverine(wolverine =>
            {
                wolverine.Discovery.IncludeAssembly(typeof(SendEmailMessageHandler).Assembly);
                configurePolicies(wolverine);
            })
            .Build();

        await host.StartAsync(cancellationToken);
        return host;
    }

    private sealed class NoopEmailSender : IEmailSender
    {
        public Task SendAsync(
            string recipient,
            string subject,
            string body,
            CancellationToken cancellationToken = default
        ) => Task.CompletedTask;
    }
}
