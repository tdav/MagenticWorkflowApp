using AiAgetnsWorkflowV2.Ai;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Declarative;

public sealed class WorkflowRunner
{
    private readonly AgentCatalog catalog;
    private readonly IHostFunctionRegistry functions;
    private readonly RequestInfoHandler requestHandler;
    private readonly IMcpToolHandler mcpToolHandler;
    private readonly IAgentCatalogAccessor catalogAccessor;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<WorkflowRunner> logger;

    public WorkflowRunner(
        AgentCatalog catalog,
        IHostFunctionRegistry functions,
        RequestInfoHandler requestHandler,
        IMcpToolHandler mcpToolHandler,
        IAgentCatalogAccessor catalogAccessor,
        ILoggerFactory loggerFactory)
    {
        this.catalog = catalog;
        this.functions = functions;
        this.requestHandler = requestHandler;
        this.mcpToolHandler = mcpToolHandler;
        this.catalogAccessor = catalogAccessor;
        this.loggerFactory = loggerFactory;
        this.logger = loggerFactory.CreateLogger<WorkflowRunner>();
    }

    public async Task<string> RunAsync(string yamlPath, string input, CancellationToken cancellationToken)
    {
        if (!File.Exists(yamlPath))
        {
            throw new FileNotFoundException($"Workflow file not found: {yamlPath}", yamlPath);
        }

        var sidecarPath = Path.ChangeExtension(yamlPath, null) + ".agents.yaml";
        var catalogResult = await this.catalog.LoadAsync(sidecarPath, cancellationToken).ConfigureAwait(false);

        // Host functions invoked via InvokeFunctionTool (e.g. RunConcurrentAgents) resolve agents
        // by name through this ambient catalog — see IAgentCatalogAccessor. It must stay pushed for
        // the whole run, not just the build step below.
        using var catalogScope = this.catalogAccessor.Push(catalogResult.Agents);

        var options = new DeclarativeWorkflowOptions(new OllamaResponseAgentProvider(catalogResult.Agents))
        {
            LoggerFactory = this.loggerFactory,
            // Without this, the InvokeMcpTool YAML action fails with "no handler configured" —
            // it is unrelated to Mcp.McpClientPool (see IMcpToolHandler DI registration in Program.cs).
            McpToolHandler = this.mcpToolHandler,
        };

        using var reader = new StreamReader(yamlPath);
        var workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);

        this.VerifyShape(workflow, catalogResult.ExpectedExecutorCount, yamlPath);

        var run = await InProcessExecution.RunStreamingAsync(workflow, input).ConfigureAwait(false);

        var lastOutput = string.Empty;
        await foreach (var evt in run.WatchStreamAsync().ConfigureAwait(false))
        {
            switch (evt)
            {
                // AgentResponseUpdateEvent derives from WorkflowOutputEvent — it must be matched first,
                // otherwise the output branch swallows every streaming chunk.
                case AgentResponseUpdateEvent update:
                    Console.Write(update.Update.Text);
                    break;

                case MessageActivityEvent activity:
                    Console.WriteLine(activity.Data);
                    break;

                case RequestInfoEvent request:
                    await this.requestHandler
                        .HandleAsync(run, request, this.functions, cancellationToken)
                        .ConfigureAwait(false);
                    break;

                case WorkflowOutputEvent output:
                    lastOutput = output.Data?.ToString() ?? string.Empty;
                    break;

                case ExecutorFailedEvent failed:
                    this.logger.LogError("Executor {ExecutorId} failed: {Data}", failed.ExecutorId, failed.Data);
                    break;

                case WorkflowErrorEvent error:
                    // Exception is nullable by contract. `throw error.Exception` would compile
                    // to `throw null` and surface a bare NullReferenceException exactly where
                    // the user needs to learn why the workflow died.
                    this.logger.LogError(error.Exception, "Workflow failed: {Data}", error.Data);
                    throw error.Exception
                        ?? new InvalidOperationException(
                            $"Workflow failed with no exception attached. Event data: {error.Data}");
            }
        }

        return lastOutput;
    }

    private void VerifyShape(Workflow workflow, int expected, string yamlPath)
    {
        var executors = workflow.ReflectExecutors();
        this.logger.LogInformation(
            "Built {Path}: {Count} executors [{Ids}]",
            yamlPath, executors.Count, string.Join(", ", executors.Keys.OrderBy(x => x)));

        // A missing count must fail loudly rather than skip the check: this comparison is the
        // only thing standing between a malformed YAML file and a silently degenerate graph.
        if (expected <= 0)
        {
            throw new WorkflowSchemaException(
                $"Workflow '{yamlPath}' declares no expectedExecutorCount in its agents sidecar. " +
                "Without it the degeneration guard is disabled.");
        }

        if (executors.Count != expected)
        {
            throw new WorkflowSchemaException(
                $"Workflow '{yamlPath}' degenerated: expected {expected} executors, got {executors.Count}. " +
                $"Ids: {string.Join(", ", executors.Keys.OrderBy(x => x))}. " +
                "The engine ignores unrecognised YAML keys silently — check the file against the cookbook.");
        }
    }
}
