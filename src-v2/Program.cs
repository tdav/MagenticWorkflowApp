using System.Globalization;
using AiAgetnsWorkflowV2.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace AiAgetnsWorkflowV2;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // Power Fx parses formulas using the current thread culture. On a ru-RU machine the list
        // separator is ';' and expressions like =["a","b"] fail to parse. Pin invariant culture
        // before any workflow is built.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile("secret.json", optional: true)
            .AddUserSecrets(typeof(Program).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();

        Log.Logger = new LoggerConfiguration().ReadFrom.Configuration(configuration).CreateLogger();

        var services = new ServiceCollection();
        ConfigureServices(services, configuration);
        await using var provider = services.BuildServiceProvider();

        // Wired up in Task 5.
        return 0;
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration);
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(dispose: true);
        });
        services.Configure<OllamaOptions>(configuration.GetSection(OllamaOptions.SectionName));
    }
}
