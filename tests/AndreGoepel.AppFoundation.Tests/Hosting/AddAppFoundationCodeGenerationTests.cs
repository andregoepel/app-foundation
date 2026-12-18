using System.Reflection;
using AndreGoepel.AppFoundation.Hosting;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace AndreGoepel.AppFoundation.Tests.Hosting;

public sealed class AddAppFoundationCodeGenerationTests
{
    [Fact]
    public async Task AddAppFoundation_ProductionEnvironment_KeepsRuntimeCodeGeneration()
    {
        // Arrange
        var builder = CreateBuilder();

        // Act
        builder.AddAppFoundation(options =>
            options.ConfigureWolverine = ApplyProductionDefaultUnderTestRunner
        );

        // Assert
        await using var provider = builder.Services.BuildServiceProvider();
        var wolverine = provider.GetRequiredService<WolverineOptions>();
        Assert.Equal(TypeLoadMode.Dynamic, wolverine.CodeGeneration.TypeLoadMode);
    }

    // Wolverine skips its Production code generation default inside test hosts; its testing hook
    // is not public, so switch it on reflectively to exercise the real Production resolution.
    private static void ApplyProductionDefaultUnderTestRunner(WolverineOptions wolverine) =>
        typeof(WolverineOptions)
            .GetProperty(
                "ApplyProductionCodeGenerationUnderTestRunner",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            )!
            .SetValue(wolverine, true);

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = "Production" }
        );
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
