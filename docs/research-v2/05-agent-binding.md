# 05. Связывание декларативного workflow с конкретными агентами (Agent Framework 1.13.0)

Дата: 2026-08-06. Исследование, изменений в проекте нет.

## TL;DR — ответ на главный вопрос

**ДА, технически можно** скормить декларативному движку агента поверх Ollama `IChatClient` без Azure Foundry —
но **не «зарегистрировав `AIAgent`»**, а **написав свою реализацию абстрактного класса
`Microsoft.Agents.AI.Workflows.Declarative.ResponseAgentProvider`** (5 абстрактных методов).
Хардкодной зависимости от Azure/Foundry в пакете `Microsoft.Agents.AI.Workflows.Declarative` **нет**:
в nuspec ни одного `Azure.*` пакета, в контракте провайдера ни одного Azure-типа.

**НО** Microsoft явно пишет в XML-doc, что этот сценарий «currently not supported» — контракт заточен под
OpenAI Responses API (см. §3, дословная цитата). Это не блокер компиляции, это заявленный риск:
семантику `conversationId` (серверное хранение переписки) придётся эмулировать самому.

---

## 0. Источники

| Метка | Что |
|---|---|
| `[XML]` | `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative\1.13.0\lib\net10.0\Microsoft.Agents.AI.Workflows.Declarative.xml` |
| `[REFL]` | Рефлексия по `Microsoft.Agents.AI.dll`, `Microsoft.Agents.AI.Abstractions.dll`, `Microsoft.Agents.AI.Workflows.dll`, `Microsoft.Agents.AI.Workflows.Declarative.dll` (все 1.13.0, `lib\net10.0`) через `MetadataLoadContext` |
| `[NUSPEC]` | `microsoft.agents.ai.workflows.declarative.nuspec` 1.13.0 |
| `[LEARN]` | https://learn.microsoft.com/en-us/agent-framework/workflows/declarative |
| `[GH]` | https://github.com/microsoft/agent-framework/tree/main/dotnet/samples/03-workflows/Declarative |
| `[NUGET]` | https://azuresearch-usnc.nuget.org/query?q=Microsoft.Agents.AI.Workflows.Declarative |

Замечание по версиям: локально установлен **1.13.0**, на nuget.org последняя стабильная — **1.17.0** `[NUGET]`.
Сигнатуры ниже относятся к 1.13.0.

---

## 1. Базовый тип агента

### 1.1 `AIAgent` — абстрактный класс (не интерфейс) `[REFL]`

Сборка `Microsoft.Agents.AI.Abstractions.dll`, namespace `Microsoft.Agents.AI`.

```csharp
public abstract class AIAgent
{
    protected AIAgent();

    public string Id { get; }
    protected virtual string IdCore { get; }
    public virtual string? Name { get; }
    public virtual string? Description { get; }
    public static AgentRunContext? CurrentRunContext { get; set; }

    public virtual object? GetService(Type serviceType, object? serviceKey = null);
    public TService? GetService<TService>(object? serviceKey = null);

    public ValueTask<AgentSession> CreateSessionAsync(CancellationToken cancellationToken = default);
    protected abstract ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default);

    public ValueTask<JsonElement> SerializeSessionAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default);
    protected abstract ValueTask<JsonElement> SerializeSessionCoreAsync(AgentSession session, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default);

    public ValueTask<AgentSession> DeserializeSessionAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default);
    protected abstract ValueTask<AgentSession> DeserializeSessionCoreAsync(JsonElement serializedState, JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default);

    public Task<AgentResponse> RunAsync(AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);
    public Task<AgentResponse> RunAsync(string message, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);
    public Task<AgentResponse> RunAsync(ChatMessage message, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);
    public Task<AgentResponse> RunAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);
    protected abstract Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);

    public IAsyncEnumerable<AgentResponseUpdate> RunStreamingAsync(/* те же 4 перегрузки */);
    protected abstract IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default);

    public Task<AgentResponse<T>> RunAsync<T>(/* 4 перегрузки с JsonSerializerOptions */);
}
```

Обратите внимание на смену терминологии в 1.x: **`AgentSession`**, а не `AgentThread`; **`AgentResponse`**,
а не `AgentRunResponse`.

### 1.2 Создание агента из `IChatClient`

**ВАЖНО: метода-расширения `CreateAIAgent(...)` в 1.13.0 НЕТ.** Он называется **`AsAIAgent`** `[REFL]`:

```csharp
// namespace Microsoft.Extensions.AI, сборка Microsoft.Agents.AI.dll
public static class ChatClientExtensions
{
    public static ChatClientAgent AsAIAgent(
        this IChatClient chatClient,
        string? instructions = null,
        string? name = null,
        string? description = null,
        IList<AITool>? tools = null,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null);

    public static ChatClientAgent AsAIAgent(
        this IChatClient chatClient,
        ChatClientAgentOptions options,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null);
}
```

### 1.3 `ChatClientAgent` `[REFL]`

```csharp
// namespace Microsoft.Agents.AI, сборка Microsoft.Agents.AI.dll
public sealed class ChatClientAgent : AIAgent
{
    public ChatClientAgent(
        IChatClient chatClient,
        string? instructions = null,
        string? name = null,
        string? description = null,
        IList<AITool>? tools = null,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null);

    public ChatClientAgent(
        IChatClient chatClient,
        ChatClientAgentOptions options,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null);

    public IChatClient ChatClient { get; }
    public ChatHistoryProvider? ChatHistoryProvider { get; set; }
    public IReadOnlyList<AIContextProvider> AIContextProviders { get; }
    public override string? Name { get; }
    public override string? Description { get; }
    public string? Instructions { get; }

    public ValueTask<AgentSession> CreateSessionAsync(string conversationId, CancellationToken cancellationToken = default);
    // + RunAsync/RunStreamingAsync перегрузки с ChatClientAgentRunOptions
}
```

### 1.4 `ChatClientAgentOptions` — полный список свойств `[REFL]`

```csharp
public sealed class ChatClientAgentOptions
{
    public ChatClientAgentOptions();

    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public ChatOptions? ChatOptions { get; set; }              // здесь Instructions, Tools, Temperature и т.д.
    public ChatHistoryProvider? ChatHistoryProvider { get; set; }
    public IEnumerable<AIContextProvider>? AIContextProviders { get; set; }
    public bool UseProvidedChatClientAsIs { get; set; }
    public bool ClearOnChatHistoryProviderConflict { get; set; }
    public bool ThrowOnChatHistoryProviderConflict { get; set; }
    public bool RequirePerServiceCallChatHistoryPersistence { get; set; }
    public bool EnableMessageInjection { get; set; }
    public bool EnableNonApprovalRequiredFunctionBypassing { get; set; }

    public ChatClientAgentOptions Clone();
}
```

Отдельного свойства `Instructions` у `ChatClientAgentOptions` **нет** — инструкции задаются либо через
параметр ctor `instructions`, либо через `ChatOptions.Instructions`.

Смежные типы `[REFL]`:

```csharp
public sealed class ChatClientAgentRunOptions : AgentRunOptions
{
    public ChatClientAgentRunOptions(ChatOptions? chatOptions = null);
    public ChatOptions? ChatOptions { get; set; }
    public Func<IChatClient, IChatClient>? ChatClientFactory { get; set; }   // per-run декорирование клиента
    public override AgentRunOptions Clone();
}

public sealed class ChatClientAgentSession : AgentSession
{
    public string? ConversationId { get; set; }
}
```

---

## 2. Как декларативный движок резолвит агента, названного в YAML — КЛЮЧЕВОЙ ОТВЕТ

### 2.1 Точка входа: `DeclarativeWorkflowOptions.AgentProvider`

Никакого `IAgentProvider`, `WorkflowAgentProvider` или делегата в 1.13.0 **нет**
(проверено: строка `WorkflowAgentProvider` не встречается ни в XML-doc, ни в бинарниках пакета).

Единственная точка привязки — **абстрактный класс `ResponseAgentProvider`**, передаваемый в ctor опций `[REFL]`:

```csharp
// namespace Microsoft.Agents.AI.Workflows.Declarative
public sealed class DeclarativeWorkflowOptions
{
    public DeclarativeWorkflowOptions(ResponseAgentProvider agentProvider);

    public ResponseAgentProvider AgentProvider { get; }        // только get — задаётся в ctor
    public IMcpToolHandler? McpToolHandler { get; set; }
    public IHttpRequestHandler? HttpRequestHandler { get; set; }
    public IConfiguration? Configuration { get; set; }
    public string? ConversationId { get; set; }
    public int? MaximumCallDepth { get; set; }
    public int? MaximumExpressionLength { get; set; }
    public ILoggerFactory? LoggerFactory { get; set; }
    public Action<WorkflowTelemetryOptions>? ConfigureTelemetry { get; set; }
    public ActivitySource? TelemetryActivitySource { get; set; }
}
```

XML-doc `[XML]` (строки 865-869): `"Defines the agent provider."` — лаконично.

### 2.2 Контракт `ResponseAgentProvider` — 5 абстрактных членов `[REFL]`

```csharp
// namespace Microsoft.Agents.AI.Workflows.Declarative
public abstract class ResponseAgentProvider
{
    protected ResponseAgentProvider();

    public IEnumerable<AIFunction>? Functions { get; set; }
    public bool AllowConcurrentInvocation { get; set; }
    public bool AllowMultipleToolCalls { get; set; }

    public abstract Task<string> CreateConversationAsync(
        CancellationToken cancellationToken = default);

    public abstract Task<ChatMessage> CreateMessageAsync(
        string conversationId,
        ChatMessage conversationMessage,
        CancellationToken cancellationToken = default);

    public abstract Task<ChatMessage> GetMessageAsync(
        string conversationId,
        string messageId,
        CancellationToken cancellationToken = default);

    public abstract IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId,
        string? agentVersion,
        string? conversationId,
        IEnumerable<ChatMessage> messages,
        IDictionary<string, object?>? inputArguments,
        CancellationToken cancellationToken = default);

    public abstract IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId,
        int? limit = null,
        string? after = null,
        string? before = null,
        bool newestFirst = false,
        CancellationToken cancellationToken = default);

    protected static JsonNode? ConvertDictionaryToJson(IDictionary<string, object?> inputArguments);
}
```

Цитаты из XML-doc `[XML]`:

- Тип (стр. 2133-2136): *«Defines contract used by declarative workflow actions to invoke and manipulate
  agents and conversations.»*
- `InvokeAgentAsync` (стр. 2211-2222): *«Asynchronously retrieves an AI agent by its unique identifier.»*,
  `agentId` — *«The unique identifier of the AI agent to retrieve. Cannot be null or empty.»*,
  возвращает *«Asynchronous set of `AgentResponseUpdate`»*.
- `Functions` (стр. 2144-2153): *«Gets or sets a collection of additional tools an agent is able to
  automatically invoke. If an agent is configured with a function tool that is not available, a `RequestPort`
  is executed that provides an `ExternalInputRequest` that describes the function calls requested.»*
- `CreateConversationAsync` (стр. 2187-2192): *«Asynchronously creates a new conversation and returns its
  unique identifier.»*

### 2.3 Цепочка «имя в YAML → вызов провайдера»

1. YAML-действие `[LEARN]`:
   ```yaml
   - kind: InvokeAzureAgent
     id: call_assistant
     agent:
       name: AssistantAgent          # ← обязательное поле, "Name of the registered agent"
     conversationId: =System.ConversationId
     input:
       messages: =Local.userMessage
       arguments: { topic: =Local.topic }
     output:
       responseObject: Local.Result
       messages: Local.Messages
       autoSend: true
   ```
2. Билдер создаёт исполнителя, наследника `Kit.AgentExecutor` `[REFL]`:
   ```csharp
   // namespace Microsoft.Agents.AI.Workflows.Declarative.Kit
   public abstract class AgentExecutor : ActionExecutor
   {
       protected AgentExecutor(string id, FormulaSession session, ResponseAgentProvider agentProvider);

       protected ValueTask<AgentResponse> InvokeAgentAsync(
           IWorkflowContext context,
           string agentName,
           string conversationId,
           bool autoSend,
           IEnumerable<ChatMessage>? inputMessages = null,
           CancellationToken cancellationToken = default);
   }
   ```
   XML-doc `[XML]` стр. 1564-1574: *«Invokes an agent using the provided `ResponseAgentProvider`»*,
   `agentName` — *«The name or identifier of the agent»*, `agentProvider` — *«Provider for accessing and
   manipulating agents and conversations.»*
3. `AgentExecutor.InvokeAgentAsync` вызывает `ResponseAgentProvider.InvokeAgentAsync(agentId: agentName, ...)`.

**Вывод:** резолв по имени полностью на вашей стороне — движок просто передаёт строку `agent.name`
в ваш `InvokeAgentAsync`. Словарь `Dictionary<string, AIAgent>` внутри своего провайдера закрывает вопрос.

---

## 3. Жёсткая привязка к Azure AI Foundry?

### 3.1 На уровне сборки и зависимостей — привязки НЕТ

- `[NUSPEC]` `Microsoft.Agents.AI.Workflows.Declarative` 1.13.0 зависит только от:
  `Microsoft.Agents.AI.Workflows`, `Microsoft.Agents.ObjectModel(.Json/.PowerFx)`, `Microsoft.Extensions.*`,
  `Microsoft.PowerFx.Interpreter`, `System.*`, `Microsoft.Bcl.*`.
  **Ни одного пакета `Azure.*`, `Azure.AI.Projects`, `Azure.AI.Agents.Persistent`.**
- Строка `PersistentAgentsClient` в бинарнике/XML пакета **не встречается**.
- Ни один тип в контракте `ResponseAgentProvider` не относится к Azure —
  только `string`, `ChatMessage`, `AgentResponseUpdate`, `AIFunction`.
- Поиск по всему локальному кешу NuGet: `ResponseAgentProvider` упоминается **только** в
  `microsoft.agents.ai.workflows.declarative`. Готовой реализации в других установленных пакетах нет.

### 3.2 На уровне намерения Microsoft — привязка ЕСТЬ, и заявлена явно

Дословная цитата `[XML]`, `<remarks>` типа `ResponseAgentProvider`, строки 2137-2142:

> The shape of this provider contract is very much opinionated around patterns that exist in the Open AI
> Responses API. In addition to direct usage of the Responses API, Foundry V2 agents are supported as they
> are fundamentally based on the Open AI Responses API. **Using other `AIAgent` or `ChatClientAgent` patterns
> that are not based on the Response API is currently not supported.**

Косвенные подтверждения:
- Единственное агентное YAML-действие называется `InvokeAzureAgent` (*«Invokes a Foundry agent»*) `[LEARN]`.
- Штатная реализация — `sealed class AzureAgentProvider : ResponseAgentProvider`, живёт в **отдельном** пакете
  `Microsoft.Agents.AI.Workflows.Declarative.AzureAI` (веб-поиск по Learn API reference).
  Использование `[LEARN]`:
  ```csharp
  AzureAgentProvider agentProvider = new(new Uri(foundryEndpoint), new DefaultAzureCredential());
  ```
- Все C#-сэмплы в `dotnet/samples/03-workflows/Declarative` требуют Microsoft Foundry Project `[GH]`
  (README: *«These samples must be configured to create and use agents your Microsoft Foundry Project»*).

### 3.3 Что это значит практически

Можно наследовать `ResponseAgentProvider` и внутри держать словарь `AIAgent`-ов поверх Ollama.
Реализовать придётся:

| Метод | Что делать без Responses API |
|---|---|
| `CreateConversationAsync` | вернуть свежий GUID и завести локальный `List<ChatMessage>` |
| `CreateMessageAsync` | дописать сообщение в локальный список, вернуть его же (проставив `MessageId`) |
| `GetMessageAsync` / `GetMessagesAsync` | чтение из локального списка |
| `InvokeAgentAsync` | найти `AIAgent` по `agentId`, вызвать `RunStreamingAsync(messages, session)` и отдать `AgentResponseUpdate` |

Риски: `agentVersion` и `inputArguments` игнорируются; серверные `MessageId` и non-text content
(`HostedFileContent` и т.п.) не появятся — XML-doc в `Kit` явно рассчитывает на то, что сервис
возвращает обогащённое сообщение (стр. 1217-1235). Плюс контракт может поменяться:
это `experimental`-поверхность, версии выходят каждые пару недель (1.13 → 1.17 за короткий срок).

### 3.4 Альтернатива без декларативного YAML

Если YAML не догма, `AIAgent` привязывается к workflow напрямую, без всякого провайдера `[REFL]`:

```csharp
// namespace Microsoft.Agents.AI.Workflows
public static class AgentWorkflowBuilder
{
    public static Workflow BuildSequential(IEnumerable<AIAgent> agents);
    public static Workflow BuildSequential(string workflowName, IEnumerable<AIAgent> agents);
    public static Workflow BuildSequential(bool chainOnlyAgentResponses, IEnumerable<AIAgent> agents);
    public static Workflow BuildConcurrent(IEnumerable<AIAgent> agents, Func<IList<List<ChatMessage>>, List<ChatMessage>>? aggregator = null);
    public static HandoffWorkflowBuilder CreateHandoffBuilderWith(AIAgent initialAgent);
    public static GroupChatWorkflowBuilder CreateGroupChatBuilderWith(Func<IReadOnlyList<AIAgent>, GroupChatManager> managerFactory);
    public static SequentialWorkflowBuilder CreateSequentialBuilderWith(IEnumerable<AIAgent> agents);
    public static ConcurrentWorkflowBuilder CreateConcurrentBuilderWith(IEnumerable<AIAgent> agents);
    public static MagenticWorkflowBuilder CreateMagenticBuilderWith(AIAgent managerAgent);

    public static ExecutorBinding BindAsExecutor(AIAgent agent, AIAgentHostOptions? options = null);
    public static ExecutorBinding BindAsExecutor(AIAgent agent, bool emitEvents);
    public static ExecutorBinding BindAsExecutor(RequestPort port, bool allowWrappedRequests = false);
}

public class AIAgentBinding : ExecutorBinding
{
    public AIAgentBinding(AIAgent Agent, AIAgentHostOptions? Options = null);
    public AIAgentBinding(AIAgent agent, bool emitEvents = false);
    public AIAgent Agent { get; set; }
    public AIAgentHostOptions Options { get; set; }
}

public sealed class AIAgentHostOptions
{
    public bool? EmitAgentUpdateEvents { get; set; }
    public bool EmitAgentResponseEvents { get; set; }
    public bool InterceptUserInputRequests { get; set; }
}
```

Здесь `AIAgent` (в т.ч. `ollamaChatClient.AsAIAgent(...)`) кладётся в граф напрямую, никакого Foundry.
Это низкорисковый путь: свой JSON-загрузчик → `WorkflowBuilder`/`AgentWorkflowBuilder`.

---

## 4. Сборка и запуск workflow

### 4.1 Построение из YAML `[REFL]`

```csharp
// namespace Microsoft.Agents.AI.Workflows.Declarative
public static class DeclarativeWorkflowBuilder
{
    public static Workflow Build<TInput>(
        string workflowFile,
        DeclarativeWorkflowOptions options,
        Func<TInput, ChatMessage>? inputTransform = null);

    public static Workflow Build<TInput>(
        TextReader yamlReader,
        DeclarativeWorkflowOptions options,
        Func<TInput, ChatMessage>? inputTransform = null);

    public static ChatMessage DefaultTransform(object message);
}
```

XML-doc `[XML]` стр. 474-485: *«Builds a workflow from the provided YAML definition… The returned workflow's
root executor accepts `TInput`, `ChatMessage`, `IEnumerable<ChatMessage>`…»*.
`DefaultTransform` — *«Transforms the input message into a `ChatMessage` based on `Object.ToString`.
Also performs pass-through for `ChatMessage` input.»*

### 4.2 Запуск `[REFL]`

```csharp
// namespace Microsoft.Agents.AI.Workflows
public static class InProcessExecution
{
    public static InProcessExecutionEnvironment Default { get; }
    public static InProcessExecutionEnvironment OffThread { get; }
    public static InProcessExecutionEnvironment Concurrent { get; }
    public static InProcessExecutionEnvironment Lockstep { get; }

    public static ValueTask<StreamingRun> RunStreamingAsync<TInput>(Workflow workflow, TInput input, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> RunStreamingAsync<TInput>(Workflow workflow, TInput input, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> OpenStreamingAsync(Workflow workflow, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> OpenStreamingAsync(Workflow workflow, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> ResumeStreamingAsync(Workflow workflow, CheckpointInfo fromCheckpoint, CheckpointManager checkpointManager, CancellationToken cancellationToken = default);

    public static ValueTask<Run> RunAsync<TInput>(Workflow workflow, TInput input, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<Run> RunAsync<TInput>(Workflow workflow, TInput input, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<Run> ResumeAsync(Workflow workflow, CheckpointInfo fromCheckpoint, CheckpointManager checkpointManager, CancellationToken cancellationToken = default);
}
```

**Метода `StreamAsync` в 1.13.0 нет** — актуальные имена `RunStreamingAsync` / `OpenStreamingAsync` /
`ResumeStreamingAsync`.

```csharp
public sealed class StreamingRun : CheckpointableRunBase, IAsyncDisposable
{
    public string SessionId { get; }
    public ValueTask<RunStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    public ValueTask SendResponseAsync(ExternalResponse response);
    public ValueTask<bool> TrySendMessageAsync<TMessage>(TMessage message);
    public IAsyncEnumerable<WorkflowEvent> WatchStreamAsync(CancellationToken cancellationToken = default);
    public ValueTask CancelRunAsync();
    public ValueTask DisposeAsync();
}

public sealed class Run : CheckpointableRunBase, IAsyncDisposable
{
    public string SessionId { get; }
    public IEnumerable<WorkflowEvent> OutgoingEvents { get; }
    public int NewEventCount { get; }
    public IEnumerable<WorkflowEvent> NewEvents { get; }
    public ValueTask<RunStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    public ValueTask<bool> ResumeAsync(IEnumerable<ExternalResponse> responses, CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}

public enum RunStatus { NotStarted, Idle, PendingRequests, Ended, Running }

public static class StreamingRunExtensions
{
    public static ValueTask RunToCompletionAsync(this StreamingRun handle,
        Func<WorkflowEvent, ExternalResponse?>? eventCallback = null,
        CancellationToken cancellationToken = default);
}
```

### 4.3 События `[REFL]`

Базовый тип:

```csharp
public class WorkflowEvent
{
    public WorkflowEvent(object? data = null);
    public object? Data { get; }
    public override string ToString();
}
```

**Типа `AgentRunUpdateEvent` в 1.13.0 НЕ СУЩЕСТВУЕТ** — он назывался так в ранних preview.
Актуальные наследники:

| Тип | Базовый | Ключевые члены |
|---|---|---|
| `WorkflowStartedEvent` | `WorkflowEvent` | `.ctor(object? message = null)` |
| `WorkflowOutputEvent` | `WorkflowEvent` | `ExecutorId`, `SourceId`, `Tags`, `HasTag(OutputTag)`, `Is<T>()`, `Is<T>(out T)`, `As<T>()`, `IsType(Type)`, `AsType(Type)` |
| `AgentResponseEvent` | `WorkflowOutputEvent` | `AgentResponse Response { get; }` |
| `AgentResponseUpdateEvent` | `WorkflowOutputEvent` | `AgentResponseUpdate Update { get; }`, `AgentResponse AsResponse()` |
| `ExecutorEvent` | `WorkflowEvent` | `string ExecutorId { get; }` |
| `ExecutorInvokedEvent` / `ExecutorCompletedEvent` | `ExecutorEvent` | `.ctor(string executorId, object? result)` |
| `ExecutorFailedEvent` | `ExecutorEvent` | `Exception Data { get; }` |
| `SuperStepEvent` → `SuperStepStartedEvent` / `SuperStepCompletedEvent` | `WorkflowEvent` | у Completed — `CompletionInfo?.Checkpoint` |
| `RequestInfoEvent` | `WorkflowEvent` | `ExternalRequest Request { get; }` |
| `WorkflowErrorEvent`, `WorkflowWarningEvent`, `SubworkflowErrorEvent`, `SubworkflowWarningEvent` | | |
| `ConversationUpdateEvent` (Declarative) | `WorkflowEvent` | `string ConversationId { get; }`, `bool IsWorkflow { get; set; }` |
| `DeclarativeActionInvokedEvent` / `DeclarativeActionCompletedEvent` | `WorkflowEvent` | `ActionId`, `ActionType`, `ParentActionId`, `PriorActionId` |
| `MessageActivityEvent` (Declarative) | `WorkflowEvent` | `string Message { get; }` — результат `SendActivity` |

Плюс `WorkflowOutputEventExtensions.IsIntermediate(this WorkflowOutputEvent evt)`.

### 4.4 Минимальный цикл по событиям `[LEARN]` + `[REFL]`

```csharp
Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(workflowPath, options);

CheckpointManager checkpointManager = CheckpointManager.CreateInMemory();

StreamingRun run = await InProcessExecution
    .RunStreamingAsync(workflow, "Alice", checkpointManager)
    .ConfigureAwait(false);

await foreach (WorkflowEvent workflowEvent in run.WatchStreamAsync().ConfigureAwait(false))
{
    switch (workflowEvent)
    {
        case MessageActivityEvent activity:
            Console.WriteLine($"Message: {activity.Message}");
            break;

        case AgentResponseUpdateEvent streamEvent:
            Console.Write(streamEvent.Update.Text);            // потоковый текст
            break;

        case RequestInfoEvent request:                          // human-in-the-loop
            ExternalResponse response = request.Request.CreateResponse("да");
            await run.SendResponseAsync(response).ConfigureAwait(false);
            break;

        case WorkflowOutputEvent output:
            Console.WriteLine($"OUTPUT: {output.Data}");
            break;

        case ExecutorFailedEvent failed:
            Console.WriteLine($"FAILED {failed.ExecutorId}: {failed.Data.Message}");
            break;
    }
}
```

---

## 5. Вход и выход

**Вход.** Тип входа задаётся генерик-параметром `Build<TInput>(...)` и передаётся в
`InProcessExecution.RunStreamingAsync(workflow, input, ...)`.
Корневой исполнитель принимает `TInput`, `ChatMessage` или `IEnumerable<ChatMessage>` `[XML]` стр. 483-485.
Преобразование `TInput → ChatMessage` — через `inputTransform`; по умолчанию `DefaultTransform`
(`ToString()`, с pass-through для `ChatMessage`).

**Выход.** Три способа:
1. Стриминг: `StreamingRun.WatchStreamAsync()` → ловить `WorkflowOutputEvent` / `AgentResponseEvent`
   (`.Data`, `.As<T>()`, `.Response`).
2. Батч: `Run.NewEvents` / `Run.OutgoingEvents` после `InProcessExecution.RunAsync(...)`.
3. Из workflow-кода: `IWorkflowContext.YieldOutputAsync(object output, CancellationToken)`.

Дополнительно `WorkflowHostingExtensions.AsAIAgent(this Workflow workflow, string? id = null, string? name = null,
string? description = null, IWorkflowExecutionEnvironment? executionEnvironment = null,
bool includeExceptionDetails = false, bool includeWorkflowOutputsInResponse = false)` — обёртка всего
workflow в `AIAgent` `[REFL]`.

---

## 6. Checkpoint / state

Есть, полноценно `[REFL]` + `[LEARN]`.

```csharp
// namespace Microsoft.Agents.AI.Workflows
public sealed class CheckpointManager : ICheckpointManager
{
    public static CheckpointManager Default { get; }
    public static CheckpointManager CreateInMemory();
    public static CheckpointManager CreateJson(ICheckpointStore<JsonElement> store, JsonSerializerOptions? customOptions = null);
}

public sealed class CheckpointInfo : IEquatable<CheckpointInfo>
{
    public string SessionId { get; }
    public string CheckpointId { get; }
}

public abstract class CheckpointableRunBase   // базовый для Run и StreamingRun
{
    public bool IsCheckpointingEnabled { get; }
    public IReadOnlyList<CheckpointInfo> Checkpoints { get; }
    public CheckpointInfo? LastCheckpoint { get; }
    public ValueTask RestoreCheckpointAsync(CheckpointInfo checkpointInfo, CancellationToken cancellationToken = default);
}

public sealed class InProcessExecutionEnvironment : IWorkflowExecutionEnvironment
{
    public bool IsCheckpointingEnabled { get; }
    public InProcessExecutionEnvironment WithCheckpointing(CheckpointManager checkpointManager);
    // OpenStreamingAsync / RunStreamingAsync / RunAsync / ResumeStreamingAsync / ResumeAsync
}
```

Сохранение и возобновление `[LEARN]`:

```csharp
CheckpointInfo? lastCheckpoint = null;
await foreach (WorkflowEvent e in run.WatchStreamAsync())
{
    if (e is SuperStepCompletedEvent checkpointEvent)
    {
        lastCheckpoint = checkpointEvent.CompletionInfo?.Checkpoint;
    }
}

StreamingRun resumed = await InProcessExecution.ResumeStreamingAsync(
    workflow, lastCheckpoint!, checkpointManager);
```

AOT/trim `[LEARN]`: при `PublishAot=true` или
`JsonSerializerIsReflectionEnabledByDefault=false` дефолтный `CheckpointManager.CreateJson(store)` падает.
Пакет поставляет source-generated опции:

```csharp
CheckpointManager checkpointManager = CheckpointManager.CreateJson(
    store, DeclarativeWorkflowJsonOptions.Default);
```

Для своих типов: `new JsonSerializerOptions(DeclarativeWorkflowJsonOptions.Default)` +
`options.TypeInfoResolverChain.Add(MyAppJsonContext.Default)` + `MakeReadOnly()`.

Помимо чекпоинтов, состояние агента сериализуется отдельно:
`AIAgent.SerializeSessionAsync` / `DeserializeSessionAsync` (см. §1.1).

---

## 7. НЕ НАЙДЕНО

- `WorkflowAgentProvider`, `IAgentProvider` — таких типов в 1.13.0 нет.
- `CreateAIAgent(...)` — нет; актуальное имя `IChatClient.AsAIAgent(...)`.
- `AgentRunUpdateEvent` — нет; актуальное имя `AgentResponseUpdateEvent`.
- `InProcessExecution.StreamAsync` — нет; актуальные `RunStreamingAsync` / `OpenStreamingAsync`.
- Готовой реализации `ResponseAgentProvider` в локальном кеше NuGet нет ни в одном пакете, включая
  `Microsoft.Agents.AI.Foundry`, `...AzureAI.Persistent`, `...OpenAI`. `AzureAgentProvider` требует
  отдельного пакета `Microsoft.Agents.AI.Workflows.Declarative.AzureAI` (в кеше отсутствует; в кеше есть
  только старый preview `1.0.0-preview.251104.1` самого Declarative, где `AzureAgentProvider` ещё лежал внутри).
- Официального сэмпла или документа, показывающего декларативный workflow **без** Foundry, не найдено:
  все C#-сэмплы `03-workflows/Declarative` требуют Foundry Project.
- Полная сигнатура ctor `AzureAgentProvider` из первоисточника не проверена (пакет не установлен);
  из `[LEARN]` известен вызов `new AzureAgentProvider(new Uri(foundryEndpoint), new DefaultAzureCredential())`.

---

## 8. Практический вывод для нашего проекта

Два пути, оба без Azure:

**A. Свой `ResponseAgentProvider` поверх Ollama.** Даёт полный YAML-язык Foundry Workflow
(PowerFx-выражения, `If`/`Foreach`/`ConditionGroup`, human-in-the-loop, чекпоинты).
Цена: ~200-300 строк эмуляции conversation-store + официально «not supported» + риск слома контракта
между версиями (1.13 → 1.17 уже вышли).

**B. Код-first `AgentWorkflowBuilder` / `WorkflowBuilder` + свой JSON-загрузчик** (то, что уже есть в проекте).
`AIAgent` кладётся в граф напрямую через `BindAsExecutor(AIAgent, AIAgentHostOptions)`, никакого
провайдера и никакого Foundry. Меньше возможностей DSL, но нулевой риск.

Если декларативный YAML нужен ради самого YAML, а не ради совместимости с Foundry Studio, вариант B дешевле.
