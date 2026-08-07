# Microsoft Agent Framework — декларативные workflow (YAML). Схема формата

Дата исследования: 2026-08-06. Всё ниже получено реальными запросами к докам и репозиторию,
ничего не восстановлено «по памяти».

## Источники

| Что | URL |
|---|---|
| Основная статья (C# pivot) | https://learn.microsoft.com/en-us/agent-framework/workflows/declarative?pivots=programming-language-csharp |
| Actions Reference | https://learn.microsoft.com/en-us/agent-framework/user-guide/workflows/declarative-workflows/actions-reference — **редиректит на ту же статью** |
| Advanced Patterns | https://learn.microsoft.com/en-us/agent-framework/user-guide/workflows/declarative-workflows/advanced-patterns — **редиректит на ту же статью** |
| Примеры workflow YAML | https://github.com/microsoft/agent-framework/tree/main/declarative-agents/workflow-samples |
| Примеры .NET | https://github.com/microsoft/agent-framework/tree/main/dotnet/samples/03-workflows/Declarative |
| Исходники интерпретатора | https://github.com/microsoft/agent-framework/tree/main/dotnet/src/Microsoft.Agents.AI.Workflows.Declarative |

> Важно: три «разных» URL из задания — это одна и та же статья `Declarative Workflows - Overview`
> (148 секций). Отдельных дочерних страниц «YAML schema» / «actions» / «variables» / «expressions»
> в learn.microsoft.com **НЕ НАЙДЕНО** — весь материал сведён в один документ с пивотами C#/Python.
> Формального JSON/XSD-описания схемы в репозитории тоже **НЕ НАЙДЕНО**; схема задаётся
> C#-типами пакета `Microsoft.Agents.ObjectModel` (Copilot Studio / Bot Framework object model).

---

## 1. Структура YAML-документа верхнего уровня

Источник: https://learn.microsoft.com/en-us/agent-framework/workflows/declarative?pivots=programming-language-csharp
(раздел «Action Types → C# YAML Structure»)

Дословно из документации:

```yaml
#
# Workflow description as a comment
#
kind: Workflow
trigger:

  kind: OnConversationStart
  id: my_workflow
  actions:

    - kind: ActionType
      id: unique_action_id
      displayName: Human readable name
      # Action-specific properties
```

Таблица обязательности (дословно из «Structure Elements»):

| Element | Required | Description |
|---|---|---|
| `kind` | Yes | Must be `Workflow` |
| `trigger.kind` | Yes | Trigger type (typically `OnConversationStart`) |
| `trigger.id` | Yes | Unique identifier for the workflow |
| `trigger.actions` | Yes | List of actions to execute |

### Общая структура любого action

```yaml
- kind: ActionType      # Required: The type of action
  id: unique_id         # Optional: Unique identifier for referencing
  displayName: Name     # Optional: Human-readable name for logging
  # Action-specific properties...
```

### Важное расхождение C# vs Python

Документация в Python-пивоте показывает **другую** структуру верхнего уровня —
`name` / `description` / `inputs` / `actions` без `trigger`:

```yaml
name: greeting-workflow
description: A simple workflow that greets the user

inputs:
  name:
    type: string
    description: The name of the person to greet

actions:
  - kind: SetVariable
    ...
```

**Для C# это неприменимо.** Ни в одном из 12 реальных `.yaml` в репозитории (проверено
grep'ом по всем файлам) нет ключей `inputs:`, `name:`, `description:` на верхнем уровне.
Единственные top-level ключи в реальных C#-примерах: `kind`, `trigger` и (в одном файле)
`maxTurns`. Соответственно `Workflow.Inputs.*` — конструкция Python-пивота; в C#-примерах
вход берётся из `System.LastMessage`.

Подтверждение из исходника
(`Interpreter/WorkflowActionVisitor.cs` → `DeclarativeWorkflowBuilder.ReadWorkflow`):

```csharp
BotElement rootElement = YamlSerializer.Deserialize<BotElement>(yamlReader) ?? throw new DeclarativeModelException("Workflow undefined.");

// "Workflow" is an alias for "AdaptiveDialog"
if (rootElement is not AdaptiveDialog workflowElement)
{
    throw new DeclarativeModelException($"Unsupported root element: {rootElement.GetType().Name}. Expected an {nameof(Workflow)}.");
}
```

То есть `kind: Workflow` — псевдоним `AdaptiveDialog` из объектной модели Copilot Studio.

### МИНИМАЛЬНЫЙ РАБОЧИЙ ПРИМЕР (целиком)

Дословно `declarative-agents/workflow-samples/Marketing.yaml` — самый короткий
реальный workflow в репозитории (30 строк, три агента последовательно):

```yaml
#
# This workflow demonstrates sequential agent interaction to develop product marketing copy.
#
# Example input: 
# An eco-friendly stainless steel water bottle that keeps drinks cold for 24 hours.
#
kind: Workflow
trigger:

  kind: OnConversationStart
  id: workflow_demo
  actions:

    - kind: InvokeAzureAgent
      id: invoke_analyst
      conversationId: =System.ConversationId
      agent:
        name: AnalystAgent

    - kind: InvokeAzureAgent
      id: invoke_writer
      conversationId: =System.ConversationId
      agent:
        name: WriterAgent

    - kind: InvokeAzureAgent
      id: invoke_editor
      conversationId: =System.ConversationId
      agent:
        name: EditorAgent
```

Ещё меньший вариант без агентов вообще — три обязательных уровня плюс один action:

```yaml
kind: Workflow
trigger:
  kind: OnConversationStart
  id: minimal_workflow
  actions:
    - kind: SendActivity
      id: say_hello
      activity: Hello
```

(Собрано из документированных `SendActivity` и «Structure Elements»; проверка запуском
не проводилась.)

### Прочие top-level ключи

`declarative-agents/workflow-samples/DeepResearch.yaml`:

```yaml
kind: Workflow
maxTurns: 500
trigger:
  ...
```

`maxTurns` в документации **НЕ НАЙДЕН**, но реально присутствует в официальном примере.

---

## 2. Перечень action/node-типов

### 2.1 Таблица из документации («Actions Quick Reference»)

Дословно:

| Action | Category | Description |
|---|---|---|
| `SetVariable` | Variable | Set a single variable |
| `SetMultipleVariables` | Variable | Set multiple variables |
| `ResetVariable` | Variable | Clear a variable |
| `If` | Control Flow | Conditional branching |
| `ConditionGroup` | Control Flow | Multi-branch switch |
| `Foreach` | Control Flow | Iterate over collection |
| `BreakLoop` | Control Flow | Exit current loop |
| `ContinueLoop` | Control Flow | Skip to next iteration |
| `GotoAction` | Control Flow | Jump to action by ID |
| `SendActivity` | Output | Send message to user |
| `InvokeAzureAgent` | Agent | Call Azure AI agent |
| `InvokeFunctionTool` | Tool | Invoke registered function |
| `InvokeMcpTool` | Tool | Invoke MCP server tool |
| `HttpRequestAction` | HTTP | Call HTTP endpoint |
| `Question` | Human-in-the-Loop | Ask user a question |
| `RequestExternalInput` | Human-in-the-Loop | Request external input |
| `EndWorkflow` | Workflow Control | Terminate workflow |
| `EndConversation` | Workflow Control | End conversation |
| `CreateConversation` | Workflow Control | Create new conversation |
| `AddConversationMessage` | Conversation | Add message to thread (C# ✅ / Python ❌) |
| `CopyConversationMessages` | Conversation | Copy messages (C# ✅ / Python ❌) |
| `RetrieveConversationMessage` | Conversation | Get single message (C# ✅ / Python ❌) |
| `RetrieveConversationMessages` | Conversation | Get multiple messages (C# ✅ / Python ❌) |

### 2.2 Авторитетный список из исходника (полнее документации)

`dotnet/src/Microsoft.Agents.AI.Workflows.Declarative/Interpreter/WorkflowActionVisitor.cs` —
каждый `protected override void Visit(X item)` = поддерживаемый `kind`:

```
ActionScope, ConditionGroup, GotoAction, Foreach, BreakLoop, ContinueLoop,
Question, RequestExternalInput, EndDialog, EndConversation,
CancelAllDialogs, CancelDialog, CreateConversation,
AddConversationMessage, CopyConversationMessages,
InvokeAzureAgent, InvokeFunctionTool,
RetrieveConversationMessage, RetrieveConversationMessages,
SetVariable, SetMultipleVariables, SetTextVariable, ClearAllVariables, ResetVariable,
EditTable, EditTableV2, ParseValue, SendActivity,
InvokeMcpTool, HttpRequestAction
```

Соответствующие исполнители в `ObjectModel/*.cs`: `AddConversationMessageExecutor`,
`ClearAllVariablesExecutor`, `ConditionGroupExecutor`, `CopyConversationMessagesExecutor`,
`CreateConversationExecutor`, `EditTableExecutor`, `EditTableV2Executor`, `ForeachExecutor`,
`HttpRequestExecutor`, `InvokeAzureAgentExecutor`, `InvokeFunctionToolExecutor`,
`InvokeMcpToolExecutor`, `ParseValueExecutor`, `QuestionExecutor`,
`RequestExternalInputExecutor`, `ResetVariableExecutor`, `RetrieveConversationMessageExecutor`,
`RetrieveConversationMessagesExecutor`, `SendActivityExecutor`, `SetMultipleVariablesExecutor`,
`SetTextVariableExecutor`, `SetVariableExecutor`.

**Не описаны в документации, но поддержаны и используются в примерах:**
`SetTextVariable`, `ClearAllVariables`, `EditTable`, `EditTableV2`, `ParseValue`,
`CancelDialog`, `CancelAllDialogs`, `SendMessage`.

**Расхождение имён docs vs интерпретатор.** В примерах встречаются `kind: EndWorkflow`
и `kind: SendMessage`, а во `Visit`-перегрузках — `EndDialog` и `SendActivity`.
Судя по всему это YAML-псевдонимы объектной модели (как `Workflow` = `AdaptiveDialog`),
но явного маппинга псевдонимов в репозитории **НЕ НАЙДЕНО** — вывод сделан по факту
того, что рабочие официальные примеры используют `EndWorkflow`/`SendMessage`.
Тест `UnitTests/Workflows/CaseInsensitive.yaml` указывает, что `kind` регистронезависим;
`BadKind.yaml` — что неизвестный `kind` даёт ошибку.

### 2.3 Явно НЕ поддерживаемые (`=> this.NotSupported(item)`)

Дословный список из `WorkflowActionVisitor.cs`, регион `#region Not supported`:

```
InvokeAzureResponse, AnswerQuestionWithAI, DeleteActivity, GetActivityMembers,
UpdateActivity, ActivateExternalTrigger, DisableTrigger, WaitForConnectorTrigger,
InvokeConnectorAction, InvokeCustomModelAction, InvokeFlowAction,
InvokeAIBuilderModelAction, InvokeSkillAction, AdaptiveCardPrompt, CSATQuestion,
OAuthInput, BeginDialog, UnknownDialogAction, RepeatDialog, ReplaceDialog,
EmitEvent, GetConversationMembers, RecognizeIntent, TransferConversation,
TransferConversationV2, SignOutUser, LogCustomTelemetryEvent,
DisconnectedNodeContainer, CreateSearchQuery, SearchKnowledgeSources,
SearchAndSummarizeWithCustomModel, SearchAndSummarizeContent
```

Отдельно отметим: **`beginDialog` из вопроса задания — НЕ поддерживается** (`BeginDialog` в списке выше).

### 2.4 YAML-ключи по типам действий

Все примеры ниже — дословно из документации, если не указано иное.

#### Переменные

`SetVariable`:

```yaml
- kind: SetVariable
  id: set_greeting
  displayName: Set greeting message
  variable: Local.greeting
  value: Hello World
```

С выражением:

```yaml
- kind: SetVariable
  variable: Local.fullName
  value: =Concat(Local.firstName, " ", Local.lastName)
```

| Property | Required | Description |
|---|---|---|
| `variable` | Yes | Variable path (e.g., `Local.name`, `Workflow.Outputs.result`) |
| `value` | Yes | Value to set (literal or expression) |

`SetMultipleVariables`:

```yaml
- kind: SetMultipleVariables
  id: initialize_vars
  displayName: Initialize variables
  variables:
    Local.counter: 0
    Local.status: pending
    Local.message: =Concat("Processing order ", Local.orderId)
```

`ResetVariable`:

```yaml
- kind: ResetVariable
  id: clear_counter
  variable: Local.counter
```

`SetTextVariable` (в документации отсутствует; дословно из
`dotnet/samples/03-workflows/Declarative/InputArguments/InputArguments.yaml`) — многострочный
текст с интерполяцией `{...}` без ведущего `=`:

```yaml
    - kind: SetTextVariable
      id: set_status_message
      variable: Local.LocationStatusInput
      value: |-
          AGENT - {MessageText(Local.TriageResponse)}

          USER - {MessageText(Local.NextInput)}
```

#### Условие / ветвление

`If` (документация; в реальных C#-примерах не встречается ни разу — везде `ConditionGroup`):

```yaml
- kind: If
  id: check_age
  displayName: Check user age
  condition: =Workflow.Inputs.age >= 18
  then:
    - kind: SendActivity
      activity:
        text: "Welcome, adult user!"
  else:
    - kind: SendActivity
      activity:
        text: "Welcome, young user!"
```

| Property | Required | Description |
|---|---|---|
| `condition` | Yes | Expression that evaluates to true/false |
| `then` | Yes | Actions to execute if condition is true |
| `else` | No | Actions to execute if condition is false |

`ConditionGroup` (switch/case, первое совпадение выигрывает):

```yaml
- kind: ConditionGroup
  id: route_by_category
  displayName: Route based on category
  conditions:
    - condition: =Local.category = "electronics"
      id: electronics_branch
      actions:
        - kind: SetVariable
          variable: Local.department
          value: Electronics Team
    - condition: =Local.category = "clothing"
      id: clothing_branch
      actions:
        - kind: SetVariable
          variable: Local.department
          value: Clothing Team
  elseActions:
    - kind: SetVariable
      variable: Local.department
      value: General Support
```

| Property | Required | Description |
|---|---|---|
| `conditions` | Yes | List of condition/actions pairs (first match wins) |
| `elseActions` | No | Actions if no condition matches |

#### Циклы

`Foreach`:

```yaml
- kind: Foreach
  id: process_items
  displayName: Process each item
  source: =Local.items
  itemName: item
  indexName: index
  actions:
    - kind: SendActivity
      activity:
        text: =Concat("Processing item ", index, ": ", item)
```

| Property | Required | Description |
|---|---|---|
| `source` | Yes | Expression returning a collection |
| `itemName` | No | Variable name for current item (default: `item`) |
| `indexName` | No | Variable name for current index (default: `index`) |
| `actions` | Yes | Actions to execute for each item |

`BreakLoop` / `ContinueLoop`:

```yaml
- kind: Foreach
  source: =Local.items
  actions:
    - kind: If
      condition: =item = "stop"
      then:
        - kind: BreakLoop
    - kind: SendActivity
      activity:
        text: =item
```

`GotoAction` — основной способ организовать цикл в реальных примерах
(отдельного `While` в схеме нет):

```yaml
- kind: SetVariable
  id: start_label
  variable: Local.attempts
  value: =Local.attempts + 1

- kind: SendActivity
  activity:
    text: =Concat("Attempt ", Local.attempts)

- kind: If
  condition: =And(Local.attempts < 3, Not(Local.success))
  then:
    - kind: GotoAction
      actionId: start_label
```

| Property | Required | Description |
|---|---|---|
| `actionId` | Yes | ID of the action to jump to |

#### Вызов агента

`InvokeAzureAgent` — базовый вызов:

```yaml
- kind: InvokeAzureAgent
  id: call_assistant
  displayName: Call assistant agent
  agent:
    name: AssistantAgent
  conversationId: =System.ConversationId
```

С входом и выходом:

```yaml
- kind: InvokeAzureAgent
  id: call_analyst
  displayName: Call analyst agent
  agent:
    name: AnalystAgent
  conversationId: =System.ConversationId
  input:
    messages: =Local.userMessage
    arguments:
      topic: =Local.topic
  output:
    responseObject: Local.AnalystResult
    messages: Local.AnalystMessages
    autoSend: true
```

С внешним циклом (крутится, пока условие истинно):

```yaml
- kind: InvokeAzureAgent
  id: support_agent
  agent:
    name: SupportAgent
  input:
    externalLoop:
      when: =Not(Local.IsResolved)
  output:
    responseObject: Local.SupportResult
```

| Property | Required | Description |
|---|---|---|
| `agent.name` | Yes | Name of the registered agent |
| `conversationId` | No | Conversation context identifier |
| `input.messages` | No | Messages to send to the agent |
| `input.arguments` | No | Additional arguments for the agent |
| `input.externalLoop.when` | No | Condition to continue agent loop |
| `output.responseObject` | No | Path to store agent response |
| `output.messages` | No | Path to store conversation messages |
| `output.autoSend` | No | Automatically send response to user |

#### Вызов инструментов

`InvokeFunctionTool`:

```yaml
- kind: InvokeFunctionTool
  id: invoke_weather
  displayName: Get weather data
  functionName: get_weather
  arguments:
    location: =Local.location
    unit: =Local.unit
  output:
    result: Local.weatherInfo
    messages: Local.weatherToolCallItems
    autoSend: true
```

| Property | Required | Description |
|---|---|---|
| `functionName` | Yes | Name of the registered function to invoke |
| `arguments` | No | Arguments to pass to the function |
| `output.result` | No | Path to store the function result |
| `output.messages` | No | Path to store function messages |
| `output.autoSend` | No | Automatically send result to user |

Реальный C#-пример добавляет недокументированные `conversationId` и `requireApproval`
(`dotnet/samples/03-workflows/Declarative/InvokeFunctionTool/InvokeFunctionTool.yaml`):

```yaml
    - kind: InvokeFunctionTool
      id: invoke_get_specials
      conversationId: =System.ConversationId
      requireApproval: true
      functionName: GetSpecials
      output:
        autoSend: true
        result: Local.Specials
        messages: Local.FunctionMessage
```

`InvokeMcpTool`:

```yaml
- kind: InvokeMcpTool
  id: search_docs
  serverUrl: https://learn.microsoft.com/api/mcp
  serverLabel: microsoft_docs
  toolName: microsoft_docs_search
  arguments:
    query: =Local.searchQuery
  output:
    result: Local.searchResults
    messages: Local.toolMessage
    autoSend: true
```

| Property | Required | Description |
|---|---|---|
| `serverUrl` | Yes | MCP server URL |
| `toolName` | Yes | Tool name on the MCP server |
| `serverLabel` | No | Human-readable server label |
| `arguments` | No | Arguments passed to the tool |
| `headers` | No | Request headers; empty values are skipped |
| `connection.name` | No | Named connection for custom handlers |
| `conversationId` | No | Adds successful tool output to the conversation |
| `requireApproval` | No | Requests approval before invoking the tool |
| `output.result` | No | Path to store parsed tool output |
| `output.messages` | No | Path to store the tool message |
| `output.autoSend` | No | Emits tool output to the workflow result; defaults to `true` |

`HttpRequestAction`:

```yaml
- kind: HttpRequestAction
  id: fetch_repo_info
  method: GET
  url: =Concat("https://api.github.com/repos/", Local.repoName)
  headers:
    Accept: application/vnd.github+json
    User-Agent: agent-framework
  queryParameters:
    per_page: 10
  response: Local.repoInfo
  responseHeaders: Local.repoHeaders
```

| Property | Required | Description |
|---|---|---|
| `url` | Yes | Absolute request URL |
| `method` | No | HTTP method; defaults to `GET` |
| `headers` | No | Request headers |
| `queryParameters` | No | Query parameters appended to the URL |
| `body` | No | Request body; use `kind: json`, `raw`, or `none` |
| `requestTimeoutInMilliseconds` | No | Per-request timeout |
| `connection.name` | No | Named connection for custom handlers |
| `conversationId` | No | Adds a successful response body to the conversation |
| `response` | No | Path to store the parsed response body |
| `responseHeaders` | No | Path to store response headers |

Оба требуют настроенного handler'а, иначе — исключение на этапе построения графа:

```
"MCP tool handler not configured. Set McpToolHandler in DeclarativeWorkflowOptions to use InvokeMcpTool actions."
"HTTP request handler not configured. Set HttpRequestHandler in DeclarativeWorkflowOptions to use HttpRequestAction actions."
```

#### Сообщение пользователю

`SendActivity` (документация — объектная форма):

```yaml
- kind: SendActivity
  id: send_welcome
  displayName: Send welcome message
  activity:
    text: "Welcome to our service!"
```

| Property | Required | Description |
|---|---|---|
| `activity` | Yes | The activity to send |
| `activity.text` | Yes | Message text (literal or expression) |

Но **все реальные C#-примеры используют скалярную форму** `activity: <текст>` с
интерполяцией `{...}` (дословно из `CustomerSupport.yaml` / `MathChat.yaml`):

```yaml
    - kind: SendActivity
      id: log_ticket
      activity: "Created ticket #{Local.TicketParameters.TicketId}"
```

```yaml
            - kind: SendActivity
              id: sendActivity_done
              activity: GOLD STAR!
```

`SendMessage` (в документации **НЕ НАЙДЕН**; дословно из `InvokeHttpRequest.yaml`),
ключ полезной нагрузки — `message`, а не `activity`:

```yaml
    - kind: SendMessage
      id: show_repo_summary
      message: "Fetched repo: visibility={Local.RepoInfo.visibility}, description={Local.RepoInfo.description}"
```

#### Human-in-the-loop

`Question` (документация):

```yaml
- kind: Question
  id: ask_name
  displayName: Ask for user name
  question:
    text: "What is your name?"
  variable: Local.userName
  default: "Guest"
```

Реальный C#-пример использует другой набор ключей — `property`, `prompt.kind`, `entity`
(дословно из `ConfirmInput.yaml`); документированные `question.text` / `variable` там не
встречаются:

```yaml
    - kind: Question
      id: question_confirm
      alwaysPrompt: false
      autoSend: false
      property: Local.ConfirmedInput
      prompt:
        kind: Message
        text:
            - "CONFIRM:"
      entity:
        kind: StringPrebuiltEntity
```

`RequestExternalInput`:

```yaml
- kind: RequestExternalInput
  id: request_approval
  displayName: Request manager approval
  prompt:
    text: "Please provide approval for this request."
  variable: Local.approvalResult
  default: "pending"
```

#### Завершение и управление разговором

```yaml
- kind: EndWorkflow
  id: finish
  displayName: End workflow
```

```yaml
- kind: EndConversation
  id: end_chat
  displayName: End conversation
```

```yaml
- kind: CreateConversation
  id: create_new_conv
  displayName: Create new conversation
  conversationId: Local.NewConversationId
```

| Property | Required | Description |
|---|---|---|
| `conversationId` | Yes | Path to store the new conversation ID |

Обратите внимание на асимметрию в реальных примерах: при **создании** разговора
`conversationId` пишется без `=` (это путь назначения), при **использовании** — с `=`
(это выражение-чтение):

```yaml
            - kind: CreateConversation
              id: conversation_support
              conversationId: Local.SupportConversationId

            - kind: InvokeAzureAgent
              id: support_agent
              conversationId: =Local.SupportConversationId
```

---

## 3. Язык выражений

Да, **Power Fx**. Прямое подтверждение — каталог
`dotnet/src/Microsoft.Agents.AI.Workflows.Declarative/PowerFx/` (`RecalcEngineFactory.cs`,
`WorkflowExpressionEngine.cs`, `WorkflowFormulaState.cs`, `TypeSchema.cs`, `SystemScope.cs`)
и свойство `DeclarativeWorkflowOptions.MaximumCallDepth`:
«Defines the maximum number of nested calls allowed in a **PowerFx** formula».

### Синтаксис ссылок

Из раздела «Core Concepts → Expression Language», дословно:

```yaml
# Literal value (no evaluation)
value: Hello

# Expression (evaluated at runtime)
value: =Concat("Hello, ", Workflow.Inputs.name)
```

Два механизма, их нельзя путать:

1. **Префикс `=`** — всё значение является выражением Power Fx: `value: =Local.X + 1`.
2. **Интерполяция `{...}`** внутри строкового литерала — используется в `SendActivity.activity`,
   `SendMessage.message` и `SetTextVariable.value`: `activity: "Created ticket #{Local.TicketParameters.TicketId}"`.

Синтаксис `{{...}}` в YAML-workflow **НЕ НАЙДЕН** (двойные фигурные скобки встречаются только
в C#-коде — в `Instructions` определений агентов Foundry, это шаблоны агента, а не workflow).
Формы `=Global.Foo` в C#-примерах тоже **НЕ НАЙДЕНО** — пространства имён другие (см. ниже).

### Пространства имён переменных

Дословно из «Core Concepts → Variable Namespaces»:

| Namespace | Description | Example |
|---|---|---|
| `Local.*` | Variables local to the workflow | `Local.message` |
| `Workflow.Inputs.*` | Input parameters | `Workflow.Inputs.name` |
| `Workflow.Outputs.*` | Output values | `Workflow.Outputs.result` |
| `System.*` | System-provided values | `System.ConversationId` |

Системные переменные:

| Variable | Description |
|---|---|
| `System.ConversationId` | Current conversation identifier |
| `System.LastMessage` | The most recent message |
| `System.Timestamp` | Current timestamp |

> Замечание по практике: `Workflow.Inputs.*` / `Workflow.Outputs.*` встречаются только в
> Python-разделе документации. В 12 реальных C#-примерах используются исключительно
> `Local.*` и `System.*`.

### Операторы сравнения (дословно)

| Operator | Description | Example |
|---|---|---|
| `=` | Equal to | `=Workflow.Inputs.status = "active"` |
| `<>` | Not equal to | `=Workflow.Inputs.status <> "deleted"` |
| `<` | Less than | `=Workflow.Inputs.age < 18` |
| `>` | Greater than | `=Workflow.Inputs.count > 0` |
| `<=` | Less than or equal | `=Workflow.Inputs.score <= 100` |
| `>=` | Greater than or equal | `=Workflow.Inputs.quantity >= 1` |

### Функции

Документация называет только три: `Concat(str1, str2, ...)`, `If(condition, trueValue, falseValue)`,
`IsBlank(value)`. Полного перечня в документации **НЕ НАЙДЕНО**.

Фактически в официальных примерах используются также стандартные функции Power Fx:
`Not`, `And`, `Or`, `Upper`, `Find`, `Search`, `First`, `CountRows`, `ForAll`, `Value`,
`Concatenate`, оператор конкатенации `&`, интерполированные строки `$"..."`, а также
табличные литералы:

```yaml
    - kind: SetVariable
      id: setVariable_aASlmF
      displayName: List all available agents for this orchestrator
      variable: Local.AvailableAgents
      value: |-
        =[
            {
                name: "WeatherAgent", 
                description: "Able to retrieve weather information"
            },
            {
                name: "CoderAgent", 
                description: "Able to write and execute Python code"
            },
            {
                name: "KnowledgeAgent", 
                description: "Able to perform generic websearches"
            }
        ]

    - kind: SetVariable
      id: setVariable_V6yEbo
      displayName: Get a summary of all the agents for use in prompts
      variable: Local.TeamDescription
      value: "=Concat(ForAll(Local.AvailableAgents, $\"- \" & name & $\": \" & description), Value, \"\n\")"
```

Плюс **четыре кастомные функции** фреймворка
(`PowerFx/Functions/`): `UserMessage(...)`, `AgentMessage(...)`, `MessageText(...)`
и базовая `MessageFunction`. Применение:

```yaml
      input:
        messages: =UserMessage(Local.ServiceParameters.IssueDescription)
```

```yaml
        - condition: =!IsBlank(Find("CONGRATULATIONS", Upper(MessageText(Local.TeacherResponse))))
```

### Как передаётся вход и читается результат агента

Вход в C#-варианте — последнее сообщение пользователя:

```yaml
    - kind: SetVariable
      id: set_count_increment
      variable: Local.InputMessage
      value: =System.LastMessage
```

(`System.LastMessage` — объект сообщения, `System.LastMessage.Text` — его текст.)

Результат агента читается через `output`:

```yaml
actions:
  - kind: InvokeAzureAgent
    id: call_assistant
    agent:
      name: MyAgent
    output:
      responseObject: Local.AgentResult

  # Access agent response
  - kind: SendActivity
    activity:
      text: =Local.AgentResult.text
```

Различие важное:
- `output.responseObject` — структурированный объект (у агента со `StructuredInputs`/schema
  доступны поля: `Local.ServiceParameters.IsResolved`, `Local.LocationResponse.is_location_defined`);
- `output.messages` — сообщения разговора, к тексту добираются через `MessageText(...)`;
- `output.autoSend: true` — ответ сразу уходит пользователю.

---

## 4. Как ссылаются на агента

**По имени**, через `agent.name`:

```yaml
      agent:
        name: SelfServiceAgent
```

Имя может быть выражением — так делается динамическая маршрутизация в DeepResearch:

```yaml
            - kind: InvokeAzureAgent
              id: question_orsBf06
              displayName: Progress Ledger Prompt
              conversationId: =Local.TaskConversationId
              agent:
                name: =First(Local.NextSpeaker).name
```

Ссылок на агента по `id` в YAML **НЕ НАЙДЕНО** (в C#-контракте провайдера параметр называется
`agentId`, но из YAML передаётся именно `agent.name`).

### Нужен ли Foundry / Azure?

Формально — **нет**, практически — почти да.

Точка расширения: `DeclarativeWorkflowOptions` требует абстрактный
`ResponseAgentProvider` (`dotnet/src/Microsoft.Agents.AI.Workflows.Declarative/ResponseAgentProvider.cs`):

```csharp
public sealed class DeclarativeWorkflowOptions(ResponseAgentProvider agentProvider)
{
    public ResponseAgentProvider AgentProvider { get; } = Throw.IfNull(agentProvider);
    public IHttpRequestHandler? HttpRequestHandler { get; init; }
    public IConfiguration? Configuration { get; init; }
    public string? ConversationId { get; init; }
    public int? MaximumCallDepth { get; init; }
    ...
}
```

Абстрактные методы, которые обязана реализовать своя реализация:
`CreateConversationAsync`, `CreateMessageAsync`, `GetMessageAsync`, `GetMessagesAsync`,
`InvokeAgentAsync(agentId, agentVersion, conversationId, messages, inputArguments, ct)`.

`AzureAgentProvider` (пакет `...Declarative.Foundry`) — лишь одна реализация; в тестах
репозитория есть свои: `IntegrationTests/Agents/AgentProvider.cs` и
`FunctionToolAgentProvider.cs`. То есть локальный провайдер написать можно.

**Но есть жёсткое ограничение**, дословно из XML-док `ResponseAgentProvider`:

> The shape of this provider contract is very much opinionated around patterns that exist in the Open AI Responses API.
> In addition to direct usage of the Responses API, Foundry V2 agents are supported as they are fundamentally based on
> the Open AI Responses API. Using other `AIAgent` or `ChatClientAgent` patterns that are not
> based on the Response API is currently not supported.

То есть провайдер обязан уметь семантику **OpenAI Responses API** (серверные разговоры
с `conversationId`, версии агентов). Обычный `ChatClientAgent` (в том числе Ollama и любой
`IChatClient`) официально не поддержан. Плюс контракт требует серверного хранения истории:
`CreateConversationAsync` / `GetMessagesAsync` придётся эмулировать самостоятельно.

Все официальные примеры требуют Foundry
(`dotnet/samples/03-workflows/Declarative/README.md`): настройки
`FOUNDRY_PROJECT_ENDPOINT`, `FOUNDRY_MODEL`, `AZURE_AI_BING_CONNECTION_ID`, авторизация `az login`,
агенты предварительно создаются через `aiProjectClient.CreateAgentAsync(...)`.

### Загрузка YAML в C#

Из `declarative-agents/workflow-samples/README.md`:

> A _Declarative Workflow_ is defined as a single YAML file and may be executed locally
> no different from any regular `Workflow` that is defined by code.

```csharp
Workflow workflow = DeclarativeWorkflowBuilder.Build("Marketing.yaml", options);
```

Сигнатуры (`DeclarativeWorkflowBuilder.cs`):

```csharp
public static Workflow Build<TInput>(
    string workflowFile,
    DeclarativeWorkflowOptions options,
    Func<TInput, ChatMessage>? inputTransform = null)
    where TInput : notnull

public static Workflow Build<TInput>(
    TextReader yamlReader,
    DeclarativeWorkflowOptions options,
    Func<TInput, ChatMessage>? inputTransform = null)
    where TInput : notnull
```

Корневой executor принимает `TInput`, `ChatMessage`, `IEnumerable<ChatMessage>`, `string`
и `TurnToken`.

---

## 5. Concurrent / parallel и fan-in

**НЕ ПОДДЕРЖИВАЕТСЯ.** Это самый однозначный отрицательный результат исследования,
подтверждённый тремя независимыми проверками:

1. В таблице «Actions Quick Reference» нет ни одного action категории parallel/concurrent.
   Категории исчерпываются: Variable, Control Flow, Output, Agent, Tool, HTTP,
   Human-in-the-Loop, Workflow Control, Conversation.
2. grep по всем 12 официальным `.yaml` по шаблону
   `parallel|concurrent|fanout|fan_in|fanin|aggregat|branches:` — **ноль совпадений**.
3. grep по `WorkflowActionVisitor.cs` (полный список поддерживаемых и явно неподдерживаемых
   типов) по тому же шаблону — ноль совпадений; среди `ObjectModel/*Executor.cs` нет ни
   `ParallelExecutor`, ни чего-либо подобного. Такого типа просто нет в объектной модели.

Документация прямо утверждает последовательность выполнения:

> Actions are the building blocks of declarative workflows. Each action performs a specific
> operation, and **actions are executed sequentially in the order they appear in the YAML file**.

Раздела про fan-in/агрегацию в документации **НЕ НАЙДЕНО**.

Единственная «параллельность» в стеке — `ResponseAgentProvider.AllowConcurrentInvocation`
(параллельный вызов **функций-инструментов внутри одного** агентского вызова, C#-настройка,
не YAML) и `AllowMultipleToolCalls`. К fan-out по веткам workflow это отношения не имеет.

Обходной путь для «веерного» сбора мнений в YAML — последовательные `InvokeAzureAgent`
в разные `conversationId` (через `CreateConversation`) с последующей ручной сборкой
результатов в `Local.*` и передачей их агенту-агрегатору. Это последовательное выполнение,
а не параллельное — выигрыша по времени нет.

---

## 6. Известные ограничения

Сводного раздела «Limitations» в документации **НЕ НАЙДЕНО**. Ниже — ограничения, выведенные
из исходников и сопоставления документации с реальными примерами.

**Нельзя выразить в YAML:**

1. **Параллельное выполнение / fan-out / fan-in / агрегацию.** См. раздел 5. Архитектурное
   ограничение: модель линейно-императивная (`AdaptiveDialog` из Copilot Studio), а не граф.
2. **Произвольный C#-код.** Единственный вход в код — `InvokeFunctionTool` с
   `functionName`, ссылающимся на функцию, заранее зарегистрированную в хосте
   (`AIFunctionFactory.Create(...)` в `Functions` провайдера). Свой executor или
   inline-выражение с побочными эффектами объявить нельзя.
3. **MagenticOne как встроенную оркестрацию.** Готового `kind: Magentic`/`kind: GroupChat`
   в схеме нет. Но — важный нюанс — **сам паттерн выразим вручную**:
   `declarative-agents/workflow-samples/DeepResearch.yaml` (381 строка) реализует
   Magentic (Research/Planner/Manager/Summary + WeatherAgent/CoderAgent/KnowledgeAgent)
   на `SetVariable` + `ConditionGroup` + `GotoAction` + Power Fx `Search`/`First`/`CountRows`
   по таблице агентов. Стоимость — ручной цикл менеджера, ручные счётчики
   `StallCount`/`RestartCount` и `maxTurns: 500` на верхнем уровне.
4. **`BeginDialog` / вложенные и переиспользуемые под-workflow** — `BeginDialog`,
   `RepeatDialog`, `ReplaceDialog`, `InvokeFlowAction`, `InvokeSkillAction` все в списке
   `NotSupported`. Композиции workflow из workflow нет; переиспользование — только
   копипастой YAML.
5. **`while`-цикл как конструкцию.** Есть только `Foreach` по коллекции; условные циклы
   делаются через `GotoAction` (метка = `id` действия) либо через `input.externalLoop.when`
   у `InvokeAzureAgent`.
6. **Connector/Power Platform-действия и knowledge search** — весь блок
   `InvokeConnectorAction`, `InvokeCustomModelAction`, `InvokeAIBuilderModelAction`,
   `SearchKnowledgeSources`, `CreateSearchQuery`, `SearchAndSummarizeContent`,
   `SearchAndSummarizeWithCustomModel`, `RecognizeIntent`, `AdaptiveCardPrompt`,
   `OAuthInput`, `CSATQuestion`, `TransferConversation` — распознаётся парсером,
   но выбрасывает `NotSupported`.
7. **`InvokeAzureResponse`** — тоже `NotSupported`, несмотря на созвучие с Responses API.
8. **Обработка ошибок / try-catch / retry.** Отдельных конструкций нет. Документация
   предлагает только ручную проверку результата:

```yaml
actions:
  - kind: SetVariable
    variable: Local.hasError
    value: false

  - kind: InvokeAzureAgent
    id: call_agent
    agent:
      name: ProcessingAgent
    output:
      responseObject: Local.AgentResult

  - kind: If
    condition: =IsBlank(Local.AgentResult)
    then:
      - kind: SetVariable
        variable: Local.hasError
        value: true
      - kind: SendActivity
        activity:
          text: "An error occurred during processing."
    else:
      - kind: SendActivity
        activity:
          text: =Local.AgentResult.message
```

**Ограничения окружения, а не языка:**

9. **Агенты — только на базе OpenAI Responses API** (см. раздел 4). `ChatClientAgent`,
   локальные модели и Ollama официально не поддержаны; чтобы их подключить, нужно
   писать свой `ResponseAgentProvider` и эмулировать серверные разговоры.
10. **`InvokeMcpTool` и `HttpRequestAction`** падают на этапе Build, если в
    `DeclarativeWorkflowOptions` не заданы `McpToolHandler` / `HttpRequestHandler`.
11. **Документация местами расходится с реализацией** — `If` vs `ConditionGroup`,
    `activity.text` vs скалярный `activity`, `question.text`/`variable` vs
    `property`/`prompt.kind`/`entity`, `Workflow.Inputs.*` vs `System.LastMessage`.
    Ориентироваться следует на официальные `.yaml`-примеры, а не на текст статьи.
12. **Схема регистронезависима по `kind`** (`UnitTests/Workflows/CaseInsensitive.yaml`),
    неизвестный `kind` — ошибка (`BadKind.yaml`), пустой документ — ошибка (`BadEmpty.yaml`).

---

## Приложение: полный перечень официальных YAML-примеров

`declarative-agents/workflow-samples/` — `CustomerSupport.yaml` (164 стр.),
`DeepResearch.yaml` (381), `Marketing.yaml` (30), `MathChat.yaml` (58).

`dotnet/samples/03-workflows/Declarative/` — `AotCheckpointing.yaml`, `ConfirmInput.yaml`,
`FunctionTools.yaml`, `InputArguments.yaml`, `InvokeFoundryToolboxMcp.yaml`,
`InvokeFunctionTool.yaml`, `InvokeHttpRequest.yaml`, `InvokeMcpTool.yaml`, `ToolApproval.yaml`.

Тестовые YAML (полезны как микро-спецификация отдельных действий):
`dotnet/tests/Microsoft.Agents.AI.Workflows.Declarative.UnitTests/Workflows/` —
`AddConversationMessage.yaml`, `ClearAllVariables.yaml`, `Condition.yaml`,
`ConditionElse.yaml`, `ConditionFallThrough.yaml`, `CopyConversationMessages.yaml`,
`CreateConversation.yaml`, `CancelWorkflow.yaml`, `CaseInsensitive.yaml`,
`BadEmpty.yaml`, `BadId.yaml`, `BadKind.yaml`, и др.
