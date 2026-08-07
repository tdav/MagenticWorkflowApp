# AiAgetnsWorkflowV2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Новый проект `AiAgetnsWorkflowV2`, где все 11 workflow описаны декларативным YAML для `Microsoft.Agents.AI.Workflows.Declarative` 1.13.0, а LLM — Ollama Cloud через OllamaSharp.

**Architecture:** Хост читает `workflow-X.yaml` (граф) и `workflow-X.agents.yaml` (определения агентов), строит агентов поверх одного `IChatClient` к Ollama Cloud, отдаёт их движку через собственный `ResponseAgentProvider`, запускает через `InProcessExecution.RunStreamingAsync` и обслуживает поток событий. Логика, не выразимая декларативно (параллельный fan-out с агрегацией, Magentic, deep research), вызывается из YAML действием `InvokeFunctionTool` и исполняется в хосте.

**Tech Stack:** .NET 10, `Microsoft.Agents.AI[.Workflows][.Declarative][.Declarative.Mcp]` 1.13.0, OllamaSharp, `Microsoft.Extensions.AI` 10.8.0, Serilog, OpenTelemetry, TUnit на Microsoft.Testing.Platform.

**Спека:** `docs/superpowers/specs/2026-08-06-aiagetnsworkflow-v2-design.md`
**Исследование:** `docs/research-v2/01..06` — читать перед своей задачей.

---

## Global Constraints

- Целевой фреймворк `net10.0`. `Nullable` и `ImplicitUsings` включены.
- Версии пакетов **фиксировать явно**: `Microsoft.Agents.AI`, `.Workflows`, `.Workflows.Declarative`, `.Workflows.Declarative.Mcp` = `1.13.0`. Не обновлять до 1.17.0 в рамках этого плана.
- `Microsoft.Extensions.AI` и `Microsoft.Extensions.AI.Abstractions` — обе `10.8.0`, версии держать одинаковыми.
- OllamaSharp — `5.4.30`. Если restore не находит, откатиться на `5.4.27` (проверена спайком) и записать это в отчёт задачи.
- **Пакеты `Microsoft.SemanticKernel.*` в V2 не добавлять.** Magentic берётся из `Microsoft.Agents.AI.Workflows`.
- Приватные поля — **без префикса `_`**, обращение через `this.`: `private readonly ILogger logger;` → `this.logger`.
- Async-методы — суффикс `Async`; `ConfigureAwait(false)` во всех `await` внутри сервисов.
- Логирование — структурированные параметры, не интерполяция: `logger.LogInformation("Built {Count} executors", count)`.
- Запрещено: `async void` (кроме event handlers), пустые `catch { }`, хардкод ключей, `.Wait()` / `.Result`.
- DI — только конструктор-инъекция, регистрация в `Program.ConfigureServices`.
- Исключения — специфичные первыми (`FileNotFoundException`, `YamlException`), затем `Exception`.
- Комментарии в коде, идентификаторы и commit-сообщения — **на английском**.
- **Тесты** пишутся в рамках этого плана (пользователь подтвердил полное покрытие). Тесты V1 в `tests/AiAgetnsWorkflow.Tests` и `tests/MagenticWorkflowApp.Tests` **не изменять**.

### Правила для параллельных агентов в одном рабочем дереве

- `git add -A` и `git add .` **запрещены**. Индексировать только точные пути файлов, **не папки**.
- Запоминать PID своего процесса, убивать только его. `taskkill /F /IM dotnet.exe` запрещён.
- Сборка — в изолированный каталог: `dotnet build src-v2/ -o <свой каталог в scratchpad>`. Так не ловится MSB3026/MSB3027 от параллельного агента.
- Окружение: Windows 11, .NET 10, TUnit на Microsoft.Testing.Platform (раннер задан в `global.json`), Ollama Cloud.

### Запуск тестов

Полный прогон: `dotnet test tests/AiAgetnsWorkflowV2.Tests/`

**Опции `--filter` у этого раннера нет** — она вернёт `Unknown option '--filter'`. Отбор одного класса:

```
dotnet test tests/AiAgetnsWorkflowV2.Tests/ -- --treenode-filter "/*/*/ИмяТестовогоКласса/*"
```

Ниже по тексту в шагах задач встречается форма `--filter X` — читать её как эту команду с `ИмяТестовогоКласса = X`.

### Известные сигнатуры из уже выполненных задач

```csharp
// src-v2/Ai/TokenTrimmingChatClient.cs (Task 2, порт из V1)
TokenTrimmingChatClient(
    IChatClient innerClient,
    Func<ContextBudgetConfiguration> budgetAccessor,
    ILogger<TokenTrimmingChatClient> logger,
    int? historyWindowOverride = null)
```

В тестовом проекте V2 **нет** файла глобальных using-ов: в каждом файле нужны явные `using FluentAssertions;` и, где используется `NullLoggerFactory`, `using Microsoft.Extensions.Logging.Abstractions;`.

---

## Известный блокер

**API-ключ Ollama Cloud в `src/secret.json` невалиден** — спайк получил `401` на всех трёх моделях, всех формах заголовка и обоих эндпоинтах (`/api/chat`, `/v1/chat/completions`), при `200` на публичном `/api/tags`. Ключ надо перевыпустить.

Все задачи кроме **Task 21 (smoke)** от этого не зависят: агенты проверяются подставным `IChatClient`. Task 21 выполняется после того, как пользователь положит новый ключ.

---

## YAML Cookbook — проверенные конструкции

Всё ниже подтверждено сборкой **и** прогоном (спайк 06). Не изобретать синтаксис: непризнанный ключ движок глотает молча.

### Корень

```yaml
kind: Workflow
beginDialog:
  kind: OnConversationStart
  id: my_workflow
  actions:
    - ...
```

`kind: Workflow` обязателен. `beginDialog:` и `trigger:` — синонимы; используем `beginDialog:`. `triggers:` (множественное) не работает.

### Формула числа executor'ов

Для линейного списка действий: `executors = N + 2`, `edges = N + 1`, где `N` — число действий верхнего уровня. Вложенные действия (`ConditionGroup`, `Foreach`) добавляют свои. Считать по факту сборки, а не по формуле, когда есть вложенность.

### SendActivity — только скалярная форма

```yaml
- kind: SendActivity
  id: say_hello
  activity: Hello, world
```

С подстановкой (фигурные скобки, не Power Fx):

```yaml
- kind: SendActivity
  id: say_result
  activity: "Counter is {Local.Counter} / {Local.Greeting}"
```

Вложенные формы (`activity.kind: ActivityTemplate` / `MessageActivityTemplate` с `text:`) собираются, но **молча ничего не делают**.

### SetVariable / SetTextVariable

```yaml
- kind: SetVariable
  id: init_counter
  variable: Local.Counter
  value: =1

- kind: SetTextVariable
  id: init_greeting
  variable: Local.Greeting
  value: Hello there
```

`SetVariable.value` — Power Fx с префиксом `=`. `SetTextVariable.value` — шаблонная строка без `=`.

### ConditionGroup — не `If`

```yaml
- kind: ConditionGroup
  id: route_by_score
  conditions:
    - id: c_high
      condition: =Local.Score > 5
      actions:
        - kind: SendActivity
          id: say_high
          activity: High score
    - id: c_mid
      condition: =Local.Score > 2
      actions:
        - kind: SendActivity
          id: say_mid
          activity: Mid score
  elseActions:
    - kind: SendActivity
      id: say_low
      activity: Low score
```

Элементы `conditions` — без `kind:`, но с обязательным `id`.

### InvokeAzureAgent — вызов агента (Azure не нужен)

```yaml
- kind: InvokeAzureAgent
  id: do_research
  conversationId: =System.ConversationId
  agent:
    name: Researcher
  input:
    messages: =System.LastMessage.Text
  output:
    messages: Local.ResearchOut
    autoSend: true

- kind: InvokeAzureAgent
  id: do_summary
  conversationId: =System.ConversationId
  agent:
    name: Summarizer
  output:
    messages: Local.SummaryOut
    autoSend: true
```

- `conversationId: =System.ConversationId` **обязателен на каждом вызове** — без него агент стартует с пустой историей.
- `agent.name` приходит в `InvokeAgentAsync` как `agentId`.
- У второго и далее агентов блок `input:` можно опустить — контекст берётся из conversation.
- `output.messages` — **массив `ChatMessage`**, не строка. Текст: `{Last(Local.SummaryOut).Text}`.
- `autoSend: false` глушит `AgentResponseUpdateEvent`.

### InvokeFunctionTool — мост в C#

```yaml
- kind: InvokeFunctionTool
  id: call_echo
  functionName: EchoUpper
  requireApproval: false
  arguments:
    text: =System.LastMessage.Text
  output:
    result: Local.FnResult
    autoSend: false

- kind: SendActivity
  id: say_fn
  activity: "Function said {Local.FnResult}"
```

**Не вызывает `ResponseAgentProvider.Functions`.** Поднимает `RequestInfoEvent`; без ответа хоста workflow висит вечно. Обработчик — Task 6.

### Foreach

```yaml
- kind: SetVariable
  id: init_topics
  variable: Local.Topics
  value: =["alpha","beta","gamma"]

- kind: Foreach
  id: loop_topics
  items: =Local.Topics
  value: Local.Topic
  index: Local.Idx
  actions:
    - kind: SendActivity
      id: say_topic
      activity: "Topic {Local.Idx}: {Local.Topic}"
```

Порождает служебные executor'ы `<id>_Start`, `<id>_Next`, `<id>_End`, `<id>_Post`.

### Стоимость `ConditionGroup` (замерено в Task 13)

`2` за саму группу, `4` фиксированных узла за каждое условие плюс стоимость вложенных действий, `+1` (`<id>_Restart`) у **последнего** условия — но только при наличии `elseActions`; сами `elseActions` — ещё `2` плюс стоимость вложенных.

### Порядок операндов `in` — сборка не поймает ошибку

Power Fx `in` проверяет вхождение **левого** операнда в правый. То есть искомая подстрока пишется слева:

```yaml
condition: ="technical" in Lower(Last(Local.ClassifierOut).Text)
```

Обратный порядок (`Lower(...) in "technical"`) **собирается без единой ошибки**, число executor'ов сходится, все id на месте — и при этом на рантайме условие никогда не истинно, все ветки молча уезжают в `elseActions`.

Отсюда правило: **у `ConditionGroup` сборки графа недостаточно.** Каждая ветка должна быть проверена исполнением — прогоном через `InProcessExecution` с управляемыми заглушками агентов, где видно, какая ветка реально выбрана.

### Грабли — держать перед глазами

1. **Тихая деградация.** Непризнанный ключ ниже корня → ни исключения, ни предупреждения. Всегда сверять `ReflectExecutors()`.
2. **Power Fx парсится в культуре потока.** На ru-RU `=["a","b","c"]` падает. Хост обязан выставить `CultureInfo.InvariantCulture` (Task 1).
3. **`messages` в `InvokeAgentAsync` равен `null`**, если у действия нет блока `input:`. Нужен `?? []`.
4. **`FunctionResultContent` не принимает `JsonElement`** — разворачивать вручную.
5. **`AgentResponseUpdateEvent` наследует `WorkflowOutputEvent`** — в `switch` ставить первым.

---

## File Structure

```
src-v2/
  AiAgetnsWorkflowV2.csproj
  Program.cs                              # DI, culture, args[0]
  appsettings.json
  Configuration/
    OllamaOptions.cs                      # Endpoint, Model, ApiKey
    ContextBudgetConfiguration.cs         # порт V1 без изменений
  Ai/
    OllamaChatClientFactory.cs            # OllamaApiClient -> Bearer -> IChatClient -> trimming
    TokenTrimmingChatClient.cs            # порт V1 без изменений
    TokenEstimator.cs                     # порт V1 без изменений
    AgentCatalog.cs                       # workflow-X.agents.yaml -> Dictionary<string, AIAgent>
    AgentDefinition.cs                    # запись sidecar-файла
  Declarative/
    OllamaResponseAgentProvider.cs        # 5 методов ResponseAgentProvider
    WorkflowRunner.cs                     # Build + sanity-check + event loop
    WorkflowSchemaException.cs
    HostFunctionRegistry.cs               # имя -> AIFunction для InvokeFunctionTool
    RequestInfoHandler.cs                 # RequestInfoEvent -> вызов функции -> SendResponseAsync
    Functions/
      Aggregators.cs                      # Collect / Merge / Vote
      ConcurrentFunction.cs               # RunConcurrentAgents
      MagenticFunction.cs                 # RunMagentic
      DeepResearchFunction.cs             # RunDeepResearch
  Mcp/
    McpClientPool.cs                      # порт V1
    McpServerConfiguration.cs             # порт V1
  Plugins/                                # порт V1: Time, Weather, SerperSearch
  Observability/
    AgentActivityLogger.cs                # адаптация V1 под события нового движка
  Exceptions/
  workflows/
    workflow-*.yaml                        # 11 файлов
    workflow-*.agents.yaml                 # 11 файлов

tests/AiAgetnsWorkflowV2.Tests/
```

---

## Task 1: Каркас проекта и культура

**Files:**
- Create: `src-v2/AiAgetnsWorkflowV2.csproj`
- Create: `src-v2/Program.cs`
- Create: `src-v2/appsettings.json`
- Create: `src-v2/Configuration/OllamaOptions.cs`
- Modify: `AiAgetnsWorkflowSol.slnx`
- Test: `tests/AiAgetnsWorkflowV2.Tests/AiAgetnsWorkflowV2.Tests.csproj`, `tests/AiAgetnsWorkflowV2.Tests/Configuration/OllamaOptionsTests.cs`

**Interfaces:**
- Produces: `OllamaOptions { string Endpoint; string Model; string ApiKey; }`; `Program.ConfigureServices(IServiceCollection, IConfiguration)`.

- [ ] **Step 1: Создать csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RootNamespace>AiAgetnsWorkflowV2</RootNamespace>
    <UserSecretsId>b7f2c1d4-8a3e-4f19-9c26-3d5a1e8b7042</UserSecretsId>
    <SatelliteResourceLanguages>en</SatelliteResourceLanguages>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Agents.AI" Version="1.13.0" />
    <PackageReference Include="Microsoft.Agents.AI.Workflows" Version="1.13.0" />
    <PackageReference Include="Microsoft.Agents.AI.Workflows.Declarative" Version="1.13.0" />
    <PackageReference Include="Microsoft.Agents.AI.Workflows.Declarative.Mcp" Version="1.13.0" />
    <PackageReference Include="OllamaSharp" Version="5.4.30" />
    <PackageReference Include="Microsoft.Extensions.AI" Version="10.8.0" />
    <PackageReference Include="Microsoft.Extensions.AI.Abstractions" Version="10.8.0" />
    <PackageReference Include="Microsoft.Extensions.Configuration" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Json" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Configuration.UserSecrets" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Configuration.EnvironmentVariables" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Configuration.Binder" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Http" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Logging" Version="10.0.9" />
    <PackageReference Include="Microsoft.Extensions.Options.ConfigurationExtensions" Version="10.0.9" />
    <PackageReference Include="Microsoft.ML.Tokenizers" Version="2.0.0" />
    <PackageReference Include="Microsoft.ML.Tokenizers.Data.Cl100kBase" Version="2.0.0" />
    <!-- Explicit pin: Cl100kBase pulls Microsoft.Bcl.Memory 9.0.4, which carries
         GHSA-73j8-2gch-69rq (NU1903). Added in Task 5. -->
    <PackageReference Include="Microsoft.Bcl.Memory" Version="10.0.10" />
    <PackageReference Include="ModelContextProtocol" Version="1.4.0" />
    <PackageReference Include="YamlDotNet" Version="16.3.0" />
    <PackageReference Include="Serilog.Extensions.Hosting" Version="10.0.0" />
    <PackageReference Include="Serilog.Settings.Configuration" Version="10.0.1" />
    <PackageReference Include="Serilog.Sinks.Console" Version="6.1.1" />
    <PackageReference Include="Serilog.Sinks.File" Version="7.0.0" />
    <PackageReference Include="OpenTelemetry.Api" Version="1.16.0" />
    <PackageReference Include="OpenTelemetry.Extensions.Hosting" Version="1.16.0" />
    <PackageReference Include="OpenTelemetry.Exporter.Console" Version="1.16.0" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="AiAgetnsWorkflowV2.Tests" />
  </ItemGroup>
  <ItemGroup>
    <None Update="appsettings.json"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
    <None Update="workflows\**\*.yaml"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Проверить restore**

Run: `dotnet restore src-v2/`
Expected: success. Если OllamaSharp 5.4.30 не найден — заменить на `5.4.27`, повторить, отметить в отчёте.

- [ ] **Step 3: Создать `OllamaOptions.cs`**

```csharp
namespace AiAgetnsWorkflowV2.Configuration;

/// <summary>Ollama Cloud connection settings, bound from the "Ollama" configuration section.</summary>
public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    /// <summary>Host root, e.g. "https://ollama.com". Must NOT include "/api" — OllamaSharp appends it.</summary>
    public string Endpoint { get; set; } = "https://ollama.com";

    /// <summary>Model tag without the ":cloud" suffix, e.g. "glm-5.2".</summary>
    public string Model { get; set; } = "glm-5.2";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Normalised base address: trailing slashes and a trailing "/api" removed.</summary>
    public Uri BaseUri()
    {
        var trimmed = this.Endpoint.TrimEnd('/');
        if (trimmed.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return new Uri(trimmed);
    }

    /// <summary>Model tag as Ollama Cloud expects it on a direct call: the ":cloud" suffix is stripped.</summary>
    public string NormalisedModel() =>
        this.Model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)
            ? this.Model[..^6]
            : this.Model;
}
```

- [ ] **Step 4: Написать падающий тест**

`tests/AiAgetnsWorkflowV2.Tests/Configuration/OllamaOptionsTests.cs`:

```csharp
using AiAgetnsWorkflowV2.Configuration;
using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Configuration;

public class OllamaOptionsTests
{
    [Test]
    [Arguments("https://ollama.com", "https://ollama.com/")]
    [Arguments("https://ollama.com/", "https://ollama.com/")]
    [Arguments("https://ollama.com/api", "https://ollama.com/")]
    [Arguments("https://ollama.com/api/", "https://ollama.com/")]
    public async Task BaseUri_strips_trailing_api_and_slashes(string input, string expected)
    {
        var options = new OllamaOptions { Endpoint = input };
        options.BaseUri().ToString().Should().Be(expected);
        await Task.CompletedTask;
    }

    [Test]
    [Arguments("glm-5.2:cloud", "glm-5.2")]
    [Arguments("glm-5.2", "glm-5.2")]
    [Arguments("gpt-oss:120b", "gpt-oss:120b")]
    public async Task NormalisedModel_strips_cloud_suffix_only(string input, string expected)
    {
        var options = new OllamaOptions { Model = input };
        options.NormalisedModel().Should().Be(expected);
        await Task.CompletedTask;
    }
}
```

> `gpt-oss:120b` в наборе не случайно: он проверяет, что срезается именно `:cloud`, а не любой суффикс после двоеточия.

- [ ] **Step 5: Запустить тест, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/`
Expected: FAIL — проект/тип ещё не собирается.

- [ ] **Step 6: Создать тестовый csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>Exe</OutputType>
    <IsPackable>false</IsPackable>
    <RootNamespace>AiAgetnsWorkflowV2.Tests</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="TUnit" Version="1.58.0" />
    <PackageReference Include="FluentAssertions" Version="8.10.0" />
    <PackageReference Include="NSubstitute" Version="5.3.0" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src-v2\AiAgetnsWorkflowV2.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 7: Запустить тест — должен пройти**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/`
Expected: PASS, 7 кейсов.

- [ ] **Step 8: Создать `Program.cs` с фиксацией культуры**

```csharp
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
```

> `secret.json` подключён как `optional` — рабочий путь для ключа это User Secrets, файл остаётся запасным.

- [ ] **Step 9: Создать `appsettings.json`**

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": { "Microsoft": "Warning", "System": "Warning" }
    },
    "WriteTo": [
      { "Name": "Console" },
      { "Name": "File", "Args": { "path": "logs/agents-.log", "rollingInterval": "Day" } }
    ],
    "Enrich": [ "FromLogContext" ]
  },
  "OpenTelemetry": { "ServiceName": "AiAgetnsWorkflowV2" },
  "Ollama": {
    "Endpoint": "https://ollama.com",
    "Model": "glm-5.2",
    "ApiKey": ""
  },
  "ContextBudget": {
    "MaxInputTokens": 32000,
    "MaxToolResultTokens": 4000,
    "HistoryWindowMessages": 40,
    "Tokenizer": "tiktoken",
    "CharsPerToken": 4.0,
    "Strategy": "summarize",
    "SummaryMaxTokens": 1024
  },
  "WorkflowSettings": { "DefaultConfigPath": "workflows/workflow-sequential.yaml" }
}
```

- [ ] **Step 10: Подключить оба проекта к решению**

Run: `dotnet sln AiAgetnsWorkflowSol.slnx add src-v2/AiAgetnsWorkflowV2.csproj tests/AiAgetnsWorkflowV2.Tests/AiAgetnsWorkflowV2.Tests.csproj`
Expected: `Project ... added to the solution.` дважды.

- [ ] **Step 11: Собрать решение**

Run: `dotnet build src-v2/ -o <scratchpad>/build-task1`
Expected: `Build succeeded`, 0 errors.

- [ ] **Step 12: Commit**

```bash
git add src-v2/AiAgetnsWorkflowV2.csproj src-v2/Program.cs src-v2/appsettings.json src-v2/Configuration/OllamaOptions.cs tests/AiAgetnsWorkflowV2.Tests/AiAgetnsWorkflowV2.Tests.csproj tests/AiAgetnsWorkflowV2.Tests/Configuration/OllamaOptionsTests.cs AiAgetnsWorkflowSol.slnx
git commit -m "feat(v2): project skeleton, Ollama options, invariant culture"
```

---

## Task 2: Клиент Ollama Cloud и бюджет контекста

**Files:**
- Copy: `src/Services/TokenEstimator.cs` → `src-v2/Ai/TokenEstimator.cs`
- Copy: `src/Services/TokenTrimmingChatClient.cs` → `src-v2/Ai/TokenTrimmingChatClient.cs`
- Copy: `src/Models/ContextBudgetConfiguration.cs` → `src-v2/Configuration/ContextBudgetConfiguration.cs`
- Create: `src-v2/Ai/OllamaChatClientFactory.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Ai/OllamaChatClientFactoryTests.cs`, `.../Ai/TokenEstimatorTests.cs`, `.../Ai/TokenTrimmingChatClientTests.cs`

**Interfaces:**
- Consumes: `OllamaOptions` (Task 1).
- Produces: `IOllamaChatClientFactory.Create() → IChatClient`; `ContextBudgetConfiguration`; статический `TokenEstimator`.

- [ ] **Step 1: Скопировать три файла из V1**

Скопировать содержимое как есть, поменяв только `namespace` на `AiAgetnsWorkflowV2.Ai` / `AiAgetnsWorkflowV2.Configuration` и `using`-и. **Логику не трогать** — это проверенное middleware. Приватные поля привести к конвенции без `_` (в V1 они уже без префикса в этих трёх файлах).

- [ ] **Step 2: Написать падающий тест на фабрику**

```csharp
using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Configuration;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace AiAgetnsWorkflowV2.Tests.Ai;

public class OllamaChatClientFactoryTests
{
    static OllamaChatClientFactory CreateSut(string apiKey = "test-key") =>
        new(Options.Create(new OllamaOptions
        {
            Endpoint = "https://ollama.com",
            Model = "glm-5.2:cloud",
            ApiKey = apiKey,
        }), new ContextBudgetConfiguration(), NullLoggerFactory.Instance);

    [Test]
    public async Task Create_returns_a_chat_client()
    {
        using var client = CreateSut().Create();
        client.Should().BeAssignableTo<IChatClient>();
        await Task.CompletedTask;
    }

    [Test]
    public async Task Create_throws_when_api_key_is_missing()
    {
        var act = () => CreateSut(apiKey: "   ").Create();
        act.Should().Throw<InvalidOperationException>()
           .WithMessage("*Ollama:ApiKey*");
        await Task.CompletedTask;
    }
}
```

- [ ] **Step 3: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter OllamaChatClientFactoryTests`
Expected: FAIL — `OllamaChatClientFactory` не существует.

- [ ] **Step 4: Реализовать фабрику**

```csharp
using AiAgetnsWorkflowV2.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace AiAgetnsWorkflowV2.Ai;

public interface IOllamaChatClientFactory
{
    IChatClient Create();
}

/// <summary>
/// Builds the single <see cref="IChatClient"/> every agent shares, pointed at Ollama Cloud
/// and wrapped in the context-budget middleware.
/// </summary>
public sealed class OllamaChatClientFactory : IOllamaChatClientFactory
{
    private readonly OllamaOptions options;
    private readonly ContextBudgetConfiguration budget;
    private readonly ILoggerFactory loggerFactory;

    public OllamaChatClientFactory(
        IOptions<OllamaOptions> options,
        ContextBudgetConfiguration budget,
        ILoggerFactory loggerFactory)
    {
        this.options = options.Value;
        this.budget = budget;
        this.loggerFactory = loggerFactory;
    }

    public IChatClient Create()
    {
        if (string.IsNullOrWhiteSpace(this.options.ApiKey))
        {
            throw new InvalidOperationException(
                "Ollama:ApiKey is not configured. Set it via user secrets: " +
                "dotnet user-secrets set \"Ollama:ApiKey\" \"<key>\" --project src-v2/");
        }

        // OllamaApiClient appends "api/chat" itself, so the base address is the host root.
        var ollama = new OllamaApiClient(this.options.BaseUri(), this.options.NormalisedModel());
        ollama.DefaultRequestHeaders["Authorization"] = "Bearer " + this.options.ApiKey;

        // OllamaApiClient implements IChatClient explicitly — the cast is required.
        var inner = (IChatClient)ollama;

        return new TokenTrimmingChatClient(
            inner,
            () => this.budget,
            this.loggerFactory.CreateLogger<TokenTrimmingChatClient>());
    }
}
```

> Сигнатура `TokenTrimmingChatClient` берётся из V1. Если конструктор там отличается — подстроить вызов, а не файл middleware.

- [ ] **Step 5: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter OllamaChatClientFactoryTests`
Expected: PASS, 2 кейса.

- [ ] **Step 6: Портировать тесты V1 на estimator и trimming**

Скопировать `tests/AiAgetnsWorkflow.Tests/Services/TokenEstimatorTests.cs`, `TokenEstimatorTiktokenTests.cs`, `TokenTrimmingChatClientTests.cs` и `Fakes/FakeChatClient.cs`, поменяв namespace. Логику тестов не менять.

- [ ] **Step 7: Запустить весь набор**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/`
Expected: PASS. Ожидается 7 (Task 1) + 2 + 21 портированных = 30 кейсов.

- [ ] **Step 8: Commit**

```bash
git add src-v2/Ai/TokenEstimator.cs src-v2/Ai/TokenTrimmingChatClient.cs src-v2/Ai/OllamaChatClientFactory.cs src-v2/Configuration/ContextBudgetConfiguration.cs tests/AiAgetnsWorkflowV2.Tests/Ai/
git commit -m "feat(v2): Ollama Cloud chat client factory with context budget"
```

---

## Task 3: Каталог агентов из sidecar-файла

**Files:**
- Create: `src-v2/Ai/AgentDefinition.cs`, `src-v2/Ai/AgentCatalog.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Ai/AgentCatalogTests.cs`
- Test data: `tests/AiAgetnsWorkflowV2.Tests/TestData/sample.agents.yaml`

**Interfaces:**
- Consumes: `IOllamaChatClientFactory` (Task 2).
- Produces: `AgentCatalog.LoadAsync(string sidecarPath, CancellationToken) → AgentCatalogResult`, где
  `AgentCatalogResult { IReadOnlyDictionary<string, AIAgent> Agents; int ExpectedExecutorCount; }`.

Формат sidecar-файла:

```yaml
expectedExecutorCount: 6
agents:
  - name: DataCollectorAgent
    description: Collects raw material for the report.
    instructions: |
      Gather information on the requested topic and stamp it with the current UTC time.
    model: glm-5.2          # optional; falls back to Ollama:Model
    temperature: 0.7        # optional
    maxOutputTokens: 2048   # optional
```

- [ ] **Step 1: Написать падающий тест**

```csharp
using AiAgetnsWorkflowV2.Ai;
using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Ai;

public class AgentCatalogTests
{
    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    [Test]
    public async Task LoadAsync_reads_agents_and_expected_count()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.ExpectedExecutorCount.Should().Be(6);
        result.Agents.Should().ContainKeys("Researcher", "Summarizer");
        result.Agents["Researcher"].Name.Should().Be("Researcher");
    }

    [Test]
    public async Task LoadAsync_resolves_agent_names_case_insensitively()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.Agents.ContainsKey("researcher").Should().BeTrue();
    }

    [Test]
    public async Task LoadAsync_throws_when_file_is_missing()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var act = async () => await catalog.LoadAsync(DataPath("nope.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Test]
    public async Task LoadAsync_throws_when_an_agent_has_no_name()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var act = async () => await catalog.LoadAsync(DataPath("nameless.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<WorkflowValidationException>()
                 .WithMessage("*name*");
    }
}
```

`StubChatClientFactory` возвращает `FakeChatClient` из Task 2.

Тестовые данные `sample.agents.yaml` — два агента `Researcher` и `Summarizer`, `expectedExecutorCount: 6`. `nameless.agents.yaml` — один агент без ключа `name`.

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter AgentCatalogTests`
Expected: FAIL — типа нет.

- [ ] **Step 3: Реализовать `AgentDefinition`**

```csharp
namespace AiAgetnsWorkflowV2.Ai;

public sealed class AgentDefinition
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Instructions { get; set; } = string.Empty;
    public string? Model { get; set; }
    public float? Temperature { get; set; }
    public int? MaxOutputTokens { get; set; }
}

public sealed class AgentSidecar
{
    public int ExpectedExecutorCount { get; set; }
    public List<AgentDefinition> Agents { get; set; } = [];
}

public sealed record AgentCatalogResult(
    IReadOnlyDictionary<string, AIAgent> Agents,
    int ExpectedExecutorCount);
```

- [ ] **Step 4: Реализовать `AgentCatalog`**

```csharp
using AiAgetnsWorkflowV2.Exceptions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AiAgetnsWorkflowV2.Ai;

/// <summary>
/// Loads agent definitions from a "workflow-X.agents.yaml" sidecar. The declarative schema
/// references agents by name only, so their definitions have to live outside the graph file.
/// </summary>
public sealed class AgentCatalog
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private readonly IOllamaChatClientFactory clientFactory;
    private readonly ILoggerFactory loggerFactory;

    public AgentCatalog(IOllamaChatClientFactory clientFactory, ILoggerFactory loggerFactory)
    {
        this.clientFactory = clientFactory;
        this.loggerFactory = loggerFactory;
    }

    public async Task<AgentCatalogResult> LoadAsync(string sidecarPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(sidecarPath))
        {
            throw new FileNotFoundException($"Agent sidecar not found: {sidecarPath}", sidecarPath);
        }

        var yaml = await File.ReadAllTextAsync(sidecarPath, cancellationToken).ConfigureAwait(false);
        var sidecar = Deserializer.Deserialize<AgentSidecar>(yaml)
            ?? throw new WorkflowValidationException($"Agent sidecar is empty: {sidecarPath}");

        if (sidecar.Agents.Count == 0)
        {
            throw new WorkflowValidationException($"Agent sidecar declares no agents: {sidecarPath}");
        }

        var chatClient = this.clientFactory.Create();
        var agents = new Dictionary<string, AIAgent>(StringComparer.OrdinalIgnoreCase);

        foreach (var definition in sidecar.Agents)
        {
            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                throw new WorkflowValidationException(
                    $"Every agent in {sidecarPath} must declare a non-empty name.");
            }

            if (agents.ContainsKey(definition.Name))
            {
                throw new WorkflowValidationException(
                    $"Duplicate agent name '{definition.Name}' in {sidecarPath}.");
            }

            // ChatOptions live per ChatClientAgent, so temperature and output limits are
            // honoured per agent even though every agent shares one IChatClient.
            // NB: ChatClientAgentOptions has no Instructions property in 1.13.0 —
            // instructions live on ChatOptions.Instructions.
            var agentOptions = new ChatClientAgentOptions
            {
                Name = definition.Name,
                Description = definition.Description,
                ChatOptions = new ChatOptions
                {
                    Instructions = definition.Instructions,
                    Temperature = definition.Temperature,
                    MaxOutputTokens = definition.MaxOutputTokens,
                },
            };

            agents[definition.Name] = chatClient.AsAIAgent(
                agentOptions, this.loggerFactory, services: null);
        }

        this.loggerFactory.CreateLogger<AgentCatalog>()
            .LogInformation("Loaded {Count} agents from {Path}", agents.Count, sidecarPath);

        return new AgentCatalogResult(agents, sidecar.ExpectedExecutorCount);
    }
}
```

> Сигнатура `AsAIAgent(IChatClient, string?, string?, string?, IList<AITool>?, ILoggerFactory?, IServiceProvider?)` проверена рефлексией в спайке.
> Per-agent `model` в 1.13.0 не применяется: у всех агентов один `IChatClient`. Поле читается и логируется как предупреждение, если отличается от глобального — переопределение модели вынесено за рамки этого плана.

- [ ] **Step 5: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter AgentCatalogTests`
Expected: PASS, 4 кейса.

- [ ] **Step 6: Commit**

```bash
git add src-v2/Ai/AgentDefinition.cs src-v2/Ai/AgentCatalog.cs src-v2/Exceptions/WorkflowValidationException.cs tests/AiAgetnsWorkflowV2.Tests/Ai/AgentCatalogTests.cs tests/AiAgetnsWorkflowV2.Tests/TestData/sample.agents.yaml tests/AiAgetnsWorkflowV2.Tests/TestData/nameless.agents.yaml
git commit -m "feat(v2): agent catalog loaded from yaml sidecar"
```

---

## Task 4: OllamaResponseAgentProvider

**Files:**
- Create: `src-v2/Declarative/OllamaResponseAgentProvider.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/OllamaResponseAgentProviderTests.cs`

**Interfaces:**
- Consumes: `IReadOnlyDictionary<string, AIAgent>` (Task 3).
- Produces: `OllamaResponseAgentProvider : ResponseAgentProvider` — передаётся в `new DeclarativeWorkflowOptions(provider)`.

- [ ] **Step 1: Написать падающие тесты**

```csharp
using AiAgetnsWorkflowV2.Declarative;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class OllamaResponseAgentProviderTests
{
    static OllamaResponseAgentProvider CreateSut(params string[] agentNames)
    {
        var agents = agentNames.ToDictionary(
            n => n,
            n => (AIAgent)new StubAgent(n, "reply from " + n),
            StringComparer.OrdinalIgnoreCase);
        return new OllamaResponseAgentProvider(agents);
    }

    [Test]
    public async Task CreateConversationAsync_returns_distinct_ids()
    {
        var sut = CreateSut("A");
        var first = await sut.CreateConversationAsync(CancellationToken.None);
        var second = await sut.CreateConversationAsync(CancellationToken.None);
        first.Should().NotBe(second);
    }

    [Test]
    public async Task CreateMessageAsync_assigns_a_message_id_and_stores_the_message()
    {
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);

        var stored = await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "hi"), CancellationToken.None);

        stored.MessageId.Should().NotBeNullOrEmpty();
        var round = await sut.GetMessageAsync(conv, stored.MessageId!, CancellationToken.None);
        round.Text.Should().Be("hi");
    }

    [Test]
    public async Task InvokeAgentAsync_appends_the_reply_to_the_conversation()
    {
        var sut = CreateSut("Researcher");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "q"), CancellationToken.None);

        await foreach (var _ in sut.InvokeAgentAsync("Researcher", null, conv, [], null, CancellationToken.None)) { }

        var all = new List<ChatMessage>();
        await foreach (var m in sut.GetMessagesAsync(conv, null, null, null, false, CancellationToken.None))
        {
            all.Add(m);
        }

        all.Should().HaveCount(2);
        all[1].Role.Should().Be(ChatRole.Assistant);
        all[1].Text.Should().Be("reply from Researcher");
    }

    [Test]
    public async Task InvokeAgentAsync_tolerates_null_messages()
    {
        // The engine passes null when the YAML action has no `input:` block.
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);

        var act = async () =>
        {
            await foreach (var _ in sut.InvokeAgentAsync("A", null, conv, null!, null, CancellationToken.None)) { }
        };

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task InvokeAgentAsync_throws_a_helpful_error_for_an_unknown_agent()
    {
        var sut = CreateSut("Known");
        var act = async () =>
        {
            await foreach (var _ in sut.InvokeAgentAsync("Missing", null, null, [], null, CancellationToken.None)) { }
        };

        await act.Should().ThrowAsync<InvalidOperationException>()
                 .WithMessage("*Missing*Known*");
    }

    [Test]
    public async Task GetMessagesAsync_honours_newestFirst_and_limit()
    {
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "one"), CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "two"), CancellationToken.None);

        var texts = new List<string>();
        await foreach (var m in sut.GetMessagesAsync(conv, 1, null, null, true, CancellationToken.None))
        {
            texts.Add(m.Text);
        }

        texts.Should().Equal("two");
    }
}
```

`StubAgent` — минимальный наследник `AIAgent`, отдающий один `AgentResponseUpdate` с заданным текстом. Положить в `tests/AiAgetnsWorkflowV2.Tests/Fakes/StubAgent.cs`.

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter OllamaResponseAgentProviderTests`
Expected: FAIL.

- [ ] **Step 3: Реализовать провайдер**

Код — из спайка (`docs/research-v2/06-spike-yaml-root.md` §3.3), приведённый к конвенциям проекта: приватные поля без `_`, `ConfigureAwait(false)`, потокобезопасный стор (`ConcurrentDictionary`, поскольку движок может звать провайдер из нескольких executor'ов).

```csharp
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Feeds locally built <see cref="AIAgent"/> instances to the declarative engine.
/// The base contract is shaped around the OpenAI Responses API, so the conversation
/// store is emulated in memory here.
/// </summary>
public sealed class OllamaResponseAgentProvider : ResponseAgentProvider
{
    private readonly IReadOnlyDictionary<string, AIAgent> agents;
    private readonly ConcurrentDictionary<string, List<ChatMessage>> store = new(StringComparer.Ordinal);
    private int counter;

    public OllamaResponseAgentProvider(IReadOnlyDictionary<string, AIAgent> agents) => this.agents = agents;

    public override Task<string> CreateConversationAsync(CancellationToken cancellationToken)
    {
        var id = "conv-" + Interlocked.Increment(ref this.counter);
        this.store[id] = [];
        return Task.FromResult(id);
    }

    public override Task<ChatMessage> CreateMessageAsync(
        string conversationId, ChatMessage conversationMessage, CancellationToken cancellationToken)
    {
        conversationMessage.MessageId ??= Guid.NewGuid().ToString("N");
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            bucket.Add(conversationMessage);
        }

        return Task.FromResult(conversationMessage);
    }

    public override Task<ChatMessage> GetMessageAsync(
        string conversationId, string messageId, CancellationToken cancellationToken)
    {
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            var found = bucket.FirstOrDefault(m => m.MessageId == messageId)
                ?? throw new InvalidOperationException(
                    $"Message '{messageId}' not found in conversation '{conversationId}'.");
            return Task.FromResult(found);
        }
    }

    public override async IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId,
        string? agentVersion,
        string? conversationId,
        // Nullable: the base contract annotates this parameter as nullable, and the engine
        // really does pass null when the YAML action has no `input:` block. Declaring it
        // non-nullable here produces CS8765.
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!this.agents.TryGetValue(agentId, out var agent))
        {
            throw new InvalidOperationException(
                $"Unknown agent '{agentId}'. Known agents: {string.Join(", ", this.agents.Keys)}.");
        }

        var history = new List<ChatMessage>();
        if (conversationId is not null)
        {
            var bucket = this.Bucket(conversationId);
            lock (bucket)
            {
                history.AddRange(bucket);
            }
        }

        // `messages` is null when the YAML action carries no `input:` block.
        foreach (var message in messages ?? [])
        {
            if (!history.Contains(message))
            {
                history.Add(message);
            }
        }

        List<AgentResponseUpdate> collected = [];
        await foreach (var update in agent
            .RunStreamingAsync(history, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
        {
            update.AuthorName ??= agentId;
            collected.Add(update);
            yield return update;
        }

        if (conversationId is not null && collected.Count > 0)
        {
            var text = string.Concat(collected.Select(u => u.Text));
            var reply = new ChatMessage(ChatRole.Assistant, text)
            {
                AuthorName = agentId,
                MessageId = Guid.NewGuid().ToString("N"),
            };

            var bucket = this.Bucket(conversationId);
            lock (bucket)
            {
                bucket.Add(reply);
            }
        }
    }

    public override async IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId,
        int? limit,
        string? after,
        string? before,
        bool newestFirst,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<ChatMessage> snapshot;
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            snapshot = [.. bucket];
        }

        IEnumerable<ChatMessage> sequence = snapshot;
        if (newestFirst)
        {
            sequence = sequence.Reverse();
        }

        if (limit is > 0)
        {
            sequence = sequence.Take(limit.Value);
        }

        foreach (var message in sequence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return message;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private List<ChatMessage> Bucket(string conversationId) =>
        this.store.GetOrAdd(conversationId, _ => []);
}
```

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter OllamaResponseAgentProviderTests`
Expected: PASS, 6 кейсов.

- [ ] **Step 5: Commit**

```bash
git add src-v2/Declarative/OllamaResponseAgentProvider.cs tests/AiAgetnsWorkflowV2.Tests/Declarative/OllamaResponseAgentProviderTests.cs tests/AiAgetnsWorkflowV2.Tests/Fakes/StubAgent.cs
git commit -m "feat(v2): ResponseAgentProvider over local AIAgent instances"
```

---

## Task 5: WorkflowRunner, sanity-check и цикл событий

**Files:**
- Create: `src-v2/Declarative/WorkflowSchemaException.cs`, `src-v2/Declarative/WorkflowRunner.cs`
- Modify: `src-v2/Program.cs` (подключить запуск)
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/WorkflowRunnerTests.cs`
- Test data: `tests/AiAgetnsWorkflowV2.Tests/TestData/two-say.yaml`, `.../garbage-root.yaml`

**Interfaces:**
- Consumes: `AgentCatalog` (Task 3), `OllamaResponseAgentProvider` (Task 4), `IHostFunctionRegistry` (Task 6).
- Produces: `WorkflowRunner.RunAsync(string yamlPath, string input, CancellationToken) → Task<string>` — возвращает текст последнего `WorkflowOutputEvent`.

- [ ] **Step 1: Написать падающий тест на sanity-check**

```csharp
[Test]
public async Task RunAsync_throws_when_the_graph_degenerates()
{
    // A garbage root key builds a single-executor graph without any exception —
    // this is the engine's silent-failure mode and the check must catch it.
    var runner = CreateRunner(expectedExecutorCount: 4);
    var act = async () => await runner.RunAsync(DataPath("garbage-root.yaml"), "hi", CancellationToken.None);

    await act.Should().ThrowAsync<WorkflowSchemaException>()
             .WithMessage("*expected 4*got 1*");
}

[Test]
public async Task RunAsync_accepts_a_graph_with_the_expected_executor_count()
{
    var runner = CreateRunner(expectedExecutorCount: 4);
    var result = await runner.RunAsync(DataPath("two-say.yaml"), "hi", CancellationToken.None);
    result.Should().NotBeNull();
}
```

`two-say.yaml` — два `SendActivity`, значит 2 + 2 = 4 executor'а. `garbage-root.yaml` — `kind: Workflow` плюс мусорный ключ верхнего уровня, даёт 1 executor.

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter WorkflowRunnerTests`
Expected: FAIL.

- [ ] **Step 3: Реализовать `WorkflowSchemaException`**

```csharp
namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Raised when a YAML file builds into a graph that does not match its declared shape.
/// The 1.13.0 engine ignores unrecognised keys below the root without any error, so a
/// malformed file silently produces a degenerate one-executor graph.
/// </summary>
public sealed class WorkflowSchemaException : Exception
{
    public WorkflowSchemaException(string message) : base(message) { }
}
```

- [ ] **Step 4: Реализовать `WorkflowRunner`**

```csharp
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
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<WorkflowRunner> logger;

    public WorkflowRunner(
        AgentCatalog catalog,
        IHostFunctionRegistry functions,
        RequestInfoHandler requestHandler,
        ILoggerFactory loggerFactory)
    {
        this.catalog = catalog;
        this.functions = functions;
        this.requestHandler = requestHandler;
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

        var options = new DeclarativeWorkflowOptions(new OllamaResponseAgentProvider(catalogResult.Agents))
        {
            LoggerFactory = this.loggerFactory,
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
```

- [ ] **Step 5: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter WorkflowRunnerTests`
Expected: PASS, 2 кейса.

- [ ] **Step 6: Дописать `Program.Main`**

Заменить `// Wired up in Task 5.` на:

```csharp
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
```

И зарегистрировать в `ConfigureServices`:

```csharp
        services.AddSingleton<ContextBudgetConfiguration>(sp =>
            sp.GetRequiredService<IConfiguration>().GetSection("ContextBudget")
              .Get<ContextBudgetConfiguration>() ?? new ContextBudgetConfiguration());
        services.AddSingleton<IOllamaChatClientFactory, OllamaChatClientFactory>();
        services.AddSingleton<AgentCatalog>();
        services.AddSingleton<RequestInfoHandler>();
        services.AddSingleton<WorkflowRunner>();
```

- [ ] **Step 7: Собрать**

Run: `dotnet build src-v2/ -o <scratchpad>/build-task5`
Expected: `Build succeeded`.

- [ ] **Step 8: Commit**

```bash
git add src-v2/Declarative/WorkflowRunner.cs src-v2/Declarative/WorkflowSchemaException.cs src-v2/Program.cs tests/AiAgetnsWorkflowV2.Tests/Declarative/WorkflowRunnerTests.cs tests/AiAgetnsWorkflowV2.Tests/TestData/two-say.yaml tests/AiAgetnsWorkflowV2.Tests/TestData/garbage-root.yaml
git commit -m "feat(v2): workflow runner with degenerate-graph guard"
```

---

## Task 6: Мост в C# — HostFunctionRegistry, RequestInfoHandler, агрегаторы, RunConcurrentAgents

**Files:**
- Create: `src-v2/Declarative/HostFunctionRegistry.cs`, `src-v2/Declarative/RequestInfoHandler.cs`
- Create: `src-v2/Declarative/Functions/Aggregators.cs`, `src-v2/Declarative/Functions/ConcurrentFunction.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/AggregatorsTests.cs`, `.../RequestInfoHandlerTests.cs`

**Interfaces:**
- Produces:
  - `IHostFunctionRegistry { IReadOnlyList<AIFunction> Functions; bool TryGet(string name, out AIFunction fn); }`
  - `RequestInfoHandler.HandleAsync(StreamingRun, RequestInfoEvent, IHostFunctionRegistry, CancellationToken)`
  - `Aggregators.Collect / Merge / Vote` — все типа `Func<IList<List<ChatMessage>>, List<ChatMessage>>`
  - функция `RunConcurrentAgents(string agentNames, string prompt, string strategy) → string`

- [ ] **Step 1: Написать падающие тесты на агрегаторы**

Портировать `tests/AiAgetnsWorkflow.Tests/Services/ConcurrentAggregationTests.cs` (10 кейсов: collect / merge / vote / неизвестная стратегия, MergeAggregator, VoteAggregator включая ничью), поменяв namespace и имена типов на `Aggregators`.

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter AggregatorsTests`
Expected: FAIL.

- [ ] **Step 3: Реализовать агрегаторы**

Перенести логику `MergeAggregator` (склейка `"author: text"`) и `VoteAggregator` (группировка по нормализованному тексту, побеждает самый частый, ничья — порядок участников) из `src/Services/Executors/ConcurrentWorkflowExecutor.cs`. `Collect` — `null`, то есть поведение SDK по умолчанию. Неизвестная стратегия → `WorkflowValidationException`.

- [ ] **Step 4: Реализовать `HostFunctionRegistry`**

Словарь `AIFunction` по имени (case-insensitive), собирается из зарегистрированных в DI функций. Дубли → `WorkflowValidationException` на старте.

- [ ] **Step 5: Реализовать `RequestInfoHandler`**

Код — из спайка §4.2, приведённый к конвенциям. Критично сохранить `Unwrap`: `AIFunction.InvokeAsync` возвращает `JsonElement`, а `FormulaValueExtensions.ToFormula` бросает `Unsupported variable type: JsonElement`.

```csharp
private static object? Unwrap(object? value) => value is JsonElement element
    ? element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => element.GetRawText(),
    }
    : value;
```

Если имя функции не найдено — вернуть в `FunctionResultContent` текст ошибки, **не бросать**: иначе workflow повиснет, не получив ответа.

- [ ] **Step 6: Написать тест на `RequestInfoHandler`**

Проверить: (а) `JsonElement`-строка разворачивается в `string`; (б) неизвестное имя функции даёт ответ с текстом ошибки, а не исключение; (в) `SendResponseAsync` вызывается ровно один раз.

- [ ] **Step 7: Реализовать `RunConcurrentAgents`**

```csharp
// Signature exposed to YAML:
//   functionName: RunConcurrentAgents
//   arguments: { agentNames: "A,B,C", prompt: "...", strategy: "merge" }
```

Тело: распарсить имена, взять `AIAgent` из каталога, `AgentWorkflowBuilder.BuildConcurrent(agents, Aggregators.Resolve(strategy))`, прогнать через `InProcessExecution.RunAsync`, вернуть склеенный текст.

- [ ] **Step 8: Запустить все тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/`
Expected: PASS.

- [ ] **Step 9: Commit**

```bash
git add src-v2/Declarative/HostFunctionRegistry.cs src-v2/Declarative/RequestInfoHandler.cs src-v2/Declarative/Functions/Aggregators.cs src-v2/Declarative/Functions/ConcurrentFunction.cs tests/AiAgetnsWorkflowV2.Tests/Declarative/AggregatorsTests.cs tests/AiAgetnsWorkflowV2.Tests/Declarative/RequestInfoHandlerTests.cs
git commit -m "feat(v2): host function bridge, aggregators, concurrent fan-out"
```

---

## Task 7: RunMagentic

**Files:**
- Create: `src-v2/Declarative/Functions/MagenticFunction.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/MagenticFunctionTests.cs`

**Interfaces:**
- Consumes: каталог агентов, `Aggregators` не нужен.
- Produces: функция `RunMagentic(string managerAgent, string participantAgents, string task, int maxRounds, int maxStalls, int maxResets, bool requirePlanSignoff) → string`.

- [ ] **Step 1: Написать падающий тест**

Проверить на подставных агентах, что: (а) билдер получает участников в заданном порядке; (б) неизвестное имя менеджера даёт `WorkflowValidationException` с перечислением известных; (в) `maxRounds <= 0` отклоняется.

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter MagenticFunctionTests`
Expected: FAIL.

- [ ] **Step 3: Реализовать**

```csharp
var builder = AgentWorkflowBuilder.CreateMagenticBuilderWith(managerAgent)
    .AddParticipants(participants)
    .WithMaxRounds(maxRounds)
    .WithMaxStalls(maxStalls)
    .WithMaxResets(maxResets)
    .RequirePlanSignoff(requirePlanSignoff);

var workflow = builder.Build();
```

Затем прогон через `InProcessExecution.RunStreamingAsync` и сбор результата. Дополнительно логировать `MagenticPlanCreatedEvent` и `MagenticProgressLedgerUpdatedEvent`, если они приходят.

> Менеджеру нужна модель, умеющая JSON. `glm-5.2` умеет. При смене модели проверять это отдельно — в V1 на `gpt-oss` менеджер не работал.

- [ ] **Step 4: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter MagenticFunctionTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src-v2/Declarative/Functions/MagenticFunction.cs tests/AiAgetnsWorkflowV2.Tests/Declarative/MagenticFunctionTests.cs
git commit -m "feat(v2): magentic orchestration exposed as a host function"
```

---

## Task 8: RunDeepResearch

**Files:**
- Copy+adapt: `src/Services/DeepResearchOrchestrator.cs` → `src-v2/Declarative/Functions/DeepResearchOrchestrator.cs`
- Copy: `src/Models/DeepResearchConfiguration.cs`, `ResearchPlanItem.cs`, `ResearchFinding.cs`, `ResearchSource.cs`
- Create: `src-v2/Declarative/Functions/DeepResearchFunction.cs`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/DeepResearchBudgetTests.cs`

- [ ] **Step 1: Портировать тесты бюджета**

Скопировать `tests/AiAgetnsWorkflow.Tests/Services/DeepResearchBudgetTests.cs` (6 кейсов на `BuildFindingsDigest` и `SelectFindingsWithinBudget`).

- [ ] **Step 2: Запустить, убедиться что падает**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter DeepResearchBudgetTests`
Expected: FAIL.

- [ ] **Step 3: Портировать оркестратор**

Перенести 703 строки. Изменения строго минимальные:
- namespace и using;
- приватные поля `_factory` / `_logger` → `factory` / `logger` с обращением через `this.` (единственное место в V1, нарушающее конвенцию);
- сборка агентов идёт не через `IAgentFactory` V1, а через `IChatClient.AsAIAgent(...)` из Task 3;
- `historyWindowOverride` для `ChatReducerWindow` — через отдельный `TokenTrimmingChatClient` с переопределённым окном.

Логику пайплайна (Clarifier → Planner → Researcher×N → Critic → Synthesizer), толерантный парсинг JSON и сессии **не менять**.

- [ ] **Step 4: Обернуть в host-функцию**

`RunDeepResearch(string topic) → string`, конфигурация читается из sidecar-файла workflow.

- [ ] **Step 5: Запустить тесты**

Run: `dotnet test tests/AiAgetnsWorkflowV2.Tests/ --filter DeepResearchBudgetTests`
Expected: PASS, 6 кейсов.

- [ ] **Step 6: Commit**

```bash
git add src-v2/Declarative/Functions/DeepResearchOrchestrator.cs src-v2/Declarative/Functions/DeepResearchFunction.cs src-v2/Models/ tests/AiAgetnsWorkflowV2.Tests/Declarative/DeepResearchBudgetTests.cs
git commit -m "feat(v2): deep research orchestrator as a host function"
```

---

## Task 9: MCP и доменные плагины

**Files:**
- Copy: `src/Services/McpClientPool.cs`, `src/Models/McpServerConfiguration.cs`, `src/Exceptions/McpServer*.cs`, `src/Services/EnvVarSubstitution.cs`
- Copy: `src/Plugins/TimePlugin.cs`, `WeatherPlugin.cs`, `SerperSearchPlugin.cs`
- Create: подключение `DefaultMcpToolHandler` к `DeclarativeWorkflowOptions.McpToolHandler`
- Test: портировать `McpClientPoolTests.cs`, `EnvVarSubstitutionTests.cs`, `AgentPluginRegistryTests.cs`

> `TavilySearchPlugin` не переносить: не используется ни одним workflow (находка R4).

- [ ] **Step 1: Портировать тесты** (5 + 5 + 4 = 14 кейсов), запустить — FAIL.
- [ ] **Step 2: Скопировать файлы, поправить namespace.**
- [ ] **Step 3: Подключить `DefaultMcpToolHandler`** из `Microsoft.Agents.AI.Workflows.Declarative.Mcp` в `WorkflowRunner`, чтобы заработал action `InvokeMcpTool`.
- [ ] **Step 4: Зарегистрировать плагины в `HostFunctionRegistry`.**
- [ ] **Step 5: Запустить тесты** — PASS.
- [ ] **Step 6: Commit**

```bash
git commit -m "feat(v2): MCP pool and domain plugins"
```

---

## Task 10: Логгер активности агентов

**Files:**
- Copy+adapt: `src/Services/AgentActivityLogger.cs`, `src/Interfaces/IAgentActivityLogger.cs`, `src/Models/AgentActivityKind.cs`, `src/Services/DefaultConsoleWriter.cs`
- Test: портировать `AgentActivityLoggerTests.cs` (11 кейсов) из `tests/MagenticWorkflowApp.Tests`

Перевести на события нового движка: `AgentResponseUpdateEvent`, `AgentResponseEvent`, `MessageActivityEvent`, `WorkflowOutputEvent`, `ExecutorFailedEvent`, `WorkflowErrorEvent`, `MagenticPlanCreatedEvent`, `MagenticProgressLedgerUpdatedEvent`. Буферизацию чанков, `ActivitySource`/`Meter` и `SafeRun` сохранить.

- [ ] **Step 1: Портировать тесты**, запустить — FAIL.
- [ ] **Step 2: Адаптировать логгер.**
- [ ] **Step 3: Подключить в `WorkflowRunner`** вместо прямых `Console.Write`.
- [ ] **Step 4: Запустить тесты** — PASS.
- [ ] **Step 5: Commit**

```bash
git commit -m "feat(v2): agent activity logger on the new event stream"
```

---

## Tasks 11–17: Конвертация 11 workflow

Общая процедура для каждого файла — одинаковая, поэтому она описана здесь один раз, а дальше идут точные спецификации.

**Процедура (выполнять для каждого файла):**

- [ ] **Шаг A.** Прочитать исходный `src/workflow-<name>.json`.
- [ ] **Шаг B.** Написать `src-v2/workflows/workflow-<name>.yaml`, используя **только** конструкции из кукбука.
- [ ] **Шаг C.** Написать `src-v2/workflows/workflow-<name>.agents.yaml`: перенести `name`, `description`, `instructions` каждого агента дословно. Поле `model` **не указывать** — берётся глобальное `glm-5.2`.

  `expectedExecutorCount` вычислить **из текста YAML, до первой сборки**: `2` (корень + триггер) + число всех действий на всех уровнях вложенности + служебные узлы вложенных конструкций (`Foreach` добавляет 4: `_Start`, `_Next`, `_End`, `_Post`; для `ConditionGroup` число определить один раз на первом же файле с ветвлением и переиспользовать). Записать это число и **рядом в комментарии — как оно получено**.

- [ ] **Шаг D.** Собрать граф, распечатать `ReflectExecutors()`.

  **Если фактическое число не совпало с вычисленным — это дефект, а не повод переписать число.** Разобраться: либо YAML неверен и часть действий проглочена молча, либо неверна модель подсчёта служебных узлов. Исправлять число в sidecar можно только после того, как установлена и записана причина расхождения; тогда же обновить правило подсчёта в шаге C.

- [ ] **Шаг E.** Сверить поимённо: каждый `id` действия из YAML обязан присутствовать среди ключей `ReflectExecutors()`. Пропавший id — тихо проглоченное действие.
- [ ] **Шаг F.** Добавить файл в тест `AllWorkflowsBuildTests` (Task 18).
- [ ] **Шаг G.** Commit по точным путям двух файлов.

**Правила конвертации, общие для всех:**

- Каждый `InvokeAzureAgent` получает `conversationId: =System.ConversationId`.
- У первого агента в цепочке — `input: { messages: =System.LastMessage.Text }`; у последующих блок `input:` опускается.
- Последнее действие цепочки — `SendActivity` с `activity: "{Last(Local.<LastAgentOut>).Text}"`.
- `id` действий — snake_case, производные от имени агента: `invoke_data_collector`.
- Исходное поле `task` из JSON становится значением по умолчанию для входа: кладётся в `SetTextVariable` первым действием.

### Правило по инструментам агента (действует на все конвертации)

В V1 инструмент принадлежал агенту (`plugins: ["TimePlugin"]`), и модель сама решала, вызывать ли его, сколько раз и с какими аргументами. Воспроизводить это действием `InvokeFunctionTool` **нельзя**: оно превращает вызов в фиксированный шаг графа с заранее прописанными аргументами, а агент инструмента вообще не видит.

Поэтому sidecar получает секцию `plugins:` у агента — рядом с уже существующей `mcpServers:`, обе кладутся в `ChatOptions.Tools`:

```yaml
agents:
  - name: WeatherAgent
    instructions: |
      Report the weather for Moscow and Tokyo.
    plugins: [GetWeather]
```

Имена — те, под которыми функции зарегистрированы в `IHostFunctionRegistry`: `GetCurrentTime`, `GetWeather`, `google_search`.

`InvokeFunctionTool` остаётся для того, для чего он и нужен: вызова host-функций как шага графа — `RunConcurrentAgents`, `RunMagentic`, `RunDeepResearch`.

Правило простое: **инструмент, который в V1 принадлежал агенту, в V2 остаётся у агента.**

### Task 11: `sequential` и `with-plugins`

`workflow-sequential.yaml` — 4 агента в цепочке `DataCollectorAgent → ResearchAnalystAgent → SecurityExpertAgent → ReportWriterAgent`, плюс финальный `SendActivity`. Действий: 1 (`SetTextVariable` задачи) + 4 + 1 = 6 → **8 executor'ов**.

`workflow-with-plugins.yaml` — цепочка `ClockAgent → WeatherAgent → BriefingAgent`. `ClockAgent` предваряется `InvokeFunctionTool` с `functionName: GetCurrentTime`, `WeatherAgent` — двумя вызовами `GetWeather` (Moscow, Tokyo). Точное число executor'ов зафиксировать по факту сборки.

### Task 12: `with-mcp` и `mixed`

**Действие `InvokeMcpTool` здесь неприменимо.** Установлено декомпиляцией в Task 9: `Microsoft.Agents.ObjectModel.InvokeMcpTool` имеет поля `ServerLabel`, `ServerUrl`, `ToolName`, `RequireApproval`, `Connection`, `Headers`, `Arguments` — поля под команду запуска нет, `IMcpToolHandler.InvokeToolAsync` принимает только `serverUrl`, а кеш-ключ `DefaultMcpToolHandler` построен вокруг HTTP-заголовков. Транспорт stdio не поддерживается ни в каком виде, а обе конвертируемые конфигурации V1 используют именно его (`npx -y @modelcontextprotocol/server-filesystem ${MCP_FS_ROOT}`).

Поэтому MCP-инструменты привязываются **к агенту**, как и в V1 (`mcpServers` в описании агента) — это делает Task 9b. В самих YAML-графах остаются обычные цепочки `InvokeAzureAgent`.

`workflow-with-mcp.yaml` — один `FsAgent` со ссылкой на сервер `filesystem` в sidecar. Требуется `MCP_FS_ROOT` в окружении; при отсутствии — понятная ошибка от `EnvVarSubstitution`.

`workflow-mixed.yaml` — `TimestamperAgent` (плагин) → `FileListerAgent` (MCP) → `AnalystAgent` → `SummaryAgent`. Единственный файл, покрывающий все виды инструментов сразу — держать его как основной smoke-сценарий.

---

## Task 9b: привязка MCP-инструментов к агенту

Появилась по итогам Task 9. Без неё `with-mcp` и `mixed` не конвертируются, а перенесённый `McpClientPool` остаётся мёртвым кодом.

**Files:**
- Modify: `src-v2/Ai/AgentDefinition.cs` — добавить `List<string>? McpServers`
- Modify: `src-v2/Ai/AgentCatalog.cs` — резолв инструментов в `ChatOptions.Tools`
- Modify: `src-v2/Program.cs` — регистрация `IMcpClientPool`
- Test: `tests/AiAgetnsWorkflowV2.Tests/Ai/AgentCatalogMcpTests.cs`

**Interfaces:**
- Consumes: `IMcpClientPool.RegisterServersAsync(...)`, `GetToolsAsync(IEnumerable<string> names) → IReadOnlyList<AITool>` (Task 9); `EnvVarSubstitution` (Task 9).
- Produces: расширенный формат sidecar.

Формат sidecar после изменения:

```yaml
expectedExecutorCount: 4
mcpServers:
  - name: filesystem
    transport: stdio
    command: npx
    args: ["-y", "@modelcontextprotocol/server-filesystem", "${MCP_FS_ROOT}"]
    startupTimeoutSeconds: 30
agents:
  - name: FsAgent
    instructions: |
      List the files in the data directory.
    mcpServers: [filesystem]
```

- [ ] **Step 1:** Написать падающий тест: агент со ссылкой на объявленный сервер получает его инструменты в `ChatOptions.Tools`; ссылка на необъявленный сервер даёт `WorkflowValidationException` с именем сервера.
- [ ] **Step 2:** Запустить, убедиться что падает.
- [ ] **Step 3:** Добавить `McpServers` в `AgentDefinition` и `List<McpServerConfiguration>? McpServers` в `AgentSidecar`.
- [ ] **Step 4:** В `AgentCatalog.LoadAsync` — прогнать значения через `EnvVarSubstitution`, один раз вызвать `RegisterServersAsync`, затем на каждого агента `GetToolsAsync` и положить результат в `ChatOptions.Tools`.
- [ ] **Step 5:** Зарегистрировать `IMcpClientPool` в `Program.ConfigureServices`.
- [ ] **Step 6:** Прогнать тесты, убедиться что зелёные и предупреждений нет.
- [ ] **Step 7:** Commit.

Без ссылок на MCP формат sidecar остаётся прежним — секция `mcpServers` опциональна, и агенты без неё работают как раньше.

### Task 13: `conditional`

Статические рёбра `TicketAnalyzerAgent → TicketClassifierAgent`, затем `ConditionGroup` на три ветки, каждая — свой `InvokeAzureAgent`, все три сходятся на `ResponseGeneratorAgent`.

> **Выполнено в Task 13.** Пример ниже приведён к тому, что реально собралось и прошло проверку
> исполнением. В первой редакции он содержал два дефекта: обратный порядок операндов `in`
> (собирается чисто, но ни одна ветка никогда не истинна) и `elseActions`, ведущий на
> `GeneralInquiryAgent`. Фактический фолбэк V1 — `edge.ToOptions[0]`, то есть
> `TechnicalSupportAgent`; см. `ConditionalRoute.IsSelected` в
> `src/Services/Executors/SequentialWorkflowExecutor.cs`.

Условие ветвления — Power Fx по тексту ответа классификатора. Искомая подстрока стоит **слева** от `in`:

```yaml
- kind: ConditionGroup
  id: route_ticket
  conditions:
    - id: c_technical
      condition: ="technical" in Lower(Last(Local.ClassifierOut).Text)
      actions:
        - kind: InvokeAzureAgent
          id: invoke_technical_support
          conversationId: =System.ConversationId
          agent:
            name: TechnicalSupportAgent
          output:
            messages: Local.SpecialistOut
            autoSend: true
    - id: c_billing
      condition: ="billing" in Lower(Last(Local.ClassifierOut).Text)
      actions:
        - kind: InvokeAzureAgent
          id: invoke_billing_support
          conversationId: =System.ConversationId
          agent:
            name: BillingSupportAgent
          output:
            messages: Local.SpecialistOut
            autoSend: true
  elseActions:
    - kind: InvokeAzureAgent
      id: invoke_general_inquiry
      conversationId: =System.ConversationId
      agent:
        name: GeneralInquiryAgent
      output:
        messages: Local.SpecialistOut
        autoSend: true
```

Это **заменяет** `selectionFunction: classify_ticket_type` из V1, который в V1 вообще не был зарегистрирован и молча падал в `keywordMatch`. Поведение V2 становится явным.

### Task 14: `concurrent`

Четыре отраслевых агента вызываются одним `InvokeFunctionTool`:

```yaml
- kind: InvokeFunctionTool
  id: run_industry_panel
  functionName: RunConcurrentAgents
  requireApproval: false
  arguments:
    # Имена — ровно как в исходном JSON. В первой редакции здесь стояло выдуманное
    # TransportationAnalyst; фактическое имя — TransportAnalystAgent.
    agentNames: HealthcareAnalystAgent,FinanceAnalystAgent,EducationAnalystAgent,TransportAnalystAgent
    prompt: =System.LastMessage.Text
    strategy: merge
  output:
    result: Local.PanelOut
    autoSend: false

- kind: SendActivity
  id: say_panel
  activity: "{Local.PanelOut}"
```

Стратегия `merge` — как в V1 (`aggregationStrategy: "Merge"`). Настоящий параллелизм сохранён: внутри функции работает `AgentWorkflowBuilder.BuildConcurrent`.

### Task 15: `simple` и `config`

Оба — Magentic, конвертируются в один `InvokeFunctionTool: RunMagentic`.

`workflow-simple.yaml`: `managerAgent: Manager`, участники `TimekeeperAgent,ResearchAgent,AnalystAgent`, `maxRounds: 5`, `maxStalls: 2`, `maxResets: 1`, `requirePlanSignoff: false`.

`workflow-config.yaml`: участники `ResearcherAgent,CoderAgent`, `maxRounds: 10`, `maxStalls: 3`, `maxResets: 2`.

Агент `Manager` объявляется в sidecar как обычный агент с инструкцией координатора.

### Task 16: `sum` и `advanced`

`workflow-sum.yaml`: участники `CounterAgent,SummerAgent`, `maxRounds: 30`, `maxStalls: 3`, `maxResets: 1`.

`workflow-advanced.yaml`: 7 участников, `maxRounds: 15`, `maxStalls: 4`, `maxResets: 3`, **`requirePlanSignoff: true`**.

Про смысл этого флага (уточнено в Task 7, решение заказчика): `RequirePlanSignoff(true)` заставляет SDK поднять `RequestInfoEvent` с `MagenticPlanReviewRequest`. Человека в host-функции нет, поэтому план **утверждается автоматически**, а в лог пишется сам план и явная пометка, что одобрение прошло без участия человека. То есть в V1 флаг `enablePlanReview` не читался вовсе, а в V2 он даёт видимость плана — но не блокирующее ревью. Имя настройки обещает больше, чем она делает, поэтому оговорка обязана быть в описании функции, а не только в комментарии.

### Task 17: `deep-research`

Один `InvokeFunctionTool: RunDeepResearch` с параметрами из V1: `maxResearchIterations: 100`, `chatReducerWindow: 10`, `maxParallelResearchers: 10`, `maxClarifierTurns: 10`. Пять ролей (Clarifier, Planner, Researcher, Critic, Synthesizer) объявляются в sidecar.

---

## Task 18: Тест «все 11 YAML собираются»

**Files:**
- Test: `tests/AiAgetnsWorkflowV2.Tests/Declarative/AllWorkflowsBuildTests.cs`

Это главная защита от тихой деградации схемы.

- [ ] **Step 1: Написать тест**

```csharp
using AiAgetnsWorkflowV2.Declarative;
using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class AllWorkflowsBuildTests
{
    [Test]
    [Arguments("workflow-sequential.yaml")]
    [Arguments("workflow-with-plugins.yaml")]
    [Arguments("workflow-with-mcp.yaml")]
    [Arguments("workflow-mixed.yaml")]
    [Arguments("workflow-conditional.yaml")]
    [Arguments("workflow-concurrent.yaml")]
    [Arguments("workflow-simple.yaml")]
    [Arguments("workflow-config.yaml")]
    [Arguments("workflow-sum.yaml")]
    [Arguments("workflow-advanced.yaml")]
    [Arguments("workflow-deep-research.yaml")]
    public async Task Workflow_builds_with_the_declared_executor_count(string fileName)
    {
        var yamlPath = Path.Combine(AppContext.BaseDirectory, "workflows", fileName);
        var sidecarPath = Path.ChangeExtension(yamlPath, null) + ".agents.yaml";

        File.Exists(yamlPath).Should().BeTrue($"{fileName} must be copied to output");
        File.Exists(sidecarPath).Should().BeTrue($"{fileName} must have an agents sidecar");

        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var catalogResult = await catalog.LoadAsync(sidecarPath, CancellationToken.None);

        catalogResult.ExpectedExecutorCount.Should().BeGreaterThan(1,
            "a declared count of 0 or 1 would make the degeneration guard useless");

        var options = new DeclarativeWorkflowOptions(
            new OllamaResponseAgentProvider(catalogResult.Agents));
        using var reader = new StreamReader(yamlPath);
        var workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);

        var executorIds = workflow.ReflectExecutors().Keys.ToHashSet(StringComparer.Ordinal);

        executorIds.Should().HaveCount(catalogResult.ExpectedExecutorCount);

        // The count alone is circular if someone derives it from a broken build, so also assert
        // that every action id written in the YAML actually became an executor. A silently
        // swallowed action disappears from this set while the total may still look plausible.
        foreach (var declaredId in YamlActionIds.Extract(yamlPath))
        {
            executorIds.Should().Contain(declaredId,
                $"action '{declaredId}' is declared in {fileName} but produced no executor");
        }
    }
}
```

`YamlActionIds.Extract` — тестовый хелпер в `tests/AiAgetnsWorkflowV2.Tests/Declarative/YamlActionIds.cs`: разбирает YAML и собирает значения ключа `id` у всех узлов, у которых есть `kind`, на любой глубине (то есть id действий, но не id триггера и не id элементов `conditions`). Реализуется через `YamlDotNet` `YamlStream` — обходом дерева, без десериализации в типы.

> Именная сверка — основная защита. Совпадение числа executor'ов легко подделать, а пропавший `id` виден сразу и указывает на конкретное проглоченное действие.

- [ ] **Step 2: Запустить** — PASS, 11 кейсов.
- [ ] **Step 3: Commit**

```bash
git add tests/AiAgetnsWorkflowV2.Tests/Declarative/AllWorkflowsBuildTests.cs
git commit -m "test(v2): every workflow builds with its declared executor count"
```

---

## Task 19: Полный прогон тестов и сборка

- [ ] **Step 1:** `dotnet build src-v2/ -o <scratchpad>/build-final` → `Build succeeded`, 0 warnings.
- [ ] **Step 2:** `dotnet test tests/AiAgetnsWorkflowV2.Tests/` → все зелёные.
- [ ] **Step 3:** `dotnet build src/` → V1 по-прежнему собирается.
- [ ] **Step 4:** `dotnet test tests/AiAgetnsWorkflow.Tests/` → тесты V1 не сломаны.
- [ ] **Step 5:** Commit при необходимости.

---

## Task 20: Код-ревью

Использовать `superpowers:requesting-code-review`. Отдельно проверить:
- нет пакетов `Microsoft.SemanticKernel.*` в `src-v2`;
- приватные поля без `_`, обращение через `this.`;
- `ConfigureAwait(false)` во всех await внутри сервисов;
- нет пустых `catch`, нет `.Result` / `.Wait()`;
- культура фиксируется до построения первого workflow;
- `conversationId` присутствует в каждом `InvokeAzureAgent` во всех 11 файлах.

---

## Task 21: Smoke-прогон на Ollama Cloud — ЗАБЛОКИРОВАН

**Блокер:** текущий ключ в `src/secret.json` отдаёт `401`. Задача выполняется после того, как пользователь положит новый ключ в User Secrets:

```bash
dotnet user-secrets set "Ollama:ApiKey" "<новый ключ>" --project src-v2/
```

- [ ] **Step 1:** Проверить ключ напрямую: `POST https://ollama.com/api/chat` с `Authorization: Bearer <key>`, модель `glm-5.2`. Ожидается `200`.
- [ ] **Step 2:** `dotnet run --project src-v2/ workflows/workflow-sequential.yaml` — цепочка из 4 агентов отрабатывает.
- [ ] **Step 3:** `dotnet run --project src-v2/ workflows/workflow-mixed.yaml` — plugin + MCP + агенты в одном графе.
- [ ] **Step 4:** `dotnet run --project src-v2/ workflows/workflow-concurrent.yaml` — параллельный fan-out, стратегия merge.
- [ ] **Step 5:** `dotnet run --project src-v2/ workflows/workflow-simple.yaml` — Magentic; убедиться, что менеджер отдаёт валидный JSON.
- [ ] **Step 6:** Зафиксировать результаты в `docs/research-v2/07-smoke.md`.

---

## Self-Review

**Покрытие спеки.** Все разделы спеки имеют задачу: размещение и пакеты → Task 1; клиент Ollama и бюджет → Task 2; sidecar-каталог → Task 3; провайдер → Task 4; runner и sanity-check → Task 5; мост в C#, агрегаторы, fan-out → Task 6; Magentic → Task 7; deep research → Task 8; MCP и плагины → Task 9; логгер → Task 10; конвертация 11 файлов → Tasks 11–17; тесты → Tasks 2–4, 6–10, 18; верификация → Tasks 19–21. Раздел «что не переносится» реализуется отсутствием этих файлов в структуре.

**Заглушки.** `expectedExecutorCount` в Tasks 11–17 намеренно фиксируется по факту сборки (шаги D–E), а не угадывается: формула `N + 2` верна только для линейных списков, а `ConditionGroup` и `Foreach` порождают служебные узлы. Это процедура, а не заглушка.

**Согласованность типов.** `AgentCatalogResult` (Task 3) потребляется в Tasks 5 и 18 с теми же именами полей. `IHostFunctionRegistry` (Task 6) потребляется в Task 5 — Task 5 реализуется раньше, поэтому в нём `RequestInfoHandler` и `IHostFunctionRegistry` объявляются как заглушечные интерфейсы, а тело появляется в Task 6. **Порядок Tasks 5 и 6 при параллельном исполнении менять нельзя.**
