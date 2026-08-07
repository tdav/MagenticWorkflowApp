# OllamaSharp + Ollama Cloud (.NET 10) — исследование

Дата: 2026-08-06. Все факты проверены запросами к NuGet / GitHub / docs.ollama.com.
Реальных вызовов LLM с API-ключом не выполнялось (проверялось только наличие эндпоинтов —
неавторизованный `POST` возвращает `401`, что подтверждает существование маршрута).

---

## 1. Версия пакета и совместимость с net10.0

| Факт | Значение | Источник |
|---|---|---|
| Последняя версия | **5.4.30** (опубликована 2026-07-24) | `https://api.nuget.org/v3-flatcontainer/ollamasharp/index.json`, `https://api.nuget.org/v3/registration5-gz-semver2/ollamasharp/index.json` |
| TargetFrameworks | `netstandard2.0; netstandard2.1; net8.0; net9.0; **net10.0**` | `https://raw.githubusercontent.com/awaescher/OllamaSharp/main/src/OllamaSharp/OllamaSharp.csproj` |
| Зависимости для net10.0 | `Microsoft.Extensions.AI` **10.8.0**, `Microsoft.Extensions.AI.Abstractions` **10.8.0** | `https://api.nuget.org/v3-flatcontainer/ollamasharp/5.4.30/ollamasharp.nuspec` |
| Релиз-ноты | `https://github.com/awaescher/OllamaSharp/releases` | — |

**Вывод: с net10.0 совместим напрямую** — есть отдельный TFM `net10.0`, не через netstandard-фолбэк.

### ⚠️ Риск для нашего проекта

`src/AiAgetnsWorkflow.csproj` сейчас тянет `Microsoft.Extensions.AI.OpenAI` **10.7.0**.
OllamaSharp 5.4.30 требует `Microsoft.Extensions.AI[.Abstractions]` **10.8.0** — NuGet поднимет
общую зависимость до 10.8.0. Обычно это безболезненно (semver-minor), но авторы OllamaSharp
специально предупреждают о рассинхроне версий `Microsoft.Extensions.AI` и `.Abstractions`
(комментарий в их csproj, issue https://github.com/awaescher/OllamaSharp/issues/378) —
после добавления пакета стоит убедиться, что обе версии в графе одинаковые.

---

## 2. `OllamaApiClient` и `IChatClient`

Да, реализует. Объявление класса (`src/OllamaSharp/OllamaApiClient.cs:21`):

```csharp
public class OllamaApiClient : IOllamaApiClient, IChatClient, IEmbeddingGenerator<string, Embedding<float>>
```

Источник: `https://raw.githubusercontent.com/awaescher/OllamaSharp/main/src/OllamaSharp/OllamaApiClient.cs`

**Важно:** `IChatClient` реализован **явно** (`async Task<ChatResponse> IChatClient.GetResponseAsync(...)`,
строки 430/438/456). Значит вызывать методы можно только через переменную типа `IChatClient`
(или через каст), напрямую с `OllamaApiClient` они не видны.

### Точные сигнатуры конструкторов (проверено по коду, строки 63–104)

```csharp
public OllamaApiClient(string uriString, string defaultModel = "")
public OllamaApiClient(Uri uri, string defaultModel = "")
public OllamaApiClient(Configuration config)
public OllamaApiClient(HttpClient client, string defaultModel = "", JsonSerializerContext? jsonSerializerContext = null)
```

Ту же таблицу перечисляет официальная документация:
`https://github.com/awaescher/OllamaSharp/blob/main/docs/advanced-configuration.md`

Особенности:
- `OllamaApiClient(Uri)` внутри создаёт свой `new HttpClient { BaseAddress = config.Uri }`
  и **владеет** им (диспозит при `Dispose()`), строка 82–85.
- `OllamaApiClient(HttpClient)` **не** диспозит переданный клиент; требует
  `client.BaseAddress != null`, иначе `InvalidOperationException("HttpClient base address is not set!")` (строка 100).
- `SelectedModel` — публичное `public string SelectedModel { get; set; }` (строка 47).
  Задаётся либо параметром `defaultModel` конструктора, либо присваиванием после создания.
  Используется как fallback, если в запросе модель не указана (строки 179/188/198).
- `Uri` — read-only проекция `_client.BaseAddress` (строка 44).

---

## 3. Как передать API-ключ Ollama Cloud

### Что требует сам Ollama Cloud

```
Authorization: Bearer $OLLAMA_API_KEY
```

> «For direct access to ollama.com's API served at `https://ollama.com/api`, authentication via API keys is required.»
> Источник: https://docs.ollama.com/api/authentication.md

Ключ создаётся на https://ollama.com/settings/keys. Пример из документации (`https://docs.ollama.com/cloud.md`):

```
curl https://ollama.com/api/chat \
  -H "Authorization: Bearer $OLLAMA_API_KEY" \
  -d '{"model":"gpt-oss:120b", "messages":[...], "stream": false}'
```

### Что даёт OllamaSharp

**Отдельного свойства `ApiKey` / параметра конструктора — НЕ НАЙДЕНО.** Есть два рабочих способа:

**Способ A (рекомендуемый, без своего `HttpClient`) — `DefaultRequestHeaders`.**
`OllamaApiClient` имеет собственный словарь заголовков (не путать с `HttpClient.DefaultRequestHeaders`):

```csharp
// OllamaApiClient.cs:26
public Dictionary<string, string> DefaultRequestHeaders { get; } = [];
```

Он применяется к **каждому** исходящему запросу в центральном `SendToOllamaAsync`
(`OllamaApiClient.cs:385` → `requestMessage.ApplyCustomHeaders(DefaultRequestHeaders, ollamaRequest)`),
реализация — `src/OllamaSharp/HttpRequestMessageExtensions.cs` (`Remove` + `Add`, т.е. add-or-update).
Официально задокументировано:

```csharp
ollama.DefaultRequestHeaders["Authorization"] = "Bearer sk-...";
```
Источник: `https://github.com/awaescher/OllamaSharp/blob/main/docs/advanced-configuration.md` → «Custom HTTP headers».

**Способ B (из README) — свой `HttpClient`:**

```csharp
var client = new HttpClient();
client.BaseAddress = new Uri("http://localhost:11434");
client.DefaultRequestHeaders.Add(/* your api key here */);
var ollama = new OllamaApiClient(client);
```
Источник: README, раздел «Cloud models aka Ollama Turbo» —
`https://github.com/awaescher/OllamaSharp/blob/main/README.md`
(в README пример намеренно оставлен с localhost — это шаблон, а не рабочий cloud-URL).

Также есть per-request заголовки: `OllamaRequest.CustomHeaders` (перекрывают default-заголовки).

---

## 4. Базовый URL

**Правильно: `https://ollama.com`** (корень хоста, без `/api`).

Обоснование:
- Ollama-документация: «For running cloud models on **ollama.com**, the same API is available with
  the following base URL: `https://ollama.com/api`» — то есть полный путь эндпоинта
  `https://ollama.com/api/chat`. Источник: https://docs.ollama.com/api/introduction.md
- OllamaSharp дописывает `api/...` сам. Константы (`src/OllamaSharp/Constants/Endpoints.cs`):
  `Chat = "api/chat"`, `Generate = "api/generate"`, `Embed = "api/embed"`, `ListLocalModels = "api/tags"` и т.д.
  Запрос строится как относительный: `new HttpRequestMessage(HttpMethod.Post, Endpoints.Chat)`
  (`OllamaApiClient.cs:200`), а `HttpClient` резолвит его относительно `BaseAddress` по RFC 3986.

Проверка резолва (совпадает с поведением `System.Uri`):

| `BaseAddress` | + `api/chat` | Итог |
|---|---|---|
| `https://ollama.com` | ✅ | `https://ollama.com/api/chat` |
| `https://ollama.com/` | ✅ | `https://ollama.com/api/chat` |
| `https://ollama.com/api` | ⚠️ случайно ок | `https://ollama.com/api/chat` (последний сегмент заменяется) |
| `https://ollama.com/api/` | ❌ | `https://ollama.com/api/api/chat` |

**Вывод: указывать `new Uri("https://ollama.com")`.** Вариант `https://ollama.com/api/` со слэшем ломается.

Проверка существования эндпоинтов (без ключа, только код ответа):
- `POST https://ollama.com/api/chat` → `401 {"error":"Unauthorized"}`
- `POST https://ollama.com/v1/chat/completions` → `401 {"error":{"message":"Unauthorized",...}}` (OpenAI-совместимый слой тоже есть)
- `GET  https://ollama.com/api/tags` → `200` (публичный список cloud-моделей, ключ не нужен)

---

## 5. Модель `glm-5.2:cloud` — существует ли

**Да, существует.**

- Страница модели: https://ollama.com/library/glm-5.2 → HTTP 200, capabilities: **`tools`, `thinking`**.
- Тег `glm-5.2:cloud` присутствует на https://ollama.com/library/glm-5.2/tags (единственный тег модели).
- В прямом cloud-API модель называется **`glm-5.2` без суффикса** — так она отдаётся в
  `GET https://ollama.com/api/tags`.

### ⚠️ Разница в именовании (важно, легко ошибиться)

| Сценарий | Имя модели | Подтверждение |
|---|---|---|
| Локальная Ollama проксирует в облако (`ollama run`, `http://localhost:11434`) | `glm-5.2:cloud`, `gpt-oss:120b-cloud` | https://docs.ollama.com/cloud.md |
| Прямой вызов `https://ollama.com/api/chat` с Bearer-ключом | `glm-5.2`, `gpt-oss:120b` (**без** `:cloud`) | примеры в https://docs.ollama.com/cloud.md; выдача `https://ollama.com/api/tags` |

Так как мы идём напрямую на `https://ollama.com`, в конфиге workflow надо писать **`glm-5.2`**, не `glm-5.2:cloud`.

### Полный каталог cloud-моделей (на 2026-08-06)

Источники: `https://ollama.com/search?c=cloud`, `GET https://ollama.com/api/tags`,
capabilities — со страниц `https://ollama.com/library/<model>`.

| Имя для прямого cloud-API | Тег на сайте | tools | thinking | vision |
|---|---|:---:|:---:|:---:|
| `deepseek-v4-pro` | `deepseek-v4-pro:cloud` | ✅ | ✅ | — |
| `deepseek-v4-flash:0731` / `:preview` | `deepseek-v4-flash:*-cloud` | ✅ | ✅ | — |
| `gemma4:31b` | `gemma4:31b-cloud` | ✅ | ✅ | ✅ |
| `glm-5.1` | `glm-5.1:cloud` | ✅ | ✅ | — |
| **`glm-5.2`** | **`glm-5.2:cloud`** | ✅ | ✅ | — |
| `gpt-oss:120b`, `gpt-oss:20b` | `gpt-oss:120b-cloud`, `gpt-oss:20b-cloud` | ✅ | ✅ | — |
| `kimi-k2.6` | `kimi-k2.6:cloud` | ✅ | ✅ | ✅ |
| `kimi-k2.7-code` | `kimi-k2.7-code:cloud` | ✅ | ✅ | ✅ |
| `kimi-k3` | `kimi-k3:cloud` | ✅ | ✅ | ✅ |
| `minimax-m2.7` | `minimax-m2.7:cloud` | ✅ | ✅ | — |
| `minimax-m3` | `minimax-m3:cloud` | ✅ | ✅ | ✅ |
| `mistral-large-3:675b` | `mistral-large-3:675b-cloud` | ✅ | — | ✅ |
| `nemotron-3-nano:30b` | `nemotron-3-nano:30b-cloud` | ✅ | ✅ | — |
| `nemotron-3-super` | `nemotron-3-super:cloud` | ✅ | ✅ | — |
| `nemotron-3-ultra` | `nemotron-3-ultra:cloud` | ✅ | ✅ | — |
| `qwen3.5:397b` | `qwen3.5:397b-cloud` | ✅ | ✅ | ✅ |

**Все 16 cloud-моделей заявляют capability `tools`.** Отдельной capability «structured output»
Ollama не публикует — **НЕ НАЙДЕНО**; structured JSON в Ollama реализуется полем `format`
(строка `"json"` или JSON Schema) на уровне API, а не как свойство модели
(https://docs.ollama.com/api/chat.md).

Кандидаты для magentic-менеджера (нужен надёжный JSON + tools): `glm-5.2`, `kimi-k3`,
`qwen3.5:397b`, `gpt-oss:120b`, `deepseek-v4-pro`, `minimax-m3`.
Самый дешёвый/лёгкий для смоук-тестов: `nemotron-3-nano:30b` или `gpt-oss:20b`.

### Снятые с обслуживания модели (чтобы не вписать в конфиг мёртвое имя)

15.07.2026 ретайрнуты в т.ч. `glm-4.7`, `glm-5`, `qwen3-coder:480b`, `deepseek-v3.1:671b`, `gemma3:*`;
16.06.2026 — `kimi-k2:1t`, `glm-4.6`, `minimax-m2`, `qwen3-vl:235b`.
Источник: https://docs.ollama.com/cloud.md → «Retirements».

---

## 6. Function/tool calling через `IChatClient`

**Поддерживается.** `ChatOptions.Tools` мапится в нативный формат Ollama в
`src/OllamaSharp/MicrosoftAi/AbstractionMapper.cs`:

- строка 68: `var mappedTools = ToOllamaSharpTools(options?.Tools);`
- строки 172–199: `AITool` → `AIFunctionDeclaration` → JSON-описание функции
  (через `AIJsonSchemaTransformCache`, строка 17)
- строки 235/282: `FunctionCallContent` → `Message.ToolCall` (наш ответ модели)
- строка 396: обратный маппинг `tool_calls` → `FunctionCallContent`
- строки 401–402: `message.thinking` → `TextReasoningContent` (reasoning не смешивается с контентом —
  важно для thinking-моделей, чтобы JSON-ответ менеджера не портился)

Structured output: строка 65 — `if (options?.ResponseFormat is ChatResponseFormatJson jsonFormat)` →
поле `format` запроса Ollama. То есть `ChatOptions.ResponseFormat = ChatResponseFormat.Json`
(и вариант с JSON Schema) работает из коробки.

Документация по инструментам: https://github.com/awaescher/OllamaSharp/blob/main/docs/tool-support.md
(упрощённое определение инструментов через source generators начиная с версии 5.1.1).

### Известная проблема (статус: закрыта, не воспроизвелась)

- Issue #365 «Error 500 on calling cloud models with at least one tool provided»
  (https://github.com/awaescher/OllamaSharp/issues/365) — репортер получал HTTP 500 на
  `qwen3-vl:235b-cloud` при наличии хотя бы одного tool. Мейнтейнер не воспроизвёл на
  `minimax-m2:cloud`. Issue закрыт 24.07.2026.
- PR #367 «Fix HTTP 500 on cloud models when tools are provided» (гипотеза: облако требует
  `stream=false` при tools) — **не смержен** (`merged=false`), мейнтейнер отверг гипотезу,
  сославшись на https://ollama.com/blog/streaming-tool (streaming + tools поддерживается).

Практический вывод: tool calling с cloud-моделями работает, но при непонятном `500` первым делом
стоит проверить гипотезу «tools + stream» — переключиться на нестриминговый
`GetResponseAsync` вместо `GetStreamingResponseAsync`.

---

## 7. Готовый снипет инициализации

```csharp
using System.Net.Http.Headers;
using Microsoft.Extensions.AI;
using OllamaSharp;

// --- Вариант A: минимальный, ключ через DefaultRequestHeaders самого OllamaApiClient ---
// Базовый URL — КОРЕНЬ хоста, без "/api": OllamaSharp сам дописывает "api/chat".
var ollama = new OllamaApiClient(new Uri("https://ollama.com"), defaultModel: "glm-5.2");
ollama.DefaultRequestHeaders["Authorization"] = $"Bearer {apiKey}";

// IChatClient реализован ЯВНО -> нужен каст / переменная интерфейсного типа
IChatClient chatClient = ollama;

// --- Вариант B: свой HttpClient (для IHttpClientFactory; в проекте уже есть Microsoft.Extensions.Http) ---
var http = httpClientFactory.CreateClient("ollama-cloud");
http.BaseAddress = new Uri("https://ollama.com");
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
http.Timeout = TimeSpan.FromMinutes(5);          // облачные reasoning-модели отвечают долго
IChatClient chatClient2 = new OllamaApiClient(http, defaultModel: "glm-5.2");
// NB: этот HttpClient OllamaSharp НЕ диспозит — владение остаётся за фабрикой.

// --- Автовызов функций + structured JSON ---
IChatClient withTools = chatClient
    .AsBuilder()
    .UseFunctionInvocation()
    .Build();

var response = await withTools.GetResponseAsync(
    "What is the weather in Moscow?",
    new ChatOptions
    {
        Tools = [AIFunctionFactory.Create(GetWeather)],
        ResponseFormat = ChatResponseFormat.Json,
        Temperature = 0.2f,
    }).ConfigureAwait(false);

// --- Мост в Semantic Kernel (для magentic-менеджера) ---
// Microsoft.SemanticKernel.ChatCompletion.ChatClientExtensions.AsChatCompletionService(IChatClient, IServiceProvider)
// проверено в Microsoft.SemanticKernel.Abstractions 1.75.0 и 1.78.0 (XML-док локального NuGet-кеша)
using Microsoft.SemanticKernel.ChatCompletion;

builder.Services.AddSingleton<IChatCompletionService>(
    sp => chatClient.AsChatCompletionService(sp));
```

Ключ — только через User Secrets / переменную окружения (`OLLAMA_API_KEY` — конвенция Ollama),
никогда не в `appsettings.json`.

---

## 8. Альтернатива без нового пакета (для сравнения)

Проект уже ходит в Ollama через **OpenAI-совместимый** слой:
`src/Services/ChatClientProvider.cs:130` — `CreateOllamaClient()` строит `OpenAIClient`
с кастомным endpoint. Ollama Cloud тоже отдаёт OpenAI-совместимый API:
`POST https://ollama.com/v1/chat/completions` (проверено — `401` без ключа, т.е. маршрут есть),
документация: https://docs.ollama.com/api/openai-compatibility.md

То есть облако можно подключить **нулевым диффом по зависимостям**: указать
`Ollama:Endpoint = https://ollama.com/v1` и передать ключ как `OpenAI ApiKey`.
Что при этом теряется по сравнению с OllamaSharp:
- нативное поле `think` (сейчас проксируется самописной `OllamaThinkPolicy`, `ChatClientProvider.cs:146`),
  маппинг `thinking` → `TextReasoningContent`;
- нативный `format` с JSON Schema (в OpenAI-слое это `response_format`);
- управление моделями (`api/tags`, `api/ps`, `api/show`), usage-метрики Ollama.

Решение — за постановщиком задачи; фактура для сравнения выше.

---

## 9. Что НЕ НАЙДЕНО

- Свойство/параметр `ApiKey` в публичном API OllamaSharp — отсутствует, только заголовки.
- Автоматическое чтение переменной `OLLAMA_API_KEY` библиотекой OllamaSharp — не обнаружено
  (это делают только официальные Python/JS-клиенты и CLI).
- Явная capability «structured output / json schema» в каталоге моделей ollama.com —
  такой метки нет; есть только `tools`, `thinking`, `vision`, `embedding`, `completion`, `insert`.
- Лимиты, квоты и тарификация Ollama Cloud — в рамках задачи не исследовались
  (см. https://ollama.com/pricing).
- Официальные заявления о том, что конкретно `glm-5.2` корректно отдаёт JSON Schema —
  не проверялось (требует реального вызова с ключом, что запрещено условиями задачи).
