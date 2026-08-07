# Спайк 06 — канонический корень YAML для `Microsoft.Agents.AI.Workflows.Declarative` 1.13.0

Статус: **закрыт экспериментально**. Все утверждения ниже проверены сборкой и/или прогоном
в изолированном проекте `net10.0` со ссылками `Microsoft.Agents.AI` / `.Workflows` /
`.Workflows.Declarative` = 1.13.0, `OllamaSharp` 5.4.27.

> Стенд: `%TEMP%\claude\C--Works-AI-AiAgetnsWorkflowApp\<session>\scratchpad\spike0`.
> Режимы драйвера: `build <dir|file>` (только сборка графа), `runlocal <yaml>` (прогон без LLM),
> `runfake <yaml>` (прогон агентов на подставном `IChatClient`), `run <yaml> <model> <input>`
> (прогон на Ollama Cloud), `reflect` / `om` (дамп API и объектной модели).

---

## 1. Канонический корень

### Метод проверки

Движок 1.13.0 **молча игнорирует нераспознанные ключи**: неверная схема даёт вырожденный граф
из 1 executor'а без исключения. Поэтому критерий — не «собралось», а **число executor'ов**.

Опорная формула для линейного списка действий:

```
executors = N_действий + 2      (корневой узел `<id>_Root` + узел триггера `<id>`)
edges     = N_действий + 1
```

### Результаты (3 действия `SendActivity` в каждом файле)

| Корень | Результат | executors | edges | Вывод |
|---|---|---|---|---|
| `beginDialog:` (объект) | OK | **5** | 4 | ✅ работает |
| `trigger:` (объект) | OK | **5** | 4 | ✅ работает, граф побайтово тот же |
| `triggers:` (массив) | `DeclarativeModelException` | — | — | ❌ `Unresolved parent for variant_d: variant_d_Root.` |
| `totallyBogusRootKey:` | OK (!) | **1** | 0 | ⚠️ контроль: тихая деградация |
| без `kind: Workflow` | `DeclarativeModelException` | — | — | ❌ `Unsupported root element: UnknownBotElement. Expected an Workflow.` |

Фактический вывод драйвера:

```
--- a-begindialog.yaml
OK executors=5 edges=4 start=variant_a_Root
   ids: a1, a2, a3, variant_a, variant_a_Root
--- b-trigger.yaml
OK executors=5 edges=4 start=variant_b_Root
   ids: b1, b2, b3, variant_b, variant_b_Root
--- c-garbage.yaml
OK executors=1 edges=0 start=workflow_Root
   ids: workflow_Root
--- d-triggers-plural.yaml
FAIL DeclarativeModelException: Unresolved parent for variant_d: variant_d_Root.
--- e-nokind.yaml
FAIL DeclarativeModelException: Unsupported root element: UnknownBotElement. Expected an Workflow.
```

### Ответ

**Работают оба варианта, `beginDialog:` и `trigger:` — это синонимы одного и того же слота.**
Различий в получившемся графе нет: одинаковое число executor'ов, рёбер, одинаковый
`StartExecutorId`, одинаковый набор id.

Подтверждение в объектной модели (`Microsoft.Agents.ObjectModel.AdaptiveDialog`):

```
P TriggerBase             BeginDialog     <- сюда ложится и `beginDialog:`, и `trigger:`
P ImmutableArray<TriggerBase> Triggers    <- массив; в YAML `triggers:` не взлетает (см. выше)
```

**Рекомендация для 11 файлов: `beginDialog:`** — совпадает с именем CLR-свойства,
принимает ровно один триггер (как и `trigger:`), и не создаёт ложного ожидания,
что рядом можно положить второй триггер.

Обязательный минимум корня:

```yaml
kind: Workflow            # обязательно, иначе Unsupported root element
beginDialog:
  kind: OnConversationStart
  id: my_workflow
  actions: [ ... ]
```

---

## 2. Шесть action'ов

Все шесть **ПОДОБРАНЫ**. Каждый подтверждён и сборкой (executor'ы с id из YAML),
и реальным прогоном (`runlocal` / `runfake`) — то есть действие действительно исполнилось,
а не было тихо проглочено.

| # | Action | Статус | executors | Проверка |
|---|---|---|---|---|
| 1 | `SendActivity` | ✅ | 4 (2 действия) | `MessageActivityEvent` + `WorkflowOutputEvent` с текстом |
| 2 | `SetVariable` / `SetTextVariable` | ✅ | 5 (3 действия) | напечатано `Counter is 1 / Hello there` |
| 3 | `ConditionGroup` | ✅ | 19 | выбрана первая истинная ветка → `High score` |
| 4 | `InvokeAzureAgent` | ✅ | 10 (2 действия) | оба агента вызваны, ответы в стриме |
| 5 | `InvokeFunctionTool` | ✅ | 6 | C#-функция выполнена, результат в переменной |
| 6 | `Foreach` | ✅ | 9 | 3 итерации: `Topic 0: alpha` … `Topic 2: gamma` |

### 2.1 `SendActivity`

Работает **только скалярная форма**. Обе вложенные формы собираются без ошибки,
но во время выполнения не дают ничего (см. грабли §5).

```yaml
- kind: SendActivity
  id: say_hello
  activity: Hello, world
```

Со встроенной подстановкой переменных (фигурные скобки, не Power Fx):

```yaml
- kind: SendActivity
  id: say_result
  activity: "Counter is {Local.Counter} / {Local.Greeting}"
```

### 2.2 `SetVariable` / `SetTextVariable`

`SetVariable.value` — Power Fx-выражение (префикс `=`).
`SetTextVariable.value` — шаблонная строка (без `=`, с подстановкой `{...}`).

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

### 2.3 `ConditionGroup`

Ключ именно `ConditionGroup`, **не `If`**. Элементы `conditions` — без `kind:`
(тип `ConditionItem` подразумевается), с обязательным `id`.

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

### 2.4 `InvokeAzureAgent`

Имя агента резолвится хостом (`ResponseAgentProvider.InvokeAgentAsync(agentId, ...)`),
никакого Azure не требуется. **`conversationId` обязателен, если нужна общая история**
между агентами — без него второй агент получает пустой контекст (см. грабли §5).

```yaml
- kind: InvokeAzureAgent
  id: do_research
  conversationId: =System.ConversationId
  agent:
    name: Researcher          # -> приходит в InvokeAgentAsync как agentId
  input:
    messages: =System.LastMessage.Text
  output:
    messages: Local.ResearchOut
    autoSend: true            # false -> ответ агента не попадает в стрим событий

- kind: InvokeAzureAgent
  id: do_summary
  conversationId: =System.ConversationId
  agent:
    name: Summarizer
  output:                     # input: можно опустить - контекст берётся из conversation
    messages: Local.SummaryOut
    autoSend: true
```

`output.messages` кладёт в переменную **массив `ChatMessage`**, а не строку.
Достать текст:

```yaml
- kind: SendActivity
  id: report
  activity: "DONE: {Last(Local.SummaryOut).Text}"
```

Полный набор полей (из объектной модели): `agent.name`, `agent.version`, `conversationId`,
`input.messages`, `input.arguments`, `input.externalLoop`, `output.autoSend`,
`output.messages`, `output.responseObject`, `output.structuredOutputs`.

### 2.5 `InvokeFunctionTool`

⚠️ **Не вызывает `ResponseAgentProvider.Functions`.** Действие выбрасывает наружу
`RequestInfoEvent`, и хост обязан ответить через `run.SendResponseAsync(...)`.
Без обработчика workflow висит вечно.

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

Код обработчика — §4.2.

### 2.6 `Foreach`

```yaml
- kind: SetVariable
  id: init_topics
  variable: Local.Topics
  value: =["alpha","beta","gamma"]

- kind: Foreach
  id: loop_topics
  items: =Local.Topics
  value: Local.Topic        # текущий элемент
  index: Local.Idx          # индекс, с нуля
  actions:
    - kind: SendActivity
      id: say_topic
      activity: "Topic {Local.Idx}: {Local.Topic}"
```

Порождает служебные executor'ы `<id>_Start`, `<id>_Next`, `<id>_End`, `<id>_Post`.

---

## 3. `ResponseAgentProvider` на Ollama — полный код

### 3.1 Статус сквозного прогона

**Плумбинг работает; прогон против Ollama Cloud НЕ ПРОВЕРЕН — ключ невалиден.**

Цепочка вызовов подтверждена стектрейсом до самого HTTP-запроса:
`InvokeAzureAgentExecutor` → `AgentProviderExtensions.InvokeAgentAsync` →
`OllamaAgentProvider.InvokeAgentAsync` → `ChatClientAgent.RunCoreStreamingAsync` →
`OllamaSharp.OllamaApiClient.ChatAsync` → `401 Unauthorized`.

Ключ из `src/secret.json` проверен напрямую, минуя весь .NET-стек:

| Проверка | Результат |
|---|---|
| `POST https://ollama.com/api/chat`, модель `glm-5.2` | **401** `{"error":"Unauthorized"}` |
| то же, `gpt-oss:120b` | **401** |
| то же, `qwen3.5:397b` | **401** |
| `POST /v1/chat/completions` (OpenAI-совместимый) | **401** |
| `GET /api/ps` (требует авторизации) | **401** `{"error": "unauthorized"}` |
| заголовок `Authorization: <key>` без `Bearer` | **401** |
| заголовок `X-Api-Key: <key>` | **401** |
| `GET /api/tags` (публичный, контроль) | **200**, список моделей отдаётся |

Публичный эндпоинт отвечает 200 — сеть и DNS в порядке. Все авторизованные пути дают 401
на всех трёх моделях и всех трёх формах заголовка. **Ключ протух или отозван; его надо
перевыпустить.** Ни один из трёх моделей-кандидатов не «сработал»: проблема не в модели.

Ключ длиной 57 символов, формат `<32 hex>.<24 base64>` — то есть внешне валидный.
`secret.json` записан с UTF-8 BOM; `File.ReadAllText` его снимает, а вот `json.load` в Python
падает — если будете читать файл скриптами, используйте `utf-8-sig`.

Чтобы проверить остальную часть задачи, тот же путь прогнан через подставной локальный
`IChatClient` (режим `runfake`) — результаты в §4. После замены ключа режим `run` заработает
без единой правки кода.

### 3.2 Настройка клиента (проверенные сигнатуры)

```csharp
// Base URL БЕЗ /api - OllamaSharp сам дописывает "api/chat".
var ollama = new OllamaApiClient(new Uri("https://ollama.com"), model);   // model: "glm-5.2", без ":cloud"
ollama.DefaultRequestHeaders["Authorization"] = "Bearer " + apiKey;
IChatClient chat = (IChatClient)ollama;   // OllamaApiClient реализует IChatClient ЯВНО - каст обязателен
```

Точная сигнатура `AsAIAgent` (проверена рефлексией, `Microsoft.Agents.AI` 1.13.0):

```csharp
static ChatClientAgent AsAIAgent(
    this IChatClient chatClient, string? instructions, string? name, string? description,
    IList<AITool>? tools, ILoggerFactory? loggerFactory, IServiceProvider? services)
```

Использование:

```csharp
Dictionary<string, AIAgent> agents = new(StringComparer.OrdinalIgnoreCase)
{
    ["Researcher"] = chat.AsAIAgent("You are a concise researcher. Answer in at most 2 sentences.", "Researcher"),
    ["Summarizer"] = chat.AsAIAgent("You rewrite the previous answer as a single short bullet point.", "Summarizer"),
};

var options = new DeclarativeWorkflowOptions(new OllamaAgentProvider(agents));
using var reader = new StreamReader(yamlPath);
Workflow workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);
```

### 3.3 Реализация провайдера — целиком

```csharp
using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;

sealed class OllamaAgentProvider : ResponseAgentProvider
{
    readonly Dictionary<string, AIAgent> agents;
    readonly Dictionary<string, List<ChatMessage>> store = new(StringComparer.Ordinal);
    int counter;

    public OllamaAgentProvider(Dictionary<string, AIAgent> agents) => this.agents = agents;

    public override Task<string> CreateConversationAsync(CancellationToken ct)
    {
        var id = "conv-" + Interlocked.Increment(ref this.counter);
        this.store[id] = [];
        return Task.FromResult(id);
    }

    public override Task<ChatMessage> CreateMessageAsync(
        string conversationId, ChatMessage conversationMessage, CancellationToken ct)
    {
        conversationMessage.MessageId ??= Guid.NewGuid().ToString("N");
        Bucket(conversationId).Add(conversationMessage);
        return Task.FromResult(conversationMessage);
    }

    public override Task<ChatMessage> GetMessageAsync(
        string conversationId, string messageId, CancellationToken ct) =>
        Task.FromResult(Bucket(conversationId).First(m => m.MessageId == messageId));

    public override async IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId, string? agentVersion, string? conversationId,
        IEnumerable<ChatMessage> messages, IDictionary<string, object?>? inputArguments,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (!this.agents.TryGetValue(agentId, out var agent))
            throw new InvalidOperationException(
                $"Unknown agent '{agentId}'. Known: {string.Join(", ", this.agents.Keys)}");

        // История = то, что уже в conversation, плюс то, что передало действие.
        // ВАЖНО: `messages` приходит null, если у действия нет блока `input:`.
        var history = new List<ChatMessage>();
        if (conversationId is not null) history.AddRange(Bucket(conversationId));
        foreach (var m in messages ?? []) if (!history.Contains(m)) history.Add(m);

        List<AgentResponseUpdate> collected = [];
        await foreach (var update in agent.RunStreamingAsync(history, cancellationToken: ct)
                                          .ConfigureAwait(false))
        {
            update.AuthorName ??= agentId;
            collected.Add(update);
            yield return update;              // движок сам агрегирует чанки
        }

        // Дописываем ответ в conversation, иначе следующий агент его не увидит.
        if (conversationId is not null && collected.Count > 0)
        {
            var text = string.Concat(collected.Select(u => u.Text));
            Bucket(conversationId).Add(new ChatMessage(ChatRole.Assistant, text)
            {
                AuthorName = agentId,
                MessageId = Guid.NewGuid().ToString("N"),
            });
        }
    }

    public override async IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId, int? limit, string? after, string? before, bool newestFirst,
        [EnumeratorCancellation] CancellationToken ct)
    {
        IEnumerable<ChatMessage> seq = Bucket(conversationId);
        if (newestFirst) seq = seq.Reverse();
        if (limit is > 0) seq = seq.Take(limit.Value);
        foreach (var m in seq) { ct.ThrowIfCancellationRequested(); yield return m; }
        await Task.CompletedTask;
    }

    List<ChatMessage> Bucket(string conversationId)
    {
        if (!this.store.TryGetValue(conversationId, out var list)) this.store[conversationId] = list = [];
        return list;
    }
}
```

Точные абстрактные сигнатуры базового класса (рефлексия, 1.13.0) — совпадают с ТЗ:

```
abstract Task<String> CreateConversationAsync(CancellationToken)
abstract Task<ChatMessage> CreateMessageAsync(String, ChatMessage, CancellationToken)
abstract Task<ChatMessage> GetMessageAsync(String, String, CancellationToken)
abstract IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(String, String, String,
             IEnumerable<ChatMessage>, IDictionary<String,Object>, CancellationToken)
abstract IAsyncEnumerable<ChatMessage> GetMessagesAsync(String, Nullable<Int32>, String, String,
             Boolean, CancellationToken)
```

Плюс наследуемые настраиваемые свойства: `IEnumerable<AIFunction> Functions`,
`bool AllowConcurrentInvocation`, `bool AllowMultipleToolCalls`.

---

## 4. Цикл событий

### 4.1 Код

```csharp
var run = await InProcessExecution.RunStreamingAsync(workflow, input).ConfigureAwait(false);

await foreach (var evt in run.WatchStreamAsync().ConfigureAwait(false))
{
    switch (evt)
    {
        case AgentResponseUpdateEvent u:            // потоковые чанки от агента
            Console.Write(u.Update.Text);
            break;

        case WorkflowOutputEvent o:                 // ИТОГОВЫЙ результат шага
            Console.WriteLine($"[OUTPUT {o.ExecutorId}] {o.Data}");
            break;

        case MessageActivityEvent m:                // текст из SendActivity
            Console.WriteLine($"[SAY] {m.Data}");
            break;

        case RequestInfoEvent r:                    // InvokeFunctionTool ждёт хост
            await HandleRequestAsync(run, r).ConfigureAwait(false);
            break;

        case WorkflowErrorEvent e:
            Console.WriteLine($"[ERROR] {e.Exception}");
            break;

        case ExecutorFailedEvent f:
            Console.WriteLine($"[EXEC-FAILED {f.ExecutorId}] {f.Data}");
            break;
    }
}
```

`AgentResponseUpdateEvent` наследует `WorkflowOutputEvent` — если ловите оба,
ставьте `AgentResponseUpdateEvent` **первым** в `switch`, иначе чанки съест ветка вывода.

### 4.2 Обработчик `RequestInfoEvent` (обязателен для `InvokeFunctionTool`)

```csharp
using Microsoft.Agents.AI.Workflows.Declarative.Events;

static async Task HandleRequestAsync(StreamingRun run, RequestInfoEvent r)
{
    if (!r.Request.TryGetDataAs<ExternalInputRequest>(out var req) || req is null) return;

    List<AIContent> results = [];
    foreach (var call in req.AgentResponse.Messages.SelectMany(m => m.Contents)
                                                   .OfType<FunctionCallContent>())
    {
        var fn = HostFunctions.First(f =>
            string.Equals(f.Name, call.Name, StringComparison.OrdinalIgnoreCase));
        object? value = await fn.InvokeAsync(new AIFunctionArguments(call.Arguments))
                                .ConfigureAwait(false);

        // AIFunction.InvokeAsync отдаёт JsonElement, а интерпретатор его не переваривает:
        // "Unsupported variable type: JsonElement" в FormulaValueExtensions.ToFormula.
        value = Unwrap(value);

        results.Add(new FunctionResultContent(call.CallId, value));
    }

    var reply = new ExternalInputResponse(new ChatMessage(ChatRole.Tool, results));
    await run.SendResponseAsync(r.Request.CreateResponse(reply)).ConfigureAwait(false);
}

static object? Unwrap(object? value) => value is JsonElement je
    ? je.ValueKind switch
    {
        JsonValueKind.String => je.GetString(),
        JsonValueKind.Number => je.TryGetInt64(out var l) ? l : je.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => je.GetRawText(),
    }
    : value;
```

### 4.3 Реально пришедшие типы событий

Подсчёт за прогон `t7` (два `InvokeAzureAgent` + `SendActivity`, `autoSend: true`):

| Тип | Сборка | Комментарий |
|---|---|---|
| `WorkflowStartedEvent` | Workflows | один в начале |
| `SuperStepStartedEvent` / `SuperStepCompletedEvent` | Workflows | по паре на суперстеп |
| `ExecutorInvokedEvent` / `ExecutorCompletedEvent` | Workflows | по паре на executor |
| `DeclarativeActionInvokedEvent` / `DeclarativeActionCompletedEvent` | Declarative | `Data` = CLR-тип action'а, напр. `Microsoft.Agents.ObjectModel.InvokeAzureAgent` |
| `ConversationUpdateEvent` | Declarative | `Data` = id созданного conversation |
| `AgentResponseUpdateEvent` | Workflows | потоковые чанки; 15 штук за прогон |
| `AgentResponseEvent` | Workflows | агрегированный ответ агента |
| `MessageActivityEvent` | Declarative | текст `SendActivity` |
| `WorkflowOutputEvent` | Workflows | итог шага; `ExecutorId` = id из YAML |
| `RequestInfoEvent` | Workflows | только при `InvokeFunctionTool` |
| `ExecutorFailedEvent` + `WorkflowErrorEvent` | Workflows | при падении: сначала первый, потом второй |

Не наблюдались (в этих сценариях): `SubworkflowErrorEvent`, `SubworkflowWarningEvent`,
`WorkflowWarningEvent`, `Magentic*`.

### 4.4 Как передаётся вход и как достаётся результат

**Вход.** `InProcessExecution.RunStreamingAsync(workflow, input)` — `input` того типа,
которым параметризован `Build<TInput>`. Для `Build<string>` строка превращается в
`ChatMessage(user, input)` через `DeclarativeWorkflowBuilder.DefaultTransform`.
Внутри YAML он доступен как `=System.LastMessage.Text`.

Подтверждено (диагностика внутри провайдера):

```
[PROVIDER agentId=Researcher conv=conv-1 input.messages=user:What is a workflow engine? args= history=2]
[PROVIDER agentId=Summarizer conv=conv-1 input.messages=null args=null history=2]
```

**Результат.** Три способа, в порядке надёжности:

1. `WorkflowOutputEvent.Data` последнего действия — итог шага, `ExecutorId` совпадает с YAML-id.
2. Переменная из `output.messages` + Power Fx: `{Last(Local.SummaryOut).Text}`.
3. Накопление `AgentResponseUpdateEvent.Update.Text` — только для живого отображения.

---

## 5. Грабли и расхождения с документацией

1. **Тихая деградация — главная ловушка.** Нераспознанный ключ на любом уровне ниже корня
   не даёт ни исключения, ни предупреждения. Мусорный корень собрался в граф из 1 executor'а.
   **Всегда проверять `ReflectExecutors().Count` против числа действий.**

2. **`activity` принимает только скаляр.** Обе вложенные формы собрались, но при выполнении
   не выдали ничего:
   ```yaml
   activity:                       # НЕ РАБОТАЕТ (тихо)
     kind: ActivityTemplate
     text: ...
   activity:                       # ТОЖЕ НЕ РАБОТАЕТ (тихо), хотя MessageActivityTemplate.Text
     kind: MessageActivityTemplate #   есть в объектной модели как ImmutableArray<TemplateLine>
     text:
       - line one
   ```
   Прогон `t9`: из трёх `SendActivity` сработал только скалярный. Документационное
   `activity.text` — неверно для 1.13.0.

3. **Power Fx парсится в культуре текущего потока.** На ru-RU машине разделитель списка — `;`,
   и `=["a","b","c"]` падает с
   `Error 8-9: Непредусмотренные символы. Формула содержит "Error", где ожидается "BracketClose"`.
   Лечится до создания workflow:
   ```csharp
   CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
   Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
   ```
   Без этого все YAML с массивами и многоаргументными функциями Power Fx сломаются
   на машине разработчика с русской локалью. Заложить в хост-код.

4. **`conversationId` не прокидывается сам.** Без явного `conversationId: =System.ConversationId`
   провайдер получает пустой id, второй агент стартует с нулевой историей и отвечает «в пустоту».
   С ним — `history=2` и корректная цепочка. Для каждого `InvokeAzureAgent` в цепочке
   этот ключ обязателен.

5. **`messages` в `InvokeAgentAsync` равен `null`,** если у действия нет блока `input:`.
   Без `?? []` — `NullReferenceException`, который движок оборачивает в
   `DeclarativeActionException` и роняет весь workflow.

6. **`InvokeFunctionTool` не использует `ResponseAgentProvider.Functions`.** Он поднимает
   `RequestInfoEvent`, и без ответа хоста workflow висит бесконечно (проверено: таймаут).
   `requireApproval: false` на это не влияет — внешний запрос приходит в любом случае.

7. **`FunctionResultContent` не принимает `JsonElement`.** `AIFunction.InvokeAsync` возвращает
   именно его, а `FormulaValueExtensions.ToFormula` бросает
   `DeclarativeModelException: Unsupported variable type: JsonElement`. Разворачивать вручную.

8. **`output.messages` — это массив `ChatMessage`, не строка.** Прямая подстановка
   `{Local.SummaryOut}` печатает JSON-массив с полями `Author`/`Content`/`Id`/`Role`/`Text`.
   Нужен `{Last(Local.SummaryOut).Text}`.

9. **`autoSend: false` глушит поток.** Ни одного `AgentResponseUpdateEvent`, ответ виден только
   через переменную из `output.messages`.

10. **`triggers:` (множественное число) не работает,** хотя `AdaptiveDialog.Triggers` существует
    в объектной модели: `Unresolved parent for <id>: <id>_Root`. Один триггер на файл.

11. **`If` вместо `ConditionGroup`** — не проверялся как рабочий; объектная модель знает только
    `ConditionGroup` + `ConditionItem`. Использовать `ConditionGroup`.

12. **OllamaSharp 5.4.30 не существует в локальном кеше** (максимум 5.4.27). Работали на 5.4.27.

13. **`secret.json` с UTF-8 BOM.** `File.ReadAllText` его снимает; сторонние парсеры — нет.

---

## 6. Sanity-check: точные имена

Метод подсчёта executor'ов (класс `Microsoft.Agents.AI.Workflows.Workflow`):

```csharp
Dictionary<string, ExecutorBinding> ReflectExecutors()
Dictionary<string, HashSet<EdgeInfo>> ReflectEdges()
Dictionary<string, RequestPortInfo> ReflectPorts()
```

Готовая проверка:

```csharp
var execs = workflow.ReflectExecutors();
var edgeCount = workflow.ReflectEdges().Values.Sum(v => v.Count);
Console.WriteLine($"executors={execs.Count} edges={edgeCount} start={workflow.StartExecutorId}");
Console.WriteLine("ids: " + string.Join(", ", execs.Keys.OrderBy(x => x)));
```

Печать `ids` важнее числа: id executor'ов совпадают с `id` из YAML, поэтому пропавший
шаг виден сразу. Есть и свойства-эквиваленты без вызова метода — `ExecutorBindings`,
`Edges`, `Ports`.

Сборка workflow:

```csharp
static Workflow DeclarativeWorkflowBuilder.Build<TInput>(
    TextReader yamlReader, DeclarativeWorkflowOptions options, Func<TInput, ChatMessage>? inputTransform = null)
static Workflow DeclarativeWorkflowBuilder.Build<TInput>(
    string workflowFile, DeclarativeWorkflowOptions options, Func<TInput, ChatMessage>? inputTransform = null)
```

`DeclarativeWorkflowOptions` имеет единственный конструктор `.ctor(ResponseAgentProvider agentProvider)`;
остальное — сеттеры: `McpToolHandler`, `HttpRequestHandler`, `Configuration`, `ConversationId`,
`MaximumCallDepth`, `MaximumExpressionLength`, `LoggerFactory`, `ConfigureTelemetry`,
`TelemetryActivitySource`.

---

## 7. Что осталось непроверенным

- Реальный ответ модели Ollama Cloud — **НЕ ПРОВЕРЕНО**, ключ отдаёт 401 (§3.1). Нужен новый ключ.
- Вложенная форма `activity` в каком-либо виде — **НЕ ПОДОБРАНА**; рабочей считать только скалярную.
- `input.arguments` у `InvokeAzureAgent` — не проверялся (в прогоне `inputArguments` приходил `null`).
- `output.responseObject` / `output.structuredOutputs` — не проверялись.
- `Question`, `InvokeAzureAgent` с `externalLoop`, подпроцессы — вне объёма спайка.
