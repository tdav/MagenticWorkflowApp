# AiAgetnsWorkflowV2 — дизайн

Дата: 2026-08-06
Статус: **черновик, ожидает одобрения**

## 1. Цель

Новый проект `AiAgetnsWorkflowV2` рядом с существующим `src/AiAgetnsWorkflow`:

* движок — `Microsoft.Agents.AI.Workflows.Declarative` 1.13.0;
* все 11 `workflow-*.json` переведены в декларативный YAML;
* LLM — Ollama Cloud через `OllamaSharp`;
* V1 не изменяется.

## 2. Что установило исследование

Отчёты: `docs/research-v2/01..05`. Ключевые факты, проверенные по реальным DLL и XML-докам локального NuGet-кеша (не по памяти):

| Факт | Источник | Следствие для дизайна |
|---|---|---|
| `DeclarativeWorkflowBuilder` — статический, 3 метода, `Build<TInput>` синхронный; `string` в первой перегрузке = **путь к файлу** | reflection по DLL | YAML из строки — только через `new StringReader(...)` |
| Привязка агентов — `DeclarativeWorkflowOptions(ResponseAgentProvider)`; типов `IAgentProvider`/`WorkflowAgentProvider` не существует | reflection | пишем свой `ResponseAgentProvider` |
| `ResponseAgentProvider` — 5 abstract-методов, **ни одного Azure-типа**; в nuspec нет зависимостей `Azure.*` | reflection + nuspec | Foundry не нужен, Ollama подходит |
| В декларативном YAML **нет параллелизма** (ни fan-out, ни fan-in) | grep по 12 примерам + объектная модель | fan-out только через C# |
| `AgentWorkflowBuilder.BuildConcurrent(agents, Func<IList<List<ChatMessage>>,List<ChatMessage>>)` | reflection | нативный fan-out **с делегатом-агрегатором** |
| `AgentWorkflowBuilder.CreateMagenticBuilderWith(AIAgent)` + `MagenticWorkflowBuilder.{AddParticipants,WithMaxRounds,WithMaxStalls,WithMaxResets,RequirePlanSignoff}` | reflection | нативный Magentic, **SK не нужен** |
| Ошибки схемы ниже корня **игнорируются молча** → вырожденный граф из 1 executor'а | эксперимент R1 | обязателен sanity-check |
| Выражения — Power Fx, префикс `=`, пространства `Local.*` / `System.*` | исходники `PowerFx/` | conditional переносится |
| `InvokeFunctionTool`, `InvokeMcpTool`, `HttpRequestAction` — штатные action'ы | `WorkflowActionVisitor.cs` | мост в C# и MCP есть |
| OllamaSharp 5.4.30, net10.0, `IChatClient` реализован **явно** | nuget + исходники | нужен каст |
| Авторизация Ollama Cloud — `DefaultRequestHeaders["Authorization"] = "Bearer …"`; base URL `https://ollama.com` **без** `/api` | docs/advanced-configuration.md | — |
| Модель называется `glm-5.2` — **без суффикса** `:cloud` при прямом обращении к `ollama.com` | `GET https://ollama.com/api/tags` | текущее значение в `secret.json` исправить |

## 3. Принятые решения

| Вопрос | Решение |
|---|---|
| Охват YAML | все 11 в YAML; недекларативная логика — через `InvokeFunctionTool` |
| Версия пакетов | 1.13.0 (совпадает с V1, все сигнатуры проверены). Апгрейд до 1.17.0 — отдельной задачей |
| Тесты | полное покрытие: порт релевантных из 100 существующих + новые |
| Параллельность «по 5 агентов» | относится к процессу разработки, не к рантайму |

## 4. Архитектура

### 4.1 Размещение

```
src-v2/AiAgetnsWorkflowV2.csproj        # net10.0, Exe
tests/AiAgetnsWorkflowV2.Tests/         # TUnit, MTP
```

Оба добавляются в `AiAgetnsWorkflowSol.slnx`. `src/` и `tests/AiAgetnsWorkflow.Tests` не трогаются.

### 4.2 Пакеты

**Добавить:** `Microsoft.Agents.AI`, `.Workflows`, `.Workflows.Declarative`, `.Workflows.Declarative.Mcp` (все 1.13.0); `OllamaSharp` 5.4.30; `Microsoft.Extensions.AI` + `.Abstractions` 10.8.0; `Microsoft.Extensions.{DependencyInjection,Configuration,Configuration.Json,Configuration.UserSecrets,Configuration.EnvironmentVariables,Logging,Logging.Console,Http,Options.ConfigurationExtensions}` 10.0.9; `ModelContextProtocol` 1.4.0; `Microsoft.ML.Tokenizers` 2.0.0 + `.Data.Cl100kBase`; `Serilog.*` как в V1; `OpenTelemetry.*` 1.16.0.

**Не переносить:** все 7 `Microsoft.SemanticKernel.*`, `Microsoft.Agents.AI.OpenAI`, `Microsoft.Extensions.AI.OpenAI`.

> `Microsoft.Extensions.AI` поднимается до 10.8.0 (требование OllamaSharp). Версии `.AI` и `.AI.Abstractions` держать синхронными — известная проблема OllamaSharp #378.

### 4.3 Компоненты

Каждый — с одной ответственностью, тестируемый изолированно.

| Компонент | Ответственность | Зависит от |
|---|---|---|
| `Configuration/OllamaOptions` | Endpoint / Model / ApiKey | — |
| `Ai/OllamaChatClientFactory` | `OllamaApiClient` → `Bearer`-заголовок → каст в `IChatClient` → обёртка `TokenTrimmingChatClient` | `OllamaOptions` |
| `Ai/TokenTrimmingChatClient`, `Ai/TokenEstimator` | бюджет контекста (**порт из V1 без изменений**) | — |
| `Ai/AgentCatalog` | читает `workflow-X.agents.yaml` → `IReadOnlyDictionary<string, AIAgent>` через `IChatClient.AsAIAgent(...)` | фабрика |
| `Declarative/OllamaResponseAgentProvider` | 5 методов `ResponseAgentProvider`; in-memory conversation store; резолв `agentId` → `AIAgent` | `AgentCatalog` |
| `Declarative/WorkflowRunner` | `Build` → sanity-check → `InProcessExecution.RunStreamingAsync` → цикл событий | провайдер, инструменты |
| `Declarative/FunctionTools/ConcurrentTool` | `BuildConcurrent(agents, aggregator)` | — |
| `Declarative/FunctionTools/Aggregators` | Collect / Merge / Vote как три `Func<IList<List<ChatMessage>>,List<ChatMessage>>` | — |
| `Declarative/FunctionTools/MagenticTool` | `CreateMagenticBuilderWith(...)…Build()` | — |
| `Declarative/FunctionTools/DeepResearchTool` | порт `DeepResearchOrchestrator` (703 строки) | — |
| `Declarative/FunctionTools/DomainPlugins` | 4 плагина из V1 | — |
| `Mcp/McpClientPool` | порт из V1; подключается к `DeclarativeWorkflowOptions.McpToolHandler` через `DefaultMcpToolHandler` | — |
| `Observability/AgentActivityLogger` | адаптация V1 под `AgentResponseUpdateEvent`, `MagenticPlanCreatedEvent`, `MagenticProgressLedgerUpdatedEvent`, `WorkflowOutputEvent` | — |
| `Program.cs` | DI, `args[0]` = имя YAML | всё |

### 4.4 Поток выполнения

```
args[0] → workflow-X.yaml
        → AgentCatalog(workflow-X.agents.yaml) → Dictionary<string, AIAgent>
        → OllamaResponseAgentProvider(catalog)
        → DeclarativeWorkflowOptions { McpToolHandler, Configuration, LoggerFactory }
        → DeclarativeWorkflowBuilder.Build<string>(path, options)
        → sanity-check: ReflectExecutors().Count == ожидаемое
        → InProcessExecution.RunStreamingAsync(workflow, input)
        → await foreach (WorkflowEvent) → AgentActivityLogger
```

### 4.5 Sidecar-файл агентов

Декларативная схема ссылается на агента **только по имени** (`agent.name`) — места для объявления агентов в ней нет. Поэтому каждая конфигурация — пара файлов:

```
workflow-sequential.yaml          # декларативный граф
workflow-sequential.agents.yaml   # name / model / instructions / tools
```

Пара, а не один общий каталог: в V1 у каждого JSON свои агенты, общий файл дал бы коллизии имён.

`workflow-X.agents.yaml` также хранит `expectedExecutorCount` — опору для sanity-check из 4.4.

### 4.6 Обработка ошибок

* Молчаливая деградация схемы — главный риск движка. `WorkflowRunner` сравнивает `ReflectExecutors().Count` с `expectedExecutorCount` и бросает `WorkflowSchemaException`, если не совпало.
* Битый корень движок ловит сам: `DeclarativeModelException`.
* Специфичные исключения первыми (`FileNotFoundException`, `YamlException`), затем `Exception` — конвенция V1.
* Пустых `catch { }` нет.

## 5. Конвертация 11 конфигураций

| Источник | Что в YAML | Чем закрывается недекларативная часть |
|---|---|---|
| `sequential` | цепочка `InvokeAzureAgent` | — |
| `with-plugins` | цепочка + `InvokeFunctionTool` | плагины V1 |
| `with-mcp` | цепочка + `InvokeMcpTool` | `DefaultMcpToolHandler` |
| `mixed` | цепочка + оба вида инструментов | — |
| `conditional` | `ConditionGroup` + Power Fx | заменяет `selectionFunction` |
| `concurrent` | `InvokeFunctionTool: RunConcurrentAgents` | `BuildConcurrent` + Collect/Merge/Vote |
| `simple`, `config`, `sum`, `advanced` | `InvokeFunctionTool: RunMagentic` | `MagenticWorkflowBuilder` |
| `deep-research` | `InvokeFunctionTool: RunDeepResearch` | порт оркестратора |

## 6. Что не переносится

`WorkflowVisualizer` (490 строк) — в коробке есть `Workflow.ToMermaidString()`. `WorkflowJsonLoader` (231), `SimulatedWorkflowExecutor` (206), графовые части Sequential/Concurrent-executors, модели графа. Мёртвые настройки: `thinkingBudgetTokens`, `confidenceThreshold`, `allowMultiple`, `Ollama:DefaultModelId`, `SaveVisualizationToFile`, `TavilySearchPlugin`, секция `DeepResearch` в appsettings.

Отдельно: `enablePlanReview` в V1 был мёртв, в V2 оживает как `MagenticWorkflowBuilder.RequirePlanSignoff`.

## 7. Тесты

Проект `tests/AiAgetnsWorkflowV2.Tests` на TUnit (как V1).

| Область | Что проверяем |
|---|---|
| Schema sanity | все 11 YAML собираются и дают ожидаемое число executor'ов — защита от тихой деградации |
| `OllamaResponseAgentProvider` | семантика conversation-стора: создание, добавление, чтение с `limit`/`after`/`before`/`newestFirst` |
| `AgentCatalog` | разбор sidecar, ошибка на неизвестном имени агента |
| Агрегаторы | Collect / Merge / Vote на подготовленных наборах |
| `TokenTrimmingChatClient`, `TokenEstimator` | порт тестов V1 |
| Function tools | контракты вызова из YAML |
| Power Fx-условия | ветвление `conditional` на граничных входах |

Существующие тесты V1 не изменяются. Отдельным пунктом: `tests/MagenticWorkflowApp.Tests` не подключён к `.slnx` — предлагается подключить или удалить, но **вне рамок этой работы**.

## 8. Риски

| Риск | Митигация |
|---|---|
| **Корень YAML**: R1 экспериментально собрал граф через `beginDialog:`, R2 нашёл в докaх `trigger.actions`. Расхождение не разрешено | Спайк №0 до написания 11 YAML: собрать оба варианта, сравнить `ReflectExecutors().Count` |
| Тихая потеря ошибок схемы | sanity-check + тесты |
| `ResponseAgentProvider` официально «not supported» для non-Responses-API агентов | эмуляция conversation-стора; запасной путь — `AgentWorkflowBuilder.BindAsExecutor` |
| Документация MS расходится с реализацией (`If` vs `ConditionGroup`, `activity.text` vs скаляр) | ориентир — исходники и примеры, не текст статьи |
| Ключ Ollama лежит открытым в `secret.json` | перенести в User Secrets; `secret.json` оставить как fallback |
| API движется быстро (1.13.0 → 1.17.0) | версии зафиксированы явно |

## 9. Skills и агенты

### Skills

`superpowers:brainstorming` (выполнен) → `superpowers:writing-plans` → `superpowers:subagent-driven-development` → `superpowers:test-driven-development` → `superpowers:verification-before-completion` → `superpowers:requesting-code-review`. Вспомогательные: `dotnet-claude-kit:build-fix`, `context-mode` для больших выводов.

### Волны агентов (по 5)

**Волна 0 — спайк (1 агент, блокирует всё).** Разрешить вопрос корня YAML; собрать сквозной минимальный workflow на Ollama.

**Волна 1 — фундамент (5).** csproj+DI+Program · фабрика Ollama + порт токен-бюджета · `OllamaResponseAgentProvider` + `AgentCatalog` · `WorkflowRunner` + логгер событий · агрегаторы + `RunConcurrentAgents`.

**Волна 2 — инструменты (5).** `RunMagentic` · `RunDeepResearch` · MCP + плагины · конвертация `sequential`+`with-plugins` · конвертация `with-mcp`+`mixed`.

**Волна 3 — конвертация и тесты (5).** `conditional`+`concurrent` · `simple`+`config` · `sum`+`advanced`+`deep-research` · тесты провайдера/каталога/агрегаторов · тесты schema sanity + токен-бюджет.

**Волна 4 — верификация (5).** Сборка · тесты · smoke-прогон на Ollama Cloud · код-ревью · документация.

### Правила для параллельных агентов в одном рабочем дереве

* `git add -A` и `git add .` запрещены; индексировать только точные пути файлов, не папки.
* Каждый агент запоминает PID своего процесса и убивает только его; `taskkill /F /IM dotnet.exe` запрещён.
* Сборка — в изолированный каталог через `-o`, чтобы не ловить MSB3026/MSB3027.
* В задании агенту всегда указывать окружение: .NET 10, TUnit на MTP, Ollama Cloud.
* Прогресс — файлом, не в памяти диалога.
