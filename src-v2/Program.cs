using System.Globalization;
using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Configuration;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Declarative.Functions;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Observability;
using AiAgetnsWorkflowV2.Plugins;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Agents.AI.Workflows.Declarative.Mcp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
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

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

        try
        {
            // Resolved inside the try: a DI failure here must still reach Serilog and flush
            // the file sink like any other startup error.
            var runner = provider.GetRequiredService<WorkflowRunner>();
            var configuredPath = configuration["WorkflowSettings:DefaultConfigPath"]
                ?? "workflows/workflow-sequential.yaml";
            var relative = args.Length > 0 ? args[0] : configuredPath;
            var yamlPath = Path.Combine(AppContext.BaseDirectory, relative);

            var result = await runner.RunAsync(yamlPath, "Start", cts.Token).ConfigureAwait(false);
            Console.WriteLine();
            Console.WriteLine(result);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Workflow execution failed");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync().ConfigureAwait(false);
        }
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(configuration);

        // Source/meter name must match AgentActivityLogger's ActivitySource/Meter
        // ("AiAgetnsWorkflowV2.Agents") exactly — a mismatch here is a silent telemetry loss,
        // spans/measurements just never reach the console exporter.
        services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(
                configuration["OpenTelemetry:ServiceName"] ?? "AiAgetnsWorkflowV2"))
            .WithTracing(t => t
                .AddSource("AiAgetnsWorkflowV2.Agents")
                .AddConsoleExporter())
            .WithMetrics(m => m
                .AddMeter("AiAgetnsWorkflowV2.Agents")
                .AddConsoleExporter());

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(dispose: true);
        });
        services.Configure<OllamaOptions>(configuration.GetSection(OllamaOptions.SectionName));
        services.Configure<SerperConfiguration>(configuration.GetSection("Serper"));
        services.AddHttpClient("serper");

        services.AddSingleton<ContextBudgetConfiguration>(sp =>
            sp.GetRequiredService<IConfiguration>().GetSection("ContextBudget")
              .Get<ContextBudgetConfiguration>() ?? new ContextBudgetConfiguration());
        services.AddSingleton<IOllamaChatClientFactory, OllamaChatClientFactory>();

        // Backs AgentCatalog's "mcpServers" sidecar section (Task 9b): agents bind MCP tools by
        // server name, one process/connection per server for the whole app lifetime. The default
        // ServiceProvider disposes every IAsyncDisposable singleton it created on its own
        // DisposeAsync (see Program.Main's "await using var provider"), so no explicit shutdown
        // hook is needed here.
        services.AddSingleton<IMcpClientPool, McpClientPool>();
        services.AddSingleton<AgentCatalog>();
        services.AddSingleton<RequestInfoHandler>();

        // Renders the engine's agent-turn/output events to the console (chunk buffering, two display
        // modes, ActivitySource "AiAgetnsWorkflowV2.Agents" spans, agent.turns.completed/duration
        // meters) instead of WorkflowRunner writing to Console directly.
        services.AddSingleton<IConsoleWriter, DefaultConsoleWriter>();
        services.AddSingleton<IAgentActivityLogger, AgentActivityLogger>();

        // Host functions bridged into InvokeFunctionTool: each one is registered as an AIFunction
        // and HostFunctionRegistry collects them (IEnumerable<AIFunction>) into a name lookup.
        // Adding a function later (e.g. Task 7's RunMagentic) means one more AddSingleton<AIFunction> line.
        services.AddSingleton<IAgentCatalogAccessor, AgentCatalogAccessor>();
        services.AddSingleton<ConcurrentFunction>();
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<ConcurrentFunction>().AsAIFunction());
        services.AddSingleton<MagenticFunction>();
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<MagenticFunction>().AsAIFunction());
        services.AddSingleton<DeepResearchOrchestrator>();
        services.AddSingleton<DeepResearchFunction>(sp => new DeepResearchFunction(
            sp.GetRequiredService<DeepResearchOrchestrator>(),
            Path.Combine(AppContext.BaseDirectory, DeepResearchFunction.DefaultConfigPath),
            sp.GetRequiredService<ILogger<DeepResearchFunction>>()));
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<DeepResearchFunction>().AsAIFunction());
        services.AddSingleton<TimePlugin>();
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<TimePlugin>().AsAIFunction());
        services.AddSingleton<WeatherPlugin>();
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<WeatherPlugin>().AsAIFunction());
        services.AddSingleton<SerperSearchPlugin>();
        services.AddSingleton<AIFunction>(sp => sp.GetRequiredService<SerperSearchPlugin>().AsAIFunction());
        services.AddSingleton<IHostFunctionRegistry, HostFunctionRegistry>();

        // Backs the InvokeMcpTool YAML action (server referenced by URL at the call site); unrelated
        // to Mcp.McpClientPool above, which agents bind to by name via the sidecar instead (Task 9b) —
        // InvokeMcpTool has no way to address a stdio-launched server (see task-9b-report.md).
        services.AddSingleton<IMcpToolHandler>(_ => new DefaultMcpToolHandler(httpClientProvider: null));

        services.AddSingleton<WorkflowRunner>();
    }
}
