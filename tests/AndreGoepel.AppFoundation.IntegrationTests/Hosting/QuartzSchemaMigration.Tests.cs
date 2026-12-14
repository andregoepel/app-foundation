using AndreGoepel.AppFoundation.Hosting.Quartz;
using AndreGoepel.Marten.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Quartz;
using Infrastructure = AndreGoepel.AppFoundation.IntegrationTests.Infrastructure;

namespace AndreGoepel.AppFoundation.IntegrationTests.Hosting;

[Collection(Infrastructure.IntegrationCollection.Name)]
public sealed class QuartzSchemaMigrationTests(MartenFixture fixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Provision_FreshOrQuartz411Store_PreservesRowsAndSupportsRepeatedStartup(
        bool legacySchema
    )
    {
        // Arrange
        var ct = TestContext.Current.CancellationToken;
        await using var schema = await IsolatedSchema.CreateAsync(fixture.ConnectionString, ct);
        await using var connection = new NpgsqlConnection(schema.ConnectionString);
        await connection.OpenAsync(ct);

        if (legacySchema)
        {
            await ApplyQuartz411BaselineAsync(connection, ct);
        }
        else
        {
            QuartzSchemaProvisioner.Provision(schema.ConnectionString);
        }

        await using (
            var seed = new NpgsqlCommand(
                """
                INSERT INTO qrtz_job_details
                    (sched_name, job_name, job_group, description, job_class_name,
                     is_durable, is_nonconcurrent, is_update_data, requests_recovery)
                VALUES ('migration', 'existing-job', 'default', 'preserve-job',
                        'ExistingJob', TRUE, FALSE, FALSE, FALSE);
                INSERT INTO qrtz_triggers
                    (sched_name, trigger_name, trigger_group, job_name, job_group,
                     description, next_fire_time, trigger_state, trigger_type, start_time)
                VALUES ('migration', 'existing-trigger', 'default', 'existing-job', 'default',
                        'preserve-trigger', 123456789, 'WAITING', 'SIMPLE', 123456000);
                """,
                connection
            )
        )
        {
            await seed.ExecuteNonQueryAsync(ct);
        }

        // Act
        QuartzSchemaProvisioner.Provision(schema.ConnectionString);
        QuartzSchemaProvisioner.Provision(schema.ConnectionString);

        // Assert
        await using (
            var trigger = new NpgsqlCommand(
                "SELECT next_fire_time FROM qrtz_triggers WHERE trigger_name = 'existing-trigger' AND description = 'preserve-trigger'",
                connection
            )
        )
        {
            Assert.Equal(123456789L, await trigger.ExecuteScalarAsync(ct));
        }
        await using (
            var job = new NpgsqlCommand(
                "SELECT description FROM qrtz_job_details WHERE job_name = 'existing-job'",
                connection
            )
        )
        {
            Assert.Equal("preserve-job", await job.ExecuteScalarAsync(ct));
        }

        // Nullable columns mandatory since Quartz 4.2/4.3 (continuations, progress, overlap, pause metadata)
        // and 4.6/4.7/4.9 (scheduler version, interrupts, misfire threshold, fixed delay, occurrence).
        await using var columns = new NpgsqlCommand(
            """
            SELECT COUNT(*) FROM information_schema.columns
            WHERE table_schema = current_schema() AND is_nullable = 'YES' AND
                ((table_name = 'qrtz_triggers' AND column_name IN
                    ('continues_trigger_name', 'continues_trigger_group', 'continuation_condition',
                     'overlap_policy', 'pause_reason', 'paused_by', 'paused_at',
                     'misfire_threshold', 'fixed_delay'))
                 OR (table_name = 'qrtz_fired_triggers' AND column_name IN
                    ('progress', 'progress_message', 'interrupt_requested_time',
                     'occurrence_time', 'retry_attempt'))
                 OR (table_name = 'qrtz_scheduler_state' AND column_name = 'quartz_version')
                 OR (table_name IN ('qrtz_paused_trigger_grps', 'qrtz_paused_job_grps')
                     AND column_name IN ('pause_reason', 'paused_by', 'paused_at')));
            """,
            connection
        );
        Assert.Equal(21L, await columns.ExecuteScalarAsync(ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_PersistentSchedulerOnProvisionedFreshOrQuartz411Store_PassesSchemaValidation(
        bool legacySchema
    )
    {
        // Arrange
        var ct = TestContext.Current.CancellationToken;
        await using var schema = await IsolatedSchema.CreateAsync(fixture.ConnectionString, ct);
        if (legacySchema)
        {
            await using var connection = new NpgsqlConnection(schema.ConnectionString);
            await connection.OpenAsync(ct);
            await ApplyQuartz411BaselineAsync(connection, ct);
        }
        QuartzSchemaProvisioner.Provision(schema.ConnectionString);

        // Act
        var services = new ServiceCollection().AddLogging();
        services.AddQuartz(quartz =>
        {
            quartz.UsePersistentStore(store =>
            {
                store.UsePostgres(schema.ConnectionString);
                store.ConfigureStore(storeOptions => storeOptions.TablePrefix = "qrtz_");
                store.UseSystemTextJsonSerializer();
            });
        });
        await using var provider = services.BuildServiceProvider();
        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler(ct);
        await scheduler.Start(ct);

        // Assert
        try
        {
            Assert.Equal(SchedulerStatus.Running, scheduler.Status);
        }
        finally
        {
            await scheduler.Shutdown(waitForJobsToComplete: false, CancellationToken.None);
        }
    }

    private static async Task ApplyQuartz411BaselineAsync(
        NpgsqlConnection connection,
        CancellationToken ct
    )
    {
        using var stream = typeof(QuartzSchemaMigrationTests).Assembly.GetManifestResourceStream(
            "AndreGoepel.AppFoundation.IntegrationTests.Fixtures.Quartz411Schema.sql"
        );
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream);
        await using var baseline = new NpgsqlCommand(await reader.ReadToEndAsync(ct), connection);
        await baseline.ExecuteNonQueryAsync(ct);
    }

    private sealed class IsolatedSchema : IAsyncDisposable
    {
        private readonly NpgsqlConnection _admin;
        private readonly string _name;

        private IsolatedSchema(NpgsqlConnection admin, string name, string connectionString)
        {
            _admin = admin;
            _name = name;
            ConnectionString = connectionString;
        }

        public string ConnectionString { get; }

        public static async Task<IsolatedSchema> CreateAsync(
            string connectionString,
            CancellationToken ct
        )
        {
            var name = $"quartz_migration_{Guid.NewGuid():N}";
            var admin = new NpgsqlConnection(connectionString);
            await admin.OpenAsync(ct);
            await using (var create = new NpgsqlCommand($"CREATE SCHEMA {name}", admin))
            {
                await create.ExecuteNonQueryAsync(ct);
            }

            var scoped = new NpgsqlConnectionStringBuilder(connectionString)
            {
                SearchPath = name,
            }.ConnectionString;
            return new IsolatedSchema(admin, name, scoped);
        }

        public async ValueTask DisposeAsync()
        {
            // Only the unique schema created in this test's disposable PostgreSQL container is removed.
            await using (var cleanup = new NpgsqlCommand($"DROP SCHEMA {_name} CASCADE", _admin))
            {
                await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
            }
            await _admin.DisposeAsync();
        }
    }
}
