# Реальный публичный API `Microsoft.Agents.AI.Workflows.Declarative` 1.13.0

Дата исследования: 2026-08-06. Ничего в проекте не менялось — только чтение артефактов.

## 0. Как получены факты

| Источник | Путь / URL |
|---|---|
| DLL (основной источник истины) | `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative\1.13.0\lib\net10.0\Microsoft.Agents.AI.Workflows.Declarative.dll` |
| XML-документация | `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative\1.13.0\lib\net10.0\Microsoft.Agents.AI.Workflows.Declarative.xml` |
| nuspec (зависимости) | `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative\1.13.0\microsoft.agents.ai.workflows.declarative.nuspec` |
| DLL runtime-пакета | `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows\1.13.0\lib\net10.0\Microsoft.Agents.AI.Workflows.dll` |
| Список версий | `https://api.nuget.org/v3-flatcontainer/microsoft.agents.ai.workflows.declarative/index.json` |

Публичная поверхность извлечена рефлексией (`Assembly.GetExportedTypes()` + `BindingFlags.DeclaredOnly`) во временном
консольном проекте в scratchpad-каталоге:
`C:\Users\admin\AppData\Local\Temp\claude\C--Works-AI-AiAgetnsWorkflowApp\775af879-f8fd-4f4d-a8e6-5a1930e72fa1\scratchpad\apidump\`
(файлы дампа: `api-declarative.txt`, `api-workflows.txt`, `api-om.txt`). Проект собран на `dotnet 10.0.302`.

**Важно про XML-документацию:** она содержит записи и для `internal`-типов. Ориентироваться на неё как на «список
публичного API» нельзя — сверялось рефлексией. Конкретные расхождения перечислены в разделе 9.

## 1. Версии пакета

В локальном кеше NuGet присутствуют две версии:
`1.0.0-preview.251104.1` и `1.13.0`
(`C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative\`).

На nuget.org (flat-container index, запрос выполнен реально) — 50 версий. Стабильные:
`1.9.0, 1.10.0, 1.11.0, 1.11.1, 1.12.0, 1.13.0, 1.14.0, 1.15.0, 1.16.0, 1.17.0`.

**1.13.0 — не последняя.** Актуальная на момент проверки — `1.17.0`. В кеше есть также
`Microsoft.Agents.AI.Workflows` версий `1.0.0-preview.251104.1, 1.3.0, 1.13.0, 1.15.0`.

TFM-ы в пакете: `net10.0`, `net9.0`, `net8.0`, `net472`, `netstandard2.0`.

### Зависимости (группа `net10.0` из nuspec)

```
Microsoft.Agents.AI.Workflows            1.13.0
Microsoft.Agents.ObjectModel             2026.2.4.1
Microsoft.Agents.ObjectModel.Json        2026.2.4.1
Microsoft.Agents.ObjectModel.PowerFx     2026.2.4.1
Microsoft.Extensions.Configuration       10.0.1
Microsoft.Extensions.Logging             10.0.1
Microsoft.PowerFx.Interpreter            1.8.1
System.CodeDom                           10.0.0
Microsoft.Bcl.AsyncInterfaces            10.0.9
Microsoft.Bcl.HashCode                   6.0.0
Microsoft.Extensions.AI                  10.6.0
Microsoft.Extensions.AI.Abstractions     10.6.0
Microsoft.Extensions.AI.Evaluation       10.6.0
Microsoft.Extensions.Compliance.Abstractions 10.5.0
Microsoft.Extensions.DependencyInjection 10.0.1
Microsoft.Extensions.DependencyInjection.Abstractions 10.0.9
Microsoft.Extensions.FileSystemGlobbing  10.0.6
Microsoft.Extensions.Logging.Abstractions 10.0.9
Microsoft.Extensions.VectorData.Abstractions 9.7.0
Microsoft.ML.Tokenizers                  2.0.0
OpenTelemetry.Api                        1.15.3
```

Практический вывод: YAML-парсер и объектная модель живут **не** в этом пакете, а в `Microsoft.Agents.ObjectModel`
(версионирование по дате — `2026.2.4.1`), выражения — PowerFx.

## 2. Содержимое пакета: встроенных схем НЕТ

Полный список файлов в `1.13.0` (кроме `lib/**`): `.nupkg.metadata`, `.signature.p7s`, `icon.png`,
`microsoft.agents.ai.workflows.declarative.nuspec`, `NUGET.md`, `*.nupkg`, `*.sha512`.

**НЕ НАЙДЕНО:** никаких `.json`/`.yaml`/`.schema`-файлов внутри пакета. JSON-схемы declarative-workflow в пакете нет.
`NUGET.md` — общий маркетинговый текст про Agent Framework, примеров кода не содержит.

## 3. Полный список публичных типов пакета (1.13.0)

Namespace `Microsoft.Agents.AI.Workflows.Declarative`:

- `ConversationUpdateEvent` (sealed, `: WorkflowEvent`)
- `DeclarativeActionCompletedEvent` (sealed, `: WorkflowEvent`)
- `DeclarativeActionInvokedEvent` (sealed, `: WorkflowEvent`)
- `MessageActivityEvent` (sealed, `: WorkflowEvent`)
- `DeclarativeWorkflowException` (`: Exception`)
- `DeclarativeActionException` (sealed, `: DeclarativeWorkflowException`)
- `DeclarativeModelException` (sealed, `: DeclarativeWorkflowException`)
- `DeclarativeWorkflowBuilder` (static) — **точка входа**
- `DeclarativeWorkflowOptions` (sealed)
- `DeclarativeWorkflowJsonOptions` (static)
- `ResponseAgentProvider` (abstract) — **провайдер агентов**
- `IHttpRequestHandler`, `DefaultHttpRequestHandler` (sealed), `HttpRequestInfo` (sealed), `HttpRequestResult` (sealed)
- `IMcpToolHandler`

Namespace `Microsoft.Agents.AI.Workflows.Declarative.Events`:

- `ExternalInputRequest` (sealed, `: IExternalRequestEnvelope`)
- `ExternalInputResponse` (sealed)

Namespace `Microsoft.Agents.AI.Workflows.Declarative.Kit`:

- `ActionExecutor` (abstract), `ActionExecutor<TMessage>` (abstract), `ActionExecutorResult` (sealed record)
- `AgentExecutor` (abstract), `RootExecutor<TInput>` (abstract)
- `DelegateAction<TMessage>` (delegate), `DelegateExecutor`, `DelegateExecutor<TMessage>`
- `FormulaSession` (abstract, без публичных членов кроме `protected .ctor()`)
- `IWorkflowContextExtensions` (static), `PortableValueExtensions` (static)
- `UnassignedValue` (sealed record), `VariableType` (sealed record)

Публичных типов в namespace `...Declarative.PowerFx`, `...Declarative.Interpreter`, `...Declarative.ObjectModel`
**НЕТ** — см. раздел 9.

## 4. Точка входа: `DeclarativeWorkflowBuilder`

Полная публичная поверхность (рефлексия по DLL):

```csharp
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

Точные типы (из XML, `M:`-имена):
`Build``1(System.String, ...DeclarativeWorkflowOptions, System.Func{``0,Microsoft.Extensions.AI.ChatMessage})` и
`Build``1(System.IO.TextReader, ...)`.

Ключевые факты:

- **Generic-констрейнтов на `TInput` НЕТ** (ни `class`, ни `notnull`, ни `new()`) — проверено рефлексией
  (`GetGenericArguments()[0].GenericParameterAttributes == None`, список констрейнтов пуст).
- **Возвращается негенерический `Microsoft.Agents.AI.Workflows.Workflow`.** Типа `Workflow<TInput>` в
  `Microsoft.Agents.AI.Workflows` 1.13.0 нет.
- **`BuildAsync` — НЕ НАЙДЕНО.** Метод синхронный.
- **Негенерического `Build(...)` — НЕ НАЙДЕНО.** Параметр типа обязателен всегда.
- Оба метода `static`, класс `static` — экземпляра билдера не существует, fluent-API нет.

### YAML из строки vs из файла

Поддерживаются оба: перегрузка со `string workflowFile` — путь к файлу; перегрузка с `TextReader` принимает любой
ридер, в т.ч. `new StringReader(yamlText)`. **Отдельной перегрузки, принимающей YAML-строку напрямую, нет** — строка
трактуется как путь. Это ловушка: `Build<string>("kind: Workflow ...", options)` уйдёт в файловую систему.

XML-remarks к `TextReader`-перегрузке (`M:...Build``1(System.IO.TextReader,...)`):
корневой executor принимает `ChatMessage`, `IEnumerable<ChatMessage>`, `string`, `TurnToken` и `TInput` — «This makes
the workflow usable both for direct invocation and for hosting via …» (текст XML обрезан на cref-ах).
Подтверждение из XML к внутреннему `Interpreter.DeclarativeWorkflowExecutor``1`: `TurnToken` после батча сообщений
обрабатывается как no-op, внешние ответы (HITL) идут мимо start-executor через `WorkflowSession.SendResponseAsync`.

### `DefaultTransform`

`public static ChatMessage DefaultTransform(object message)` — конвертирует произвольный вход в `ChatMessage`,
для входа, уже являющегося `ChatMessage`, работает pass-through (XML-summary). Используется как реализация по
умолчанию, когда `inputTransform` не передан.

## 5. Как подставляются агенты

**Интерфейса `IAgentProvider`, делегата `Func<string, AIAgent>` или чего-то подобного НЕТ.**
Единственный механизм — наследование от абстрактного класса:

```csharp
public abstract class ResponseAgentProvider
{
    protected ResponseAgentProvider();

    public IEnumerable<AIFunction>? Functions { get; init; }
    public bool AllowConcurrentInvocation { get; init; }
    public bool AllowMultipleToolCalls { get; init; }

    public abstract Task<string> CreateConversationAsync(
        CancellationToken cancellationToken = default);

    public abstract Task<ChatMessage> CreateMessageAsync(
        string conversationId, ChatMessage conversationMessage,
        CancellationToken cancellationToken = default);

    public abstract Task<ChatMessage> GetMessageAsync(
        string conversationId, string messageId,
        CancellationToken cancellationToken = default);

    public abstract IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId, string agentVersion, string conversationId,
        IEnumerable<ChatMessage> messages,
        IDictionary<string, object> inputArguments,
        CancellationToken cancellationToken = default);

    public abstract IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId, int? limit = null, string after = null,
        string before = null, bool newestFirst = false,
        CancellationToken cancellationToken = default);

    protected static JsonNode ConvertDictionaryToJson(
        IDictionary<string, object> inputArguments);
}
```

Точная сигнатура `InvokeAgentAsync` из XML:
`M:...ResponseAgentProvider.InvokeAgentAsync(System.String,System.String,System.String,System.Collections.Generic.IEnumerable{Microsoft.Extensions.AI.ChatMessage},System.Collections.Generic.IDictionary{System.String,System.Object},System.Threading.CancellationToken)`.
`AgentResponseUpdate` — тип из `Microsoft.Agents.AI` (namespace `Microsoft.Agents.AI`, пакет `Microsoft.Agents.AI` 1.13.0).

Замечания из XML-документации:

- Summary типа: «Defines contract used by declarative workflow actions to invoke and manipulate agents and
  conversations.» Remarks: контракт **сознательно заточен под OpenAI Responses API**; поддерживаются Foundry V2
  агенты (они построены на Responses API); «Using other … patterns that are not based on the Response API is
  currently not supported».
- `Functions` — дополнительные инструменты; если агент запрашивает функцию, которой нет, поднимается
  `ExternalInputRequest` с описанием вызовов, и вызывающая сторона отвечает `ExternalInputResponse`.
- `AllowConcurrentInvocation` / `AllowMultipleToolCalls` — управление параллелизмом tool-calls.
- Параметры `agentId` / `agentVersion` — строки; агент выбирается **по идентификатору из YAML**, не по объекту `AIAgent`.

### Готовых реализаций `ResponseAgentProvider` в кеше НЕТ

`grep -rl --include=*.dll "ResponseAgentProvider" C:\Users\admin\.nuget\packages` даёт совпадения **только** в
`microsoft.agents.ai.workflows.declarative/1.13.0/lib/*/Microsoft.Agents.AI.Workflows.Declarative.dll`
(все пять TFM). Ни `Microsoft.Agents.AI.OpenAI`, ни `Microsoft.Agents.AI.Foundry`, ни
`Microsoft.Agents.AI.AzureAI(.Persistent)` строку не содержат. Сканирование `Assembly.GetTypes()` по всем сборкам,
подтягиваемым как транзитивные зависимости `Microsoft.Agents.AI` + `.Workflows` + `.Workflows.Declarative`, не нашло
ни одного наследника (`### Subtypes of …ResponseAgentProvider` — пустой список).

**Вывод: провайдер агентов придётся писать самому** (5 абстрактных методов), либо подтягивать пакет, которого сейчас
в кеше нет. Это главный объём работы при интеграции.

## 6. `DeclarativeWorkflowOptions` — все публичные члены

```csharp
public sealed class DeclarativeWorkflowOptions
{
    public DeclarativeWorkflowOptions(ResponseAgentProvider agentProvider);

    public ResponseAgentProvider AgentProvider { get; }            // только get, задаётся ctor-ом
    public IMcpToolHandler? McpToolHandler { get; init; }
    public IHttpRequestHandler? HttpRequestHandler { get; init; }
    public IConfiguration? Configuration { get; init; }
    public string? ConversationId { get; init; }
    public int? MaximumCallDepth { get; init; }
    public int? MaximumExpressionLength { get; init; }
    public ILoggerFactory? LoggerFactory { get; init; }
    public Action<WorkflowTelemetryOptions>? ConfigureTelemetry { get; init; }
    public ActivitySource? TelemetryActivitySource { get; init; }
}
```

Все свойства кроме `AgentProvider` — `init`-only, то есть заполняются object-initializer'ом.
`ResponseAgentProvider` — обязательный параметр конструктора, other-ctor'ов нет.

Смысл (из XML):

| Свойство | Назначение |
|---|---|
| `McpToolHandler` | Обработчик MCP-инструментов. Если не задан — вызовы MCP-инструментов падают с ошибкой. |
| `HttpRequestHandler` | Обработчик `HttpRequestAction`. Если не задан — HTTP-действия падают с ошибкой. |
| `Configuration` | Настройки конфигурации workflow. |
| `ConversationId` | Опционально указывает продолжаемую беседу. |
| `MaximumCallDepth` | Максимальная глубина вложенных вызовов в PowerFx-формуле. |
| `MaximumExpressionLength` | Максимальная длина вычисляемого выражения. |
| `LoggerFactory` | Фабрика логгеров для компонентов workflow. |
| `ConfigureTelemetry` | Callback настройки `WorkflowTelemetryOptions`. |
| `TelemetryActivitySource` | Свой `ActivitySource`; владение остаётся у вызывающего. Если `null`, но `ConfigureTelemetry` задан — используется общий источник с именем `"Microsoft.Agents.AI.Workflows"`. |

`WorkflowTelemetryOptions` (пакет `Microsoft.Agents.AI.Workflows`, namespace `Microsoft.Agents.AI.Workflows.Observability`):
`EnableSensitiveData`, `DisableWorkflowBuild`, `DisableWorkflowRun`, `DisableExecutorProcess`,
`DisableEdgeGroupProcess`, `DisableMessageSend` — все `bool { get; set; }`.

## 7. Сопутствующие типы пакета

### `IMcpToolHandler`

```csharp
public interface IMcpToolHandler
{
    Task<McpServerToolResultContent> InvokeToolAsync(
        string serverUrl, string serverLabel, string toolName,
        IDictionary<string, object> arguments,
        IDictionary<string, string> headers,
        string connectionName,
        CancellationToken cancellationToken = default);
}
```

Готовая реализация **есть в отдельном пакете** `Microsoft.Agents.AI.Workflows.Declarative.Mcp` 1.13.0
(есть в локальном кеше: `C:\Users\admin\.nuget\packages\microsoft.agents.ai.workflows.declarative.mcp\1.13.0\`):
тип `Microsoft.Agents.AI.Workflows.Declarative.Mcp.DefaultMcpToolHandler` с ctor
`(Func<string, CancellationToken, Task<HttpClient>>)`, методом `InvokeToolAsync(...)` и `DisposeAsync`.
В `AiAgetnsWorkflow.csproj` этот пакет **не подключён**.

### HTTP

```csharp
public interface IHttpRequestHandler
{
    Task<HttpRequestResult> SendAsync(HttpRequestInfo request, CancellationToken cancellationToken = default);
}

public sealed class DefaultHttpRequestHandler : IHttpRequestHandler, IAsyncDisposable
{
    public DefaultHttpRequestHandler();
    public DefaultHttpRequestHandler(HttpClient httpClient);
    public DefaultHttpRequestHandler(Func<HttpRequestInfo, CancellationToken, Task<HttpClient>> httpClientProvider);
    public Task<HttpRequestResult> SendAsync(HttpRequestInfo request, CancellationToken cancellationToken = default);
    public ValueTask DisposeAsync();
}
```

`HttpRequestInfo`: `Method`, `Url`, `Headers` (`IReadOnlyDictionary<string,string>`), `BodyContentType`, `Body`,
`Timeout` (`TimeSpan?`), `QueryParameters`, `ConnectionName` — все `init`.
`HttpRequestResult`: `StatusCode` (`int`), `IsSuccessStatusCode` (`bool`), `Body`, `Headers`
(`IReadOnlyDictionary<string, IReadOnlyList<string>>`) — все `init`.

### События declarative-workflow

Все наследуют `Microsoft.Agents.AI.Workflows.WorkflowEvent`:

- `DeclarativeActionInvokedEvent` / `DeclarativeActionCompletedEvent`: `ActionId`, `ActionType`, `ParentActionId`, `PriorActionId` (все `string { get; }`)
- `MessageActivityEvent`: `Message { get; }`
- `ConversationUpdateEvent`: `.ctor(string conversationId)`, `ConversationId`, `IsWorkflow`

### Human-in-the-loop

- `Events.ExternalInputRequest : IExternalRequestEnvelope` — `AgentResponse AgentResponse { get; }`
- `Events.ExternalInputResponse` — `.ctor(ChatMessage)`, `.ctor(IList<ChatMessage>)`, `IList<ChatMessage> Messages { get; }`

### Checkpointing под AOT

`DeclarativeWorkflowJsonOptions.Default` → `JsonSerializerOptions` (source-gen). XML-remarks прямо даёт рецепт:

```csharp
JsonSerializerOptions options = new(DeclarativeWorkflowJsonOptions.Default);
options.TypeInfoResolverChain.Add(MyAppJsonContext.Default);
options.MakeReadOnly();
CheckpointManager manager = CheckpointManager.CreateJson(store, options);
```

### `Kit.*` — расширение объектной модели

Публичный «kit» для написания собственных executors: `ActionExecutor`, `ActionExecutor<TMessage>`,
`AgentExecutor`, `RootExecutor<TInput>`, `DelegateExecutor(<TMessage>)`, `DelegateAction<TMessage>`,
`FormulaSession`, `VariableType`, `UnassignedValue`, `ActionExecutorResult`, а также extension-методы
`IWorkflowContextExtensions` (`FormatTemplateAsync`, `EvaluateValueAsync`, `EvaluateValueAsync<T>`,
`EvaluateListAsync<T>`, `ConvertValueAsync`, `ReadListAsync<T>`) и `PortableValueExtensions`
(`NormalizePortableValues`, `NormalizePortableValue`, `Normalize`).

Ограничение: `FormulaSession` — абстрактный класс **без публичных конструкторов, свойств и методов**
(только `protected .ctor()`). Создать его извне нельзя; экземпляр доступен только через
`RootExecutor<TInput>.Session { get; }`. То есть `Kit`-типы годятся для наследования внутри графа, построенного
пакетом, но не для сборки declarative-workflow «с нуля» руками.

## 8. Запуск собранного workflow (пакет `Microsoft.Agents.AI.Workflows` 1.13.0)

```csharp
public static class InProcessExecution
{
    public static InProcessExecutionEnvironment Default { get; }
    public static InProcessExecutionEnvironment OffThread { get; }
    public static InProcessExecutionEnvironment Concurrent { get; }
    public static InProcessExecutionEnvironment Lockstep { get; }

    public static ValueTask<StreamingRun> OpenStreamingAsync(Workflow workflow, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> RunStreamingAsync<TInput>(Workflow workflow, TInput input, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> OpenStreamingAsync(Workflow workflow, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> RunStreamingAsync<TInput>(Workflow workflow, TInput input, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<StreamingRun> ResumeStreamingAsync(Workflow workflow, CheckpointInfo fromCheckpoint, CheckpointManager checkpointManager, CancellationToken cancellationToken = default);

    public static ValueTask<Run> RunAsync<TInput>(Workflow workflow, TInput input, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<Run> RunAsync<TInput>(Workflow workflow, TInput input, CheckpointManager checkpointManager, string? sessionId = null, CancellationToken cancellationToken = default);
    public static ValueTask<Run> ResumeAsync(Workflow workflow, CheckpointInfo fromCheckpoint, CheckpointManager checkpointManager, CancellationToken cancellationToken = default);
}
```

`StreamingRun` (sealed, `: CheckpointableRunBase, IAsyncDisposable`):
`SessionId`, `GetStatusAsync(...)`, `SendResponseAsync(ExternalResponse)`, `TrySendMessageAsync<TMessage>(TMessage)`,
`WatchStreamAsync(CancellationToken) → IAsyncEnumerable<WorkflowEvent>`, `CancelRunAsync()`, `DisposeAsync()`.

`Run` (sealed): `SessionId`, `OutgoingEvents`, `NewEventCount`, `NewEvents`, `GetStatusAsync(...)`,
`ResumeAsync(IEnumerable<ExternalResponse>, ...)`, `ResumeAsync<T>(CancellationToken, IEnumerable<T>)`, `DisposeAsync()`.

Хелперы:

- `StreamingRunExtensions.RunToCompletionAsync(this StreamingRun handle, Func<WorkflowEvent, ExternalResponse>? eventCallback = null, CancellationToken ct = default)`
- `WorkflowVisualizer.ToMermaidString(this Workflow)` / `ToDotString(this Workflow)` — готовая Mermaid-визуализация в коробке
- `WorkflowHostingExtensions.AsAIAgent(this Workflow workflow, string? id = null, string? name = null, string? description = null, IWorkflowExecutionEnvironment? executionEnvironment = null, bool includeExceptionDetails = false, bool includeWorkflowOutputsInResponse = false)`

`Workflow` (публичная поверхность): `StartExecutorId`, `Name`, `Description`, `ReflectEdges()`, `ReflectPorts()`,
`ReflectExecutors()`, `DescribeProtocolAsync(...)`.

## 9. Валидация и диагностика YAML

### Что есть в пакете

Иерархия исключений (namespace `Microsoft.Agents.AI.Workflows.Declarative`), у всех трёх по три ctor'а
(`()`, `(string)`, `(string, Exception)`):

- `DeclarativeWorkflowException : Exception` — «any exception that occurs during the execution of a process workflow»
- `DeclarativeModelException : DeclarativeWorkflowException` — «occurs when the declarative model is not supported»
- `DeclarativeActionException : DeclarativeWorkflowException` — «occurs during action execution»

**Публичного типа/метода валидации без построения — НЕ НАЙДЕНО.** Нет ни `Validate`, ни `TryBuild`, ни коллекции
диагностик на результате. Единственный способ проверить YAML — вызвать `Build<TInput>` и поймать исключение.

### Проверено экспериментально

Прогон `DeclarativeWorkflowBuilder.Build<string>(new StringReader(yaml), options)` со stub-реализацией
`ResponseAgentProvider` (код: `scratchpad/apidump/TryBuild.cs`):

| Вход | Результат |
|---|---|
| `"this is not yaml at all: [[["` | `DeclarativeModelException`: `Unsupported root element: UnknownBotElement. Expected an Workflow.` |
| `kind: NotAWorkflow` | тот же `DeclarativeModelException` с тем же текстом |
| `kind: Workflow` + `actions:` на корне | **успех**, но граф пустой: `Executors=1, Edges=0, Ports=0`, `Name=''` |
| `kind: Workflow` + `beginDialog: {kind: OnConversationStart, actions: [...]}` | успех, `Start='main_Root'`, `Executors=4, Edges=3` |

Два практических вывода:

1. Ошибки схемы **ниже корня молча игнорируются** — неизвестный `kind` действия или неверно расположенный
   `actions:` не даёт исключения, а даёт вырожденный workflow из одного executor'а. Это тихий отказ, который надо
   ловить самим: после `Build` проверять `workflow.ReflectExecutors().Count` / `ReflectEdges().Count`.
2. `Workflow.Name` и `Workflow.Description` из YAML **не заполняются** (пустые строки) даже когда в YAML есть `name:`.

### Диагностика на уровне объектной модели (другой пакет)

`Microsoft.Agents.ObjectModel` 2026.2.4.1 (транзитивная зависимость) даёт:

- `Microsoft.Agents.ObjectModel.Yaml.YamlSerializer` (static):
  `Deserialize<T>(string) where T : BotElement`, `Deserialize<T>(TextReader) where T : BotElement`,
  `DeserializeSingleOrMultipleBotElements(string[, CodeReaderBehavior]) → ImmutableArray<BotElement>`,
  `Serialize(BotElement[, bool keepOriginalSyntax])`, `SerializeAsList(...)`, `ReadValue`, `ReadDataType`
- `BotElement.Diagnostics { get; }` → `ImmutableArray<BotElementDiagnostic>`, плюс `Descendants()`,
  `DescendantsAndSelf()`, `Children()`, `Syntax`, `Kind`, `GetSemanticModel(...)`
- типы `BotElementDiagnostic`, `BotElementError`, `BotElementIssue`, `DiagnosticResult`, `UnknownBotElement`,
  `UnknownBotElementDiagnostic`, `YamlReaderException`, namespace `Microsoft.Agents.ObjectModel.Validation`
  (`ValidationResult`, `ErrorCode`)

Экспериментально: `YamlSerializer.DeserializeSingleOrMultipleBotElements("kind: Workflow ...")` возвращает элемент
CLR-типа **`Microsoft.Agents.ObjectModel.AdaptiveDialog`** с `Kind = BotElementKind.AdaptiveDialog`. То есть YAML-корень
`kind: Workflow` мапится на `AdaptiveDialog`, а действия живут под `beginDialog` (тип `TriggerBase`), не на корне.
Для всех трёх проверенных YAML (включая заведомо битый `kind: NoSuchAction`) `Diagnostics` оказался **пустым** —
предзагрузочная валидация через `Diagnostics` в этом сценарии ничего не даёт.

## 10. Чего НЕТ (явные «НЕ НАЙДЕНО»)

- `BuildAsync` в `DeclarativeWorkflowBuilder` — **НЕ НАЙДЕНО**
- негенерический `Build(...)` — **НЕ НАЙДЕНО**
- `IAgentProvider`, `AgentProvider`-интерфейс, `Func<string, AIAgent>`-делегат — **НЕ НАЙДЕНО**
  (единственный механизм — abstract `ResponseAgentProvider`)
- готовая реализация `ResponseAgentProvider` в любом пакете локального кеша — **НЕ НАЙДЕНО**
- `WorkflowFormulaState` — тип существует (`Microsoft.Agents.AI.Workflows.Declarative.PowerFx.WorkflowFormulaState`),
  но он **`internal`** (`IsPublic=False, IsNotPublic=True`), как и вложенный `WorkflowScope`.
  В XML он документирован — это не признак публичности.
- `Interpreter.DeclarativeWorkflowExecutor<T>` — **internal** (документирован в XML, но `IsNotPublic=True`)
- `ObjectModel.HttpRequestExecutor`, `ObjectModel.InvokeFunctionToolExecutor`, `ObjectModel.InvokeMcpToolExecutor`
  (+ их вложенные `ApprovalSnapshot` / `Steps`) — **internal**
- `DeclarativeWorkflowOptions.IsTelemetryEnabled` — документировано в XML, но в сборке **не public** (рефлексия его
  не показывает среди public/protected членов)
- JSON/YAML-схема declarative-workflow внутри пакета — **НЕ НАЙДЕНО**
- публичный API валидации YAML без построения графа — **НЕ НАЙДЕНО**
- `Workflow<TInput>` в `Microsoft.Agents.AI.Workflows` 1.13.0 — **НЕ НАЙДЕНО**

## 11. Минимальный рабочий скелет (по проверенным сигнатурам)

```csharp
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;

// 1. Свой провайдер агентов — обязателен, готовых нет.
ResponseAgentProvider agentProvider = new MyAgentProvider();

// 2. Опции.
DeclarativeWorkflowOptions options = new(agentProvider)
{
    LoggerFactory = loggerFactory,
    Configuration = configuration,
    HttpRequestHandler = new DefaultHttpRequestHandler(httpClient),
    // McpToolHandler = new DefaultMcpToolHandler(...)  // пакет ...Declarative.Mcp
};

// 3. Сборка из файла ИЛИ из строки (StringReader).
Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(yamlFilePath, options);
// Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(new StringReader(yamlText), options);

// 3a. Sanity-check: пакет не бросает на битой схеме ниже корня.
if (workflow.ReflectExecutors().Count <= 1) { /* граф вырожден — YAML не тот */ }

// 4. Запуск.
StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, "вопрос пользователя");
await foreach (WorkflowEvent evt in run.WatchStreamAsync())
{
    switch (evt)
    {
        case DeclarativeActionInvokedEvent e:   /* e.ActionId, e.ActionType */ break;
        case DeclarativeActionCompletedEvent e: break;
        case MessageActivityEvent e:            /* e.Message */ break;
        case ConversationUpdateEvent e:         /* e.ConversationId */ break;
        case WorkflowOutputEvent e:             /* e.As<T>() */ break;
        case RequestInfoEvent e:                /* HITL: e.Request */ break;
        case WorkflowErrorEvent e:              break;
    }
}
```

Ловушки:

1. `Build<string>(someYamlText, options)` — строка это **путь**, а не YAML. Для строки нужен `StringReader`.
2. `TInput` без констрейнтов, но корневой executor по XML-remarks принимает `ChatMessage`,
   `IEnumerable<ChatMessage>`, `string`, `TurnToken` — при `TInput`, выходящем за этот набор, обязателен
   `inputTransform`.
3. `ResponseAgentProvider` заточен под OpenAI Responses API. Ollama и обычный `IChatClient` под этот контракт
   напрямую не ложатся: нужны `conversationId`-семантика (`CreateConversationAsync`, `CreateMessageAsync`,
   `GetMessagesAsync`) — придётся эмулировать историю беседы самим.
4. 1.13.0 отстаёт от актуальной 1.17.0 на четыре минорные версии; API мог измениться.
