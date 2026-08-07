# 04 — Инвентаризация проекта AiAgetnsWorkflow (перед портом в V2)

Дата: 2026-08-06. Источник: `C:\Works_AI\AiAgetnsWorkflowApp\src`, `tests`, корень репозитория.
Копии в `bin/` и `obj/` игнорировались. `src/secret.json` не читался.

---

## ЧАСТЬ А — конфигурации workflow (11 файлов)

### Сводная таблица

| Файл | workflowType | Агентов | Ключевые фичи | Вердикт по декларативному YAML MAF |
|---|---|---|---|---|
| workflow-simple.json | Magentic | 3 | manager (5/2/1), plugins TimePlugin, enableThinking + thinkingBudgetTokens | **Нужен код** (нет magentic-манагера в декларативной схеме) |
| workflow-config.json | Magentic | 2 | manager (10/3/2), hosted tool CodeInterpreter | **Нужен код** |
| workflow-sum.json | Magentic | 2 | manager (30/3/1), settings.timeoutSeconds | **Нужен код** |
| workflow-advanced.json | Magentic | 7 | manager (15/4/3) + enablePlanReview, plugins + CodeInterpreter, metadata | **Нужен код** |
| workflow-sequential.json | Sequential | 4 | orchestration.startAgent + 3 edges, TimePlugin, CodeInterpreter | **Декларативно** |
| workflow-with-plugins.json | Sequential | 3 | 2 edges, TimePlugin → WeatherPlugin (кастомные C#-плагины) | **Декларативно + C#-плагины** |
| workflow-with-mcp.json | Sequential | 1 | edges пустой, mcpServers[stdio] с `${MCP_FS_ROOT}` | **Декларативно** (если YAML умеет MCP stdio) |
| workflow-mixed.json | Sequential | 4 | 3 edges, plugin + MCP + hosted tool в одном графе, env-подстановка | **Декларативно + C#-плагины** |
| workflow-concurrent.json | Concurrent | 4 | concurrent.participantAgents(4) + aggregationStrategy = **Merge** | **Частично**: fan-out да, кастомный Merge-агрегатор — код |
| workflow-conditional.json | Conditional | 6 | 4 статических edges + 1 conditionalEdge (3 toOptions), selectionFunction `classify_ticket_type`, parameters | **Частично**: граф да, функция выбора — код |
| workflow-deep-research.json | deepResearch | 5 ролей | deepResearch{maxResearchIterations:100, chatReducerWindow:10, maxParallelResearchers:10, maxClarifierTurns:10, sessionsDir, reportsDir}, SerperSearchPlugin | **Только императивно** |

Ни в одном файле нет секции `contextBudget` и нет `historyWindow` на уровне агента — обе фичи
работают только из `appsettings.json` (`ContextBudget`) и из `deepResearch.chatReducerWindow`.

---

### Карточки

#### 1. workflow-simple.json — Magentic
Задача: узнать UTC-время, затем исследовать мировое внедрение ВИЭ за 2024, дать сводку.

| Агент | modelId | Instructions (кратко) |
|---|---|---|
| TimekeeperAgent | bjoernb/gemma4-e2b-fast | Вызвать TimePlugin, вернуть только timestamp. `enableThinking:false` |
| ResearchAgent | bjoernb/gemma4-e2b-fast | Найти надёжную информацию по ВИЭ, цитаты. `enableThinking:true`, budget 4096 |
| AnalystAgent | bjoernb/gemma4-e2b-fast | Проанализировать и выдать структурированную сводку. thinking 2048 |

Фичи: `manager` (maxRound 5 / stall 2 / reset 1, planReview off, thinking on, budget 2048); `plugins:[TimePlugin]`.
Комментарий в самом JSON: Magentic в текущей версии игнорирует plugins (лог-warning) — но код `MagenticWorkflowExecutor` уже бриджит AIFunction → KernelFunction, так что заметка устарела.

**Оценка:** Magentic-менеджер (StandardMagenticManager из Semantic Kernel) не выражается декларативной схемой MAF — это отдельный оркестратор SK, а не граф. **Нужен императивный C#.**

#### 2. workflow-config.json — Magentic (по факту дефолтный «advanced-lite»)
Задача (RU): сравнить энергопотребление ResNet-50 / BERT-base / GPT-2 при обучении и инференсе, оценить CO2 на Azure Standard_NC6s_v3 за 24 ч, таблицы + рекомендации.

| Агент | modelId | Instructions |
|---|---|---|
| ResearcherAgent | qwen3.5:cloud | Исследователь: только сбор фактов/статистики, без вычислений |
| CoderAgent | qwen3.5:cloud | Решает задачи кодом, подробный разбор вычислений. `tools:[CodeInterpreter]` |

Фичи: `manager` 10/3/2, `settings{timeoutSeconds:1800, retryAttempts:3, environment:production}` (реально читается только `timeoutSeconds` — см. `MagenticWorkflowExecutor`).
**Оценка: нужен код.**

#### 3. workflow-sum.json — Magentic
Задача (RU): счётчик 1→20, CounterAgent называет число, SummerAgent копит сумму, остановиться на 10.

| Агент | modelId | Instructions |
|---|---|---|
| CounterAgent | bjoernb/gemma4-e2b-fast | Называть следующее число, передавать SummerAgent |
| SummerAgent | bjoernb/gemma4-e2b-fast | Прибавлять и рапортовать «Текущее число: N, Накопленная сумма: S» |

Фичи: manager 30/3/1, thinking off везде, `settings.timeoutSeconds:600`.
**Оценка: нужен код.** Это стресс-тест циклической координации менеджером — граф без менеджера так не воспроизвести (цикл с условием останова по содержимому).

#### 4. workflow-advanced.json — Magentic (самый крупный)
Задача: полный бизнес-план SaaS-стартапа (рынок, архитектура, финмодель на 3 года, GTM, риски) + метка времени UTC.

| Агент | modelId | Instructions |
|---|---|---|
| TimekeeperAgent | gemma4-e2b-fast | Один вызов TimePlugin → timestamp. `plugins:[TimePlugin]` |
| MarketResearchAgent | gemma4-e2b-fast | Анализ рынка, конкуренты, объём и тренды, с источниками |
| TechnicalArchitectAgent | gemma4-e2b-fast | Масштабируемая архитектура: облако, микросервисы, БД, API, security |
| FinancialAnalystAgent | gemma4-e2b-fast | Прогноз выручки, косты, cash flow, break-even. `tools:[CodeInterpreter]` |
| MarketingStrategistAgent | gemma4-e2b-fast | GTM: каналы, прайсинг, позиционирование, B2B SaaS |
| RiskAnalystAgent | gemma4-e2b-fast | Тех/рыночные/финансовые/операционные/юридические риски + митигация |
| BusinessWriterAgent | gemma4-e2b-fast | Синтез в executive-level документ |

Фичи: manager 15/4/3 **+ enablePlanReview: true** (единственный файл), `metadata` (department/priority) у всех агентов, смешение plugin + hosted tool.
**Оценка: нужен код.** Плюс `enablePlanReview` вообще нигде в коде не читается — мёртвый флаг.

#### 5. workflow-sequential.json — Sequential
Задача: research-отчёт про квантовые вычисления в криптографии.

Граф: `DataCollectorAgent → ResearchAnalystAgent → SecurityExpertAgent → ReportWriterAgent` (startAgent + 3 edges с label).

| Агент | modelId | Instructions |
|---|---|---|
| DataCollectorAgent | gemma4-e2b-fast | Собрать инфо + пометить UTC-временем. `plugins:[TimePlugin]` |
| ResearchAnalystAgent | gemma4-e2b-fast | Анализ, тренды, оценка источников |
| SecurityExpertAgent | gemma4-e2b-fast | Импликации безопасности, уязвимости, митигации. `tools:[CodeInterpreter]` |
| ReportWriterAgent | gemma4-e2b-fast | Структурированный отчёт |

**Оценка: декларативно.** Линейная цепочка из 4 узлов — ровно то, что YAML-схема MAF описывает без кода. Единственная зависимость — TimePlugin (регистрируется в хосте) и CodeInterpreter (hosted tool).

#### 6. workflow-with-plugins.json — Sequential
Задача: UTC-метка → погода в Москве и Токио → короткий брифинг.
Граф: `ClockAgent → WeatherAgent → BriefingAgent`.

| Агент | plugins |
|---|---|
| ClockAgent | TimePlugin (один вызов GetCurrentTime) |
| WeatherAgent | WeatherPlugin (GetWeather для Moscow и Tokyo) |
| BriefingAgent | нет, только текст |

**Оценка: декларативно**, при условии что кастомные C#-плагины (`TimePlugin`, `WeatherPlugin`) остаются в хост-процессе и доступны по имени. Сам граф — три узла.

#### 7. workflow-with-mcp.json — Sequential (минимальный)
Задача: перечислить файлы в data-директории. Один агент `FsAgent` с `mcpServers:["filesystem"]`, `orchestration.edges: []`.
MCP-сервер: stdio, `npx -y @modelcontextprotocol/server-filesystem ${MCP_FS_ROOT}` — env-подстановка обязательна.
**Оценка: декларативно, если YAML-движок поддерживает подключение MCP stdio-сервера.** Иначе — тонкая C#-обвязка регистрации MCP + декларативный граф.

#### 8. workflow-mixed.json — Sequential (гибрид)
Задача: daily ops digest — время → список файлов через MCP → лёгкий анализ → сводка.
Граф: `TimestamperAgent → FileListerAgent → AnalystAgent → SummaryAgent`.

| Агент | Инструмент |
|---|---|
| TimestamperAgent | plugin TimePlugin |
| FileListerAgent | mcpServers:[filesystem] (stdio, startupTimeoutSeconds:30) |
| AnalystAgent | hosted tool CodeInterpreter |
| SummaryAgent | ничего |

**Оценка: декларативно** — это единственный файл, который одновременно покрывает все три вида инструментов; хороший smoke-тест декларативного движка V2.

#### 9. workflow-concurrent.json — Concurrent
Задача: влияние AI на 4 отрасли (healthcare / finance / education / transportation), у каждой свой агент с подробными предметными инструкциями (adoption, benefits, challenges, outlook, статистика), `metadata{industry, expertise}`, `tools: []`.

Фичи: `orchestration.concurrent.participantAgents` = 4 имени, **`aggregationStrategy: "Merge"`**. Есть неиспользуемая секция `manager` (1/1/0) и `settings{executionMode, aggregationType, timeout}` — декоративные.

**Оценка: частично декларативно.** Fan-out на 4 параллельных агента YAML описывает. Fan-in по стратегии Merge (склейка «имя: ответ» в одно сообщение) — кастомный `Func<IList<List<ChatMessage>>, List<ChatMessage>>`, в схеме такого хука нет. Либо мириться с дефолтным Collect, либо оставить императивный агрегатор.

#### 10. workflow-conditional.json — Conditional
Задача: обработка тикета поддержки — анализ, классификация, маршрутизация к специалисту, финальный ответ.

Статические edges: `TicketAnalyzer→TicketClassifier`, и три схождения `TechnicalSupport|BillingSupport|GeneralInquiry → ResponseGenerator`.
Условное ребро: `from: TicketClassifierAgent`, `toOptions: [TechnicalSupportAgent, BillingSupportAgent, GeneralInquiryAgent]`, `selectionFunction: "classify_ticket_type"`, `parameters{confidenceThreshold:0.8, allowMultiple:false}`.

| Агент | Особенности |
|---|---|
| TicketAnalyzerAgent | извлечь проблему, тональность, срочность; plugins:[TimePlugin] |
| TicketClassifierAgent | technical / billing / general + confidence; metadata.decisionMaker |
| TechnicalSupportAgent | диагностика, шаги, эскалация; tools:[CodeInterpreter] |
| BillingSupportAgent | разбор счёта/возврата |
| GeneralInquiryAgent | общий ответ + ресурсы |
| ResponseGeneratorAgent | эмпатичный финальный ответ |

Важно: `classify_ticket_type` **нигде не зарегистрирован** — `SelectionFunctionRegistry` логирует «не найдено» и молча падает в `keywordMatch` (ключевые слова выводятся из имён целевых агентов). `parameters.confidenceThreshold` / `allowMultiple` не читаются вообще.

**Оценка: частично декларативно.** Граф с ветвлением YAML описать может; предикат выбора — это C#-делегат (`ISelectionFunction`). Если V2-схема поддерживает условия-выражения над текстом сообщения, часть кейсов уедет в YAML, иначе селектор остаётся кодом.

#### 11. workflow-deep-research.json — deepResearch
Задача (RU): влияние агентных AI-систем на разработку ПО в 2025.

Параметры: `maxResearchIterations: 100`, `chatReducerWindow: 10`, `maxParallelResearchers: 10`, `maxClarifierTurns: 10`, `sessionsDir: ./sessions`, `reportsDir: ./reports`.

| Роль | modelId | Instructions (кратко) | Инструменты |
|---|---|---|---|
| Clarifier | gemma4:e2b | Один раз google_search, затем по 1 уточняющему вопросу за ход (макс 3), финал — строка `READY: <тема>` | SerperSearchPlugin |
| Planner | gemma4:e2b | 3–6 подвопросов, строгий JSON-массив `[{subQuestion, searchHints[]}]` | — |
| Researcher | hadad/qwen3-4bd:Q8_0 | На один SUB_QUESTION 1–3 вызова google_search, строгий JSON `{summary, sources[]}` | SerperSearchPlugin |
| Critic | hadad/qwen3-4bd:Q8_0 | Оценка покрытия 0–10; `OK` при ≥8, иначе JSON-массив пробелов | — |
| Synthesizer | hadad/qwen3-4bd:Q8_0 | Финальный markdown-отчёт со сносками [n] и списком Sources | — |

**Оценка: только императивно.** Здесь интерактивный диалог с консолью, динамический fan-out (N researcher-агентов по числу подвопросов с ограничением параллелизма), цикл research→critic с выходом по содержимому ответа, толерантный парсинг JSON из ответов LLM, сериализация/восстановление сессий агентов и запись отчёта на диск. Ни один из этих шагов не выражается декларативно.

---

## ЧАСТЬ Б — код

### Взгляд сверху: что вообще есть

`src/AiAgetnsWorkflow.csproj` — net10.0, nullable+implicit usings, UserSecretsId.
Ключевые пакеты: **Microsoft.Agents.AI / .OpenAI / .Workflows / .Workflows.Declarative 1.13.0** (Declarative **уже подключён, но в коде не используется ни разу** — grep по `Declarative` в `src/**/*.cs` пуст), Microsoft.Extensions.AI.OpenAI 10.7.0, Microsoft.ML.Tokenizers 2.0.0 + Data.Cl100kBase, SemanticKernel.Agents.Core/Connectors.OpenAI 1.78.0, SK.Agents.Magentic/OpenAI/Orchestration/Runtime.InProcess 1.75.0-preview, SK.Experimental.Agents 1.18.1-alpha, ModelContextProtocol 1.4.0, Serilog (Console+File), OpenTelemetry (Api+Hosting+Console exporter).

### Interfaces/ (14 файлов, ~200 строк)

| Файл | ~стр | Назначение | Вердикт V2 |
|---|---|---|---|
| IWorkflowOrchestrator.cs | 9 | `ExecuteWorkflowFromJsonAsync(path, ct)` | Переписать (вход станет YAML) |
| IWorkflowJsonLoader.cs | 11 | `LoadConfigurationAsync(path)` → WorkflowConfiguration | Выбросить (движок Declarative грузит YAML сам) |
| IWorkflowVisualizer.cs | 12 | Печать + `GenerateMermaidDiagram` | Переписать (модель конфигурации другая) |
| IWorkflowExecutor.cs | 19 | Стратегия: `Name`, `CanExecute(type)`, `ExecuteAsync` | Выбросить для декларативных типов; оставить для magentic/deepResearch |
| IChatClientProvider.cs | 25 | `HasCredentials`, `SetWorkflowBudget`, `GetChatClient`, `BuildKernel` | **Переносить** (ядро) |
| IAgentFactory.cs | 24 | `BuildAgent(config, tools?, nameOverride?, historyWindowOverride?)` | Переносить (упростить) |
| ISelectionFunction.cs | 29 | `ISelectionFunction.SelectTarget(edge, output)` + `ISelectionFunctionRegistry.Resolve(name)` | Переносить, если V2 сохраняет conditional-маршрутизацию |
| IMcpClientPool.cs | 19 | `IMcpClient` seam + пул: `RegisterServersAsync`, `GetToolsAsync` | **Переносить** |
| IHostedToolFactory.cs | 8 | `Create(names)` → AITool[] | Переносить (тривиально) |
| IAgentPlugin.cs | 9 | `Name`, `AsAITools()` | **Переносить** |
| IAgentPluginRegistry.cs | 9 | `TryGet(name, out plugin)`, `RegisteredNames` | Переносить |
| IAgentActivityLogger.cs | 21 | 10 событий: TurnStarted/Chunk/TurnCompleted/ToolCall/ManagerDecision/ExecutorFailed/WorkflowError/WorkflowOutput/Flush | Переносить (адаптировать под события нового движка) |
| IConsoleWriter.cs | 9 | Обёртка Console для тестируемости | Переносить |
| IDeepResearchOrchestrator.cs | 12 | `ExecuteAsync(config, ct)` | Переносить |

### Models/ (17 файлов, ~290 строк)

| Файл | ~стр | Назначение | Вердикт V2 |
|---|---|---|---|
| WorkflowConfiguration.cs | 19 | Корень JSON: WorkflowType, Task, Manager, Agents, Orchestration, Settings, McpServers, DeepResearch, ContextBudget | Выбросить (заменяется YAML-схемой), кроме DeepResearch/ContextBudget-веток |
| AgentConfiguration.cs | 24 | Name, Description, Instructions, ModelId, Tools, Metadata, McpServers, Plugins, EnableThinking, ThinkingBudgetTokens, MaxOutputTokens, Temperature | Частично переносить (нужна для deepResearch-ролей и AgentFactory) |
| OrchestrationConfiguration.cs | 12 | StartAgent, Edges, ConditionalEdges, Concurrent | Выбросить (граф уходит в YAML) |
| EdgeConfiguration.cs | 11 | From, To, Label | Выбросить |
| ConditionalEdgeConfiguration.cs | 12 | From, ToOptions, SelectionFunction, Parameters | Выбросить или переписать под YAML-условия |
| ConcurrentConfiguration.cs | 10 | ParticipantAgents, AggregationStrategy (Collect/Merge/Vote) | Выбросить/переписать |
| ManagerConfiguration.cs | 15 | ModelId, MaxRoundCount, MaxStallCount, MaxResetCount, EnablePlanReview (не читается), EnableThinking, ThinkingBudgetTokens | Переносить, если magentic остаётся |
| ContextBudgetConfiguration.cs | 48 | MaxInputTokens 32000, MaxToolResultTokens 4000, HistoryWindowMessages 40, CharsPerToken 4.0, Strategy summarize/truncate, SummaryMaxTokens 1024, Tokenizer tiktoken/chars + производные `UseSummarization`/`UseAccurateTokenizer` | **Переносить как есть** |
| DeepResearchConfiguration.cs | 28 | 5 ролей (AgentConfiguration) + MaxResearchIterations, ChatReducerWindow, MaxParallelResearchers, MaxClarifierTurns, SessionsDir, ReportsDir, ResumeSessionId | **Переносить** |
| McpServerConfiguration.cs | 13 | Name, Transport (stdio/http), Command, Args, Env, Url, Headers, StartupTimeoutSeconds | **Переносить** |
| SerperConfiguration.cs | 26 | ApiKey, Endpoint, Language(hl), Country(gl), MaxResults | Переносить |
| TavilyConfiguration.cs | 14 | ApiKey, MaxResults, SearchDepth, IncludeAnswer, Endpoint | Переносить |
| ResearchPlanItem.cs | 12 | record: SubQuestion, SearchHints | Переносить |
| ResearchFinding.cs | 9 | record: SubQuestion, Sources, Summary | Переносить |
| ResearchSource.cs | 9 | record: Title, Url, Snippet | Переносить |
| AgentActivityKind.cs | 13 | enum видов событий | Переносить |
| WorkflowDisplayMode.cs | 7 | enum Sequential / Concurrent (режим отрисовки в консоли) | Переносить |

### Services/ (корень)

| Файл | ~стр | Назначение | Вердикт V2 |
|---|---|---|---|
| ChatClientProvider.cs | 188 | Единая фабрика IChatClient и SK Kernel; выбор провайдера; обёртка TokenTrimming; политика Ollama `think` | **Переносить (детально ниже)** |
| TokenTrimmingChatClient.cs | 269 | DelegatingChatClient: обрезка tool-результатов + скользящее окно + суммаризация вытесненного | **Переносить (детально ниже)** |
| TokenEstimator.cs | 71 | tiktoken cl100k_base или chars-эвристика | **Переносить как есть** |
| AgentFactory.cs | 65 | Сборка AIAgent из AgentConfiguration | **Переносить (детально ниже)** |
| MagenticWorkflowOrchestrator.cs | 98 | Фасад: load → visualize → validate plugins → register MCP → SetWorkflowBudget → выбрать executor (или SimulatedWorkflowExecutor без креденшлов) | Переписать (диспетчер станет «YAML → Declarative engine» + 2 императивные ветки) |
| WorkflowJsonLoader.cs | 231 | Десериализация JSON (camelCase, case-insensitive) + валидация: непустой Task, ≥1 агент, имя и описание агента, полный набор deepResearch-ролей, диапазоны (`maxResearchIterations` 1..500, `maxParallelResearchers` 1..32), MCP-серверы (уникальность имён, stdio требует command, http требует url, неизвестный transport, ссылки агентов на несуществующий сервер), env-подстановка | Выбросить основную часть; сохранить валидацию MCP и deepResearch |
| WorkflowVisualizer.cs | 490 | Консольная сводка + генерация Mermaid: отдельные генераторы для deepResearch / sequential / concurrent / conditional / magentic, перенос текста | Переписать (или выбросить — самый крупный кандидат на удаление, 12% кодовой базы) |
| McpClientPool.cs | 179 | Пул MCP-клиентов: `RegisterServersAsync`, ленивое `GetOrCreateClientAsync` под SemaphoreSlim, `DefaultClientFactory` (StdioClientTransport / HttpClientTransport), `RealMcpClient`-обёртка над `McpClient`, IAsyncDisposable | **Переносить как есть** |
| HostedToolFactory.cs | 25 | Имя → hosted tool; поддерживается только `CodeInterpreter` (иначе NotSupportedException) | Переносить (тривиально) |
| AgentPluginRegistry.cs | 32 | Словарь IAgentPlugin по имени | Переносить |
| SelectionFunctionRegistry.cs | 49 | Резолв ISelectionFunction по имени (case-insensitive), проверка дублей, обязательный дефолт `keywordMatch`, лог + fallback при промахе | Переносить, если conditional остаётся императивным |
| KeywordSelectionFunction.cs | 77 | Дефолтный матчер: сначала явная карта `parameters.keywords`, иначе ключевые слова из имён целевых агентов | Переносить |
| AgentActivityLogger.cs | 206 | Красивый консольный вывод хода работы агентов: буфер чанков по агентам (ConcurrentDictionary), два режима отрисовки, ActivitySource + Meter (счётчик `agent.turns.completed`, гистограмма `agent.turn.duration.ms`), `SafeRun` вокруг вывода | **Переносить** (перевести на события нового движка) |
| LoggingChatCompletionService.cs | 267 | Декоратор SK `IChatCompletionService`: логирование запросов/ответов, срезание reasoning-тегов (в т.ч. в стриме через `StreamingStripState`), особый путь для агента `Manager` → `OnManagerDecision`, обрезка до 1000 символов | Переносить только вместе с magentic |
| DefaultConsoleWriter.cs | 48 | Реализация IConsoleWriter | Переносить |
| EnvVarSubstitution.cs | 22 | `${VAR}` → значение env, иначе WorkflowValidationException | **Переносить** |
| DeepResearchOrchestrator.cs | 703 | Полный императивный пайплайн deep research (детали ниже) | **Переносить целиком** |

### Services/Executors/

| Файл | ~стр | Что делает | Вердикт V2 |
|---|---|---|---|
| AgentTeamBuilder.cs | 204 | Общий сборщик для графовых executors: `ValidatePluginReferences`, `CreateAgentsAsync` (агент на каждый config), `ResolveToolsAsync` (hosted + MCP + plugin в один список AITool), `RunWorkflowAsync` — запуск `InProcessExecution.RunStreamingAsync`, отправка `TurnToken(emitEvents:true)` (без него на SDK 1.13 воркфлоу завершается ничего не выполнив), перекладывание WorkflowEvent → IAgentActivityLogger, агрегация ошибок в исключение | Частично: `ResolveToolsAsync` переносить, `RunWorkflowAsync` переписать под API движка |
| SequentialWorkflowExecutor.cs | 187 | `sequential` **и** `conditional`. Строит граф: валидирует все From/To и toOptions против списка агентов, `new WorkflowBuilder(start)`, `AddEdge` для статических рёбер, для conditional — по одному предикатному `AddEdge<List<ChatMessage>>` на каждый target с общим `ConditionalRoute`. `ConditionalRoute` под lock кэширует последнее решение: текстовое сообщение обновляет выбор, бестекстовые (TurnToken) следуют предыдущему. Терминальный узел ищется как единственный лист (0 листьев → start, >1 → ошибка), `WithOutputFrom` | Выбросить для sequential; conditional-часть (`ConditionalRoute`) сохранить, если YAML не покроет ветвление |
| ConcurrentWorkflowExecutor.cs | 119 | `concurrent`. Валидация participantAgents, `AgentWorkflowBuilder.BuildConcurrent(participants[, aggregator])`. `ResolveAggregator`: collect → null (дефолт SDK), merge → `MergeAggregator` (склейка «author: text»), vote → `VoteAggregator` (группировка по нормализованному тексту, побеждает самый частый, ничья — порядок участников); неизвестная стратегия → WorkflowValidationException | Выбросить fan-out; **сохранить Merge/Vote-агрегаторы** |
| MagenticWorkflowExecutor.cs | 164 | `magentic` на Semantic Kernel. Для каждого агента строит Kernel (`BuildKernel(modelId, thinking, agentName)`), бриджит инструменты `AIFunction.AsKernelFunction()` в плагин `AgentTools` (hosted tools не бриджатся → warning), `<\|think\|>`-префикс к инструкциям при enableThinking, `FunctionChoiceBehavior.Auto()` если функции есть. Менеджер: `StandardMagenticManager` с `ResponseFormat = "json_object"` (требует JSON-capable модель), лимиты из ManagerConfiguration. Запуск на `InProcessRuntime`, таймаут по умолчанию 30 мин или из `settings.timeoutSeconds` | **Переносить как есть** (декларативного эквивалента нет) |
| DeepResearchWorkflowExecutor.cs | 25 | Тонкий адаптер: `CanExecute("deepresearch")` → делегирует `IDeepResearchOrchestrator` | Переносить |
| SimulatedWorkflowExecutor.cs | 206 | DEMO-режим без креденшлов: печатает имитацию Sequential / Concurrent / Conditional / Magentic исполнения с задержками | Выбросить (демо-ценность низкая, 5% кода) |

### DeepResearchOrchestrator.cs — детально (703 строки, самый крупный файл)

Поток `ExecuteAsync`:
1. Требует секцию `deepResearch`; берёт бюджет из `config.ContextBudget` или дефолт.
2. Создаёт `sessionsDir` / `reportsDir`; sessionId = new GUID или `ResumeSessionId`.
3. Резолвит plugin-инструменты для Clarifier и Researcher **до** сборки агентов.
4. Строит 4 постоянных агента (Clarifier/Planner/Critic/Synthesizer) с `historyWindowOverride = ChatReducerWindow`; Researcher-ы создаются ad-hoc на подвопрос.
5. Загружает `SessionEnvelope` (json) и восстанавливает сессии агентов через `SerializeSessionAsync`/`ResumeOrCreateSessionAsync`.
6. `PromptForTopicAsync` — интерактивный ввод темы с консоли (пусто → `task` из JSON).
7. `RunClarifierLoopAsync` — диалог до `READY:` или `MaxClarifierTurns`.
8. `RunPlannerAsync` — толерантный парсинг JSON-массива подвопросов (`JsonArrayRegex`, `TolerantParseList<T>`).
9. Цикл `MaxResearchIterations`: `RunResearchersAsync` (параллельно, лимит `MaxParallelResearchers`) → `BuildFindingsDigest` для прошлых итераций → `RunCriticAsync` → `CriticIsDone` (ответ «OK») выход, иначе `ExtractGapItems` и следующая итерация.
10. `RunSynthesizerAsync` с `SelectFindingsWithinBudget` (отбор находок под токен-бюджет).
11. Запись `reports/research-<id>.md` и `sessions/research-<id>.json`.

Вспомогательное: `ParseFinding`, `ExtractObjectJson`, `Slug`, `Truncate`, `ReadLineAsync`, вложенный `SessionEnvelope`.
Единственный файл в проекте, использующий старый стиль приватных полей `_factory`, `_logger`.

**Вердикт: переносить целиком, императивно.** Кандидаты на переиспользование в V2 «как есть»: `TolerantParseList`, `ParseFinding`, `BuildFindingsDigest`, `SelectFindingsWithinBudget`, `SessionEnvelope`.

### Plugins/

| Файл | ~стр | Назначение | Вердикт |
|---|---|---|---|
| TimePlugin.cs | 19 | `GetCurrentTime()` → UTC. Через `AIFunctionFactory.Create` | **Переносить** |
| WeatherPlugin.cs | 20 | `GetWeather(city)` — заглушка | Переносить (демо) |
| SerperSearchPlugin.cs | 181 | `google_search(query, language?, maxResults?, …)` через Serper.dev, JSON с answerBox / organic / knowledgeGraph. Нужен deepResearch | **Переносить** |
| TavilySearchPlugin.cs | 163 | `web_search(query, maxResults?)` через Tavily, JSON `{answer, results[]}`. Зарегистрирован в DI, но ни один workflow-json его не использует | Переносить (или выбросить как неиспользуемый) |

### Exceptions/

| Файл | ~стр | Назначение | Вердикт |
|---|---|---|---|
| WorkflowValidationException.cs | 7 | Ошибка валидации конфигурации | Переносить |
| McpServerStartupException.cs | 12 | `ServerName` + сообщение о неудачном старте MCP | Переносить |
| McpServerCommunicationException.cs | 12 | `ServerName` + ошибка обмена с MCP | Переносить |

### Program.cs (126 строк)

`Main`: баннер → `ConfigurationBuilder` (appsettings.json обязателен, UserSecrets, env vars) → Serilog `ReadFrom.Configuration` → `ServiceCollection` → `BuildServiceProvider` → `CancelKeyPress` → путь из `args[0]` или `WorkflowSettings:DefaultConfigPath` (fallback `workflow-deep-research.json`) → `ExecuteWorkflowFromJsonAsync`. Коды возврата: 0 / 130 (Ctrl+C) / 1.

`ConfigureServices` — полный состав DI:

| Группа | Регистрации |
|---|---|
| Логирование | `AddLogging` (ClearProviders + AddSerilog(dispose:true)) |
| Телеметрия | `AddOpenTelemetry()` c ресурсом `OpenTelemetry:ServiceName`, tracing source `MagenticWorkflowApp.Agents`, meter того же имени, оба в **ConsoleExporter** |
| Базовое | `IConfiguration` (singleton), `IConsoleWriter→DefaultConsoleWriter`, `IAgentActivityLogger→AgentActivityLogger`, `IWorkflowOrchestrator→MagenticWorkflowOrchestrator`, `IWorkflowJsonLoader→WorkflowJsonLoader`, `IWorkflowVisualizer→WorkflowVisualizer` |
| Инструменты | `IMcpClientPool→McpClientPool`, `IHostedToolFactory→HostedToolFactory`, `IAgentPluginRegistry→AgentPluginRegistry` |
| Плагины | `IAgentPlugin`: WeatherPlugin, TimePlugin, SerperSearchPlugin, TavilySearchPlugin (4 шт., multi-registration) |
| LLM + стратегии | `IChatClientProvider→ChatClientProvider`, `ISelectionFunction→KeywordSelectionFunction`, `ISelectionFunctionRegistry→SelectionFunctionRegistry`, `AgentTeamBuilder` (конкретный тип), `SimulatedWorkflowExecutor` (конкретный тип), затем 4× `IWorkflowExecutor`: Sequential, Concurrent, Magentic, DeepResearch |
| Web-search | `Configure<SerperConfiguration>("Serper")` + `AddHttpClient("serper")`; `Configure<TavilyConfiguration>("Tavily")` + `AddHttpClient("tavily")` |
| DeepResearch | `IAgentFactory→AgentFactory`, `IDeepResearchOrchestrator→DeepResearchOrchestrator` |

Все регистрации — singleton. **Вердикт: переписать**, но состав DI переносится почти без изменений (минус WorkflowJsonLoader / Visualizer / Simulated / Sequential / Concurrent executors).

### Детальный разбор: ChatClientProvider.cs

Читает из `IConfiguration`:
- `ContextBudget` (секция, биндинг в `ContextBudgetConfiguration`, при отсутствии — дефолты класса) — в конструкторе;
- `Ollama:Endpoint`, `OpenAI:ApiKey`, `AzureOpenAI:Endpoint`.

`HasCredentials` = задан хотя бы один из трёх.
`SetWorkflowBudget(cfg)` — мутирует поле `budget` (помечено `ponytail:` как осознанный компромисс: одно исполнение на процесс).

**Ollama** (`CreateOllamaClient`): `OpenAIClient` с `ApiKeyCredential("ollama")`, `Endpoint = <endpoint>.TrimEnd('/') + "/v1"`, `NetworkTimeout = 5 минут`, плюс кастомная `OllamaThinkPolicy` на `PipelinePosition.PerCall` — политика перечитывает тело запроса, десериализует JSON и дописывает поле `"think": true|false` (специфика Ollama, OpenAI-совместимый endpoint лишнее поле принимает).

**OpenAI**: просто `new OpenAIClient(apiKey).GetChatClient(modelId).AsIChatClient()`.

**Azure**: явный `NotSupportedException` — пакет Azure.AI.OpenAI не подключён.
Нет креденшлов вообще → `InvalidOperationException`.

`GetChatClient(modelId, enableThinking, historyWindowOverride)` → всегда оборачивает сырой клиент в `TokenTrimmingChatClient` (бюджет передаётся лямбдой-аксессором, поэтому `SetWorkflowBudget` действует и на уже созданные клиенты).

`BuildKernel(modelId, enableThinking, agentName)` — путь Semantic Kernel: `AddOpenAIChatCompletion` (Ollama-клиент или apiKey). Если задан `agentName`, последний дескриптор `IChatCompletionService` вынимается из `builder.Services` и заменяется фабрикой, оборачивающей его в `LoggingChatCompletionService(inner, agentName, activity, stripReasoning: !enableThinking)`. Помечено `ponytail:`: SK/magentic-путь **не проходит через token-trimming** — там ограничитель это `MaxRoundCount`.

**Порт в V2:** переносить практически без изменений. Единственный вопрос — понадобится ли `BuildKernel`/SK, если magentic остаётся; `OllamaThinkPolicy` — уникальный кусок, который нигде больше не взять.

### Детальный разбор: TokenTrimmingChatClient.cs + TokenEstimator.cs

`TokenTrimmingChatClient : DelegatingChatClient` — перехватывает и `GetResponseAsync`, и `GetStreamingResponseAsync`, обе через общий `TrimAsync`.

`TrimAsync`:
1. `TruncateToolResults` для каждого сообщения: `FunctionResultContent` длиннее `MaxToolResultTokens` режется по `TokenEstimator.GetTruncationIndex` и получает хвост `…[truncated ~N tokens]`.
2. Окно = `historyWindowOverride ?? budget.HistoryWindowMessages`; `<=0` трактуется как безлимит.
3. Если сообщений не больше окна **и** оценка укладывается в `MaxInputTokens` — выход без изменений.
4. Head = все ведущие system-сообщения + первое не-system (задача).
5. Tail = хвост под размер окна, сдвигается вперёд пока оценка превышает `MaxInputTokens`; затем **сдвигается назад**, пока первое сообщение хвоста имеет роль Tool — чтобы не оставить tool-результат без родительского tool-call (API такое отвергает).
6. При `Strategy = summarize` вытесненная середина сжимается отдельным вызовом `InnerClient.GetResponseAsync` (system-промпт «сохрани факты, решения, имена и числа», `MaxOutputTokens = SummaryMaxTokens`) и вставляется как user-сообщение `[Summary of earlier conversation]`. Результат кэшируется по «отпечатку» границы (`head:tailStart:hash последнего вытесненного`), предыдущее резюме подмешивается в следующее. Всё под `SemaphoreSlim`. Ошибка суммаризации → warning и деградация до простого усечения.
7. Логирует `Context trimmed: N evicted, M kept, strategy …`.

`TokenEstimator` (static): `Lazy<Tokenizer?>` для `TiktokenTokenizer.CreateForEncoding("cl100k_base")` — при исключении null и переход на эвристику. `Estimate(text, budget)` уважает `budget.UseAccurateTokenizer`; `Estimate(text, charsPerToken=4.0)` и `EstimateChars` — эвристика; `GetTruncationIndex` — точный `GetIndexByTokenCount` или `maxTokens * charsPerToken`.

**Порт в V2: переносить оба файла без изменений** — это самостоятельное middleware над `IChatClient`, не зависящее от способа описания workflow. Единственное условие: движок V2 должен позволять подсунуть свой `IChatClient` агентам.

### Детальный разбор: AgentFactory.cs

```csharp
AIAgent BuildAgent(
    AgentConfiguration config,
    IReadOnlyList<AITool>? tools = null,
    string? nameOverride = null,
    int? historyWindowOverride = null)
```

Тело: `clientProvider.GetChatClient(config.ModelId, config.EnableThinking, historyWindowOverride)` → `.AsBuilder().UseFunctionInvocation(loggerFactory).Build()` → `ChatClientAgentOptions { Name = nameOverride ?? config.Name, Description, ChatOptions { Instructions, Tools, MaxOutputTokens, Temperature } }` → `chatClient.AsAIAgent(options, loggerFactory, services)` → `.AsBuilder().UseOpenTelemetry("MagenticWorkflowApp.Agents", t => t.EnableSensitiveData = true).Build()`.

`nameOverride` нужен для per-подвопрос Researcher-агентов, `historyWindowOverride` — для `chatReducerWindow` в deepResearch. Обе перегрузки используются только из `DeepResearchOrchestrator`; `AgentTeamBuilder` зовёт `BuildAgent(config, tools)`.

**Порт в V2:** переносить. Если декларативный движок строит агентов сам, эта фабрика остаётся нужна для deepResearch и, возможно, как хук кастомизации (function invocation + OTel + trimming).

### Сводка «что тащим в V2»

| Категория | Файлы |
|---|---|
| **Переносить как есть** (ядро, не зависит от способа описания workflow) | TokenTrimmingChatClient, TokenEstimator, ContextBudgetConfiguration, ChatClientProvider (+OllamaThinkPolicy), AgentFactory, McpClientPool + McpServerConfiguration + 2 MCP-исключения, HostedToolFactory, AgentPluginRegistry + IAgentPlugin + 4 плагина, EnvVarSubstitution, WorkflowValidationException, DefaultConsoleWriter |
| **Переносить императивно** (декларативно не выражается) | DeepResearchOrchestrator (703) + DeepResearchConfiguration + Research*-records + DeepResearchWorkflowExecutor, MagenticWorkflowExecutor (164) + ManagerConfiguration + LoggingChatCompletionService (267) |
| **Переносить, адаптировав** | AgentActivityLogger + IAgentActivityLogger + AgentActivityKind + WorkflowDisplayMode (перевести на события нового движка), AgentTeamBuilder.ResolveToolsAsync, Merge/Vote-агрегаторы из ConcurrentWorkflowExecutor, ConditionalRoute + ISelectionFunction + SelectionFunctionRegistry + KeywordSelectionFunction (если ветвление не уедет в YAML), Program.cs (состав DI) |
| **Выбросить** (заменяется Declarative-движком) | WorkflowJsonLoader (231, кроме валидации MCP/deepResearch), WorkflowVisualizer (490), SimulatedWorkflowExecutor (206), SequentialWorkflowExecutor-граф (187), ConcurrentWorkflowExecutor-fan-out, WorkflowConfiguration / OrchestrationConfiguration / EdgeConfiguration / ConcurrentConfiguration / ConditionalEdgeConfiguration, IWorkflowExecutor / IWorkflowJsonLoader / IWorkflowVisualizer |

Ориентировочно: из ~4960 строк C# (4058 в корне Services и др. + 905 в Executors) под выброс уходит порядка **1200–1400 строк** (Visualizer + Loader + Simulated + графовые executors), ядро на ~1100 строк (trimming, estimator, provider, factory, MCP-пул, плагины) переносится без изменений, ~1150 строк (DeepResearch + Magentic + Logging) переносятся как императивные ветки.

---

## ЧАСТЬ В — тесты

Два тестовых проекта + вспомогательный fake-сервер. Оба тестовых — TUnit 1.58.0 на Microsoft.Testing.Platform (`OutputType=Exe`, раннер задан в `global.json` и `dotnet.config`), net10.0, FluentAssertions 8.10.0. `AiAgetnsWorkflow.Tests` дополнительно использует NSubstitute 5.3.0.

Всего **100 методов `[Test]`** и 37 строк `[Arguments(...)]` (параметризация ⇒ фактических кейсов больше).

### tests/AiAgetnsWorkflow.Tests (основной, 17 файлов кода)

| Файл | ~стр | [Test]+[Arguments] | Что покрывает |
|---|---|---|---|
| Services/WorkflowExecutorDispatchTests.cs | 82 | 24 | Диспетчеризация `CanExecute` по строке workflowType для всех executors (регистро-независимость, неизвестные типы) |
| Services/SelectionFunctionTests.cs | 83 | 13 | `KeywordSelectionFunction` (явная карта keywords, вывод из имён агентов) и `SelectionFunctionRegistry` (резолв, дубли, fallback) |
| Services/TokenEstimatorTests.cs | 44 | 11 | Chars-эвристика: границы, нули, калибровка CharsPerToken |
| Services/ConcurrentAggregationTests.cs | 86 | 10 | `ResolveAggregator` (collect/merge/vote/неизвестная), `MergeAggregator`, `VoteAggregator` (в т.ч. ничья) |
| Services/ChatClientProviderTests.cs | 70 | 7 | `HasCredentials`, выбор провайдера, Azure → NotSupportedException, отсутствие креденшлов |
| Services/DeepResearchBudgetTests.cs | 99 | 6 | `BuildFindingsDigest`, `SelectFindingsWithinBudget` |
| Loader/WorkflowJsonLoaderTests.cs | 66 | 6 | Загрузка и валидация workflow-JSON (в т.ч. TestData с некорректными MCP) |
| Services/TokenTrimmingChatClientTests.cs | 138 | 5 | Скользящее окно, сохранение head, отсутствие «сиротских» tool-результатов, суммаризация |
| Services/TokenEstimatorTiktokenTests.cs | 55 | 5 | Точный cl100k_base путь и `GetTruncationIndex` |
| Mcp/McpClientPoolTests.cs | 104 | 5 | Регистрация серверов, ленивое создание клиента, неизвестное имя, dispose |
| Loader/EnvVarSubstitutionTests.cs | 59 | 5 | `${VAR}` — подстановка, отсутствующая переменная, множественные вхождения |
| Tools/HostedToolFactoryTests.cs | 35 | 4 | CodeInterpreter, пустой список, неподдерживаемое имя |
| Plugins/AgentPluginRegistryTests.cs | 39 | 4 | `TryGet` (найдено/не найдено), `RegisteredNames` |
| Integration/OrchestratorWiringTests.cs | 114 | 3 | Сквозная проверка DI-обвязки оркестратора |
| Integration/McpClientPoolStdioTests.cs | 45 | 2 | Реальный stdio-транспорт против `FakeMcpServer` |
| Fakes/FakeChatClient.cs | 51 | — | Тест-дубль IChatClient |
| Fakes/FakeAgentPlugin.cs | 10 | — | Тест-дубль IAgentPlugin |

TestData: 6 JSON — `workflow-with-mcp.json` (валидный) и 5 невалидных (`bad-transport`, `duplicate-mcp`, `http-no-url`, `missing-mcp-ref`, `stdio-no-command`).

### tests/MagenticWorkflowApp.Tests (легаси, 7 файлов)

| Файл | ~стр | [Test]+[Arguments] | Что покрывает |
|---|---|---|---|
| Services/LoggingChatCompletionServiceTests.cs | 297 | 14 | Декоратор SK: логирование, срезание reasoning (в т.ч. потоковое `StreamingStripState`), путь Manager → OnManagerDecision, обрезка текста |
| Services/AgentActivityLoggerTests.cs | 231 | 11 | Буферизация чанков, оба режима отображения, ToolCall/ManagerDecision/ошибки, FlushAllPendingTurns |
| UsingsSmokeTest.cs | ~10 | 2 | Smoke |
| TestDoubles/* (4 файла) | 208 | — | FakeChatCompletionService, RecordingActivityLogger, RecordingConsoleWriter, RecordingLogger |

**Важно:** проект `MagenticWorkflowApp.Tests` **не подключён к `AiAgetnsWorkflowSol.slnx`** — он не собирается и не запускается вместе с решением. При портировании в V2 это надо либо исправить, либо считать его брошенным.

### tests/FakeMcpServer

Мини-приложение (33 строки `Program.cs`) на `ModelContextProtocol 1.4.0` + `Microsoft.Extensions.Hosting`; подключается к тестовому проекту как ProjectReference (без ссылки на сборку) для интеграционного stdio-теста.

---

## ЧАСТЬ Г — окружение

### global.json
```json
{ "test": { "runner": "Microsoft.Testing.Platform" } }
```
SDK-версия не пиннится.

### dotnet.config
```
[dotnet.test.runner]
name = "Microsoft.Testing.Platform"
```
Дублирует настройку раннера для `dotnet test`.

### AiAgetnsWorkflowSol.slnx

| Путь | Папка решения | Примечание |
|---|---|---|
| `src/AiAgetnsWorkflow.csproj` | /src/ | Основной проект |
| `AgentSession/AgentSession.csproj` | /tests/ | `<Build Solution="Debug|*" Project="false" />` — из сборки исключён |
| `tests/AiAgetnsWorkflow.Tests/…csproj` | /tests/ | Основной тестовый |
| `tests/FakeMcpServer/FakeMcpServer.csproj` | /tests/ | Вспомогательный |
| `Gemma/Gemma.csproj` | корень | Посторонний проект |
| `Logic-Test/Logic-Test.csproj` | корень | Посторонний проект (последний коммит «Introducing LogicGrid») |

Отсутствует: `tests/MagenticWorkflowApp.Tests` (см. Часть В).

### src/appsettings.json (83 строки)

| Секция | Содержимое |
|---|---|
| `Logging:LogLevel` | Default Information, Microsoft/System Warning |
| `Serilog` | MinimumLevel Information + Override (Microsoft/System Warning, SemanticKernel[.Agents] Information); WriteTo Console и File (`logs/agents-.log`, rollingInterval Day, шаблон с SourceContext и Properties); Enrich FromLogContext |
| `OpenTelemetry` | ServiceName = `MagenticWorkflowApp` |
| `Ollama` | Endpoint `http://localhost:11434`, DefaultModelId `hadad/qwen3-4bd:Q8_0` (**DefaultModelId в коде нигде не читается**) |
| `Tavily` | ApiKey "", MaxResults 5, SearchDepth advanced, IncludeAnswer true, Endpoint `https://api.tavily.com/search` |
| `Serper` | ApiKey "", Endpoint `https://google.serper.dev/search`, Language ru, Country null, MaxResults 5 |
| `ContextBudget` | MaxInputTokens 32000, MaxToolResultTokens 4000, HistoryWindowMessages 40, Tokenizer tiktoken, CharsPerToken 4.0, Strategy summarize, SummaryMaxTokens 1024 |
| `DeepResearch` | MaxResearchIterations 2, ChatReducerWindow 10, MaxParallelResearchers 4, MaxClarifierTurns 5, SessionsDir ./sessions, ReportsDir ./reports — **эта секция в код не биндится**, реальные значения берутся из `deepResearch` в workflow-JSON |
| `WorkflowSettings` | DefaultConfigPath `workflow-deep-research.json`, EnableDetailedLogging true, SaveVisualizationToFile false (**два последних флага нигде не читаются**) |

Ключи `OpenAI:ApiKey` и API-ключи поисковиков ожидаются из User Secrets (`UserSecretsId 0dbb0e1c-636f-48d5-8b4e-e931d59f46dd`) или env-переменных. `src/secret.json` не читался.

---

## Побочные находки (мёртвое / несогласованное)

1. Пакет `Microsoft.Agents.AI.Workflows.Declarative 1.13.0` подключён, но **ни одного упоминания в коде** — задел под V2 уже оплачен ссылкой.
2. `ManagerConfiguration.EnablePlanReview` — устанавливается в JSON (advanced/simple), нигде не читается.
3. `ConditionalEdgeConfiguration.Parameters` — `confidenceThreshold` и `allowMultiple` не читаются; используется только ключ `keywords`.
4. `AgentConfiguration.ThinkingBudgetTokens` и `ManagerConfiguration.ThinkingBudgetTokens` — задаются, но в коде используется только булев `EnableThinking`.
5. `selectionFunction: "classify_ticket_type"` в workflow-conditional.json не зарегистрирован — тихий fallback на `keywordMatch`.
6. `appsettings.json`: секция `DeepResearch`, `Ollama:DefaultModelId`, `WorkflowSettings:EnableDetailedLogging`, `WorkflowSettings:SaveVisualizationToFile` — не читаются.
7. `TavilySearchPlugin` зарегистрирован в DI, но не используется ни в одном workflow-JSON.
8. Конвенция приватных полей нарушена в `DeepResearchOrchestrator` (`_factory`, `_logger`) и `WorkflowVisualizer` (`_logger`) — остальной код без `_`.
9. Комментарии `settings._note` в advanced/simple («Magentic не бриджит plugins») устарели — `MagenticWorkflowExecutor.BridgeToolsIntoKernelAsync` это делает.
10. `src/logs/` (2 лог-файла) и `src/secret.json` лежат в рабочем дереве.
