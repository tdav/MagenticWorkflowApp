using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Observability;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Declarative;

public sealed class WorkflowRunner
{
    private readonly AgentCatalog catalog;
    private readonly IHostFunctionRegistry functions;
    private readonly RequestInfoHandler requestHandler;
    private readonly IMcpToolHandler mcpToolHandler;
    private readonly IAgentCatalogAccessor catalogAccessor;
    private readonly IAgentActivityLogger activityLogger;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<WorkflowRunner> logger;

    public WorkflowRunner(
        AgentCatalog catalog,
        IHostFunctionRegistry functions,
        RequestInfoHandler requestHandler,
        IMcpToolHandler mcpToolHandler,
        IAgentCatalogAccessor catalogAccessor,
        IAgentActivityLogger activityLogger,
        ILoggerFactory loggerFactory)
    {
        this.catalog = catalog;
        this.functions = functions;
        this.requestHandler = requestHandler;
        this.mcpToolHandler = mcpToolHandler;
        this.catalogAccessor = catalogAccessor;
        this.activityLogger = activityLogger;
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

        await using var run = await InProcessExecution
            .RunStreamingAsync(workflow, input, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // The declarative engine drives one action after another along the YAML graph's edges — there
        // is no top-level construct that puts two agents "in flight" at once (fan-out concurrency runs
        // inside ConcurrentFunction/MagenticFunction's own nested event loop, invisible to this one).
        // Concurrent-mode rendering therefore never applies here.
        this.activityLogger.SetWorkflowMode(WorkflowDisplayMode.Sequential);

        var lastOutput = string.Empty;
        await foreach (var evt in run.WatchStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            switch (evt)
            {
                // AgentResponseUpdateEvent derives from WorkflowOutputEvent — it must be matched first,
                // otherwise the output branch swallows every streaming chunk. OnChunk lazily opens the
                // turn (span + banner) on its first call, so no separate OnTurnStarted call is needed.
                case AgentResponseUpdateEvent update:
                    this.activityLogger.OnChunk(
                        update.Update?.AuthorName ?? update.ExecutorId ?? "?",
                        update.Update?.Text ?? string.Empty);
                    break;

                // AgentResponseEvent also derives from WorkflowOutputEvent and must precede the generic
                // case below for the same reason. It carries the turn's aggregated text and closes out
                // the span/metrics OnChunk opened; any FunctionCallContent in the response messages is
                // reported the same way MagenticWorkflowApp.Services.Executors.AgentTeamBuilder (V1) did
                // — same nullable shape (Response and Response.Messages are both nullable on this SDK
                // version), so the null-conditional chain mirrors that file exactly.
                case AgentResponseEvent response:
                    var agentName = response.ExecutorId ?? "?";
                    this.activityLogger.OnTurnCompleted(agentName, response.Response?.Text);
                    if (response.Response?.Messages is { } messages)
                    {
                        foreach (var message in messages)
                        {
                            foreach (var call in message.Contents.OfType<FunctionCallContent>())
                            {
                                this.activityLogger.OnToolCall(
                                    agentName,
                                    call.Name,
                                    call.Arguments is null ? null : System.Text.Json.JsonSerializer.Serialize(call.Arguments));
                            }
                        }
                    }

                    break;

                // MessageActivityEvent carries a SendActivity action's text — by the YAML conversion
                // rules (docs/superpowers/plans/.../Tasks 11-17) that action is always the last one in
                // a chain, so it plays the exact role V1's WorkflowOutputEvent → OnWorkflowOutput did:
                // the human-facing result banner. The generic WorkflowOutputEvent case below deliberately
                // does NOT also call OnWorkflowOutput — it fires once per action's output across the
                // whole graph, not just the final one, and would print a "FINAL RESULT" banner for
                // every intermediate step.
                case MessageActivityEvent activity:
                    var activityText = activity.Data?.ToString() ?? string.Empty;
                    this.activityLogger.OnWorkflowOutput(activityText);

                    // All eleven converted workflows end in SendActivity, not a raw WorkflowOutputEvent,
                    // so this is the value RunAsync must hand back to Program.cs's final
                    // Console.WriteLine(result) — without it, the return value stays empty and the text
                    // is visible only because the activity logger already printed it separately above.
                    // A graph can contain more than one SendActivity (see TestData/two-say.yaml); the
                    // last one to fire wins, mirroring the single "FINAL RESULT" banner V1 printed once
                    // per run.
                    lastOutput = activityText;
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
                    this.activityLogger.OnExecutorFailed(
                        failed.ExecutorId ?? "?",
                        failed.Data as Exception ?? new InvalidOperationException(
                            $"Executor '{failed.ExecutorId}' failed. Data: {failed.Data}"));
                    break;

                case WorkflowErrorEvent error:
                    // Exception is nullable by contract. `throw error.Exception` would compile
                    // to `throw null` and surface a bare NullReferenceException exactly where
                    // the user needs to learn why the workflow died.
                    var workflowException = error.Exception
                        ?? new InvalidOperationException(
                            $"Workflow failed with no exception attached. Event data: {error.Data}");
                    this.activityLogger.OnWorkflowError(workflowException);
                    throw workflowException;
            }
        }

        // StreamingRun.WatchStreamAsync(CancellationToken) (SDK 1.13.0 XML docs): "If cancellation
        // is requested, the stream will end and no further events will be yielded, but this will
        // not cancel the workflow execution." The foreach above therefore ends silently on
        // cancellation instead of throwing — recheck the token here so a cancelled run surfaces as
        // OperationCanceledException instead of returning as if it had completed normally.
        cancellationToken.ThrowIfCancellationRequested();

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
