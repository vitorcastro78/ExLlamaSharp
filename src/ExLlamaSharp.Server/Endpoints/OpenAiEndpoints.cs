using System.Text.Json;
using ExLlamaSharp.Chat;
using ExLlamaSharp.Engine;
using ExLlamaSharp.Server.Auth;
using ExLlamaSharp.Server.Data;
using ExLlamaSharp.Server.Data.Entities;
using ExLlamaSharp.Server.Models;
using ExLlamaSharp.Server.OpenAi;
using ExLlamaSharp.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace ExLlamaSharp.Server.Endpoints;

public static class OpenAiEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = OpenAiSseWriter.JsonOptions;

    public static IEndpointRouteBuilder MapOpenAiEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1");

        v1.MapPost("/chat/completions", ChatCompletionsAsync);
        v1.MapPost("/completions", CompletionsAsync);
        v1.MapGet("/models", ListModelsAsync);
        v1.MapGet("/models/{id}", GetModelAsync);
        v1.MapPost("/embeddings", EmbeddingsAsync);
        v1.MapPost("/tokenize", TokenizeAsync);
        v1.MapPost("/detokenize", DetokenizeAsync);
        v1.MapGet("/metrics", MetricsJsonAsync);

        // Catch-all for unimplemented OpenAI routes -> 501 shaped error
        v1.Map("{**path}", (HttpContext ctx) =>
        {
            ctx.Response.StatusCode = StatusCodes.Status501NotImplemented;
            return Results.Json(
                ErrorResponse.Create(
                    $"OpenAI endpoint not implemented: {ctx.Request.Method} {ctx.Request.Path}",
                    "not_implemented_error",
                    "not_implemented"),
                statusCode: StatusCodes.Status501NotImplemented);
        });

        return app;
    }

    private static async Task<IResult> ChatCompletionsAsync(
        ChatCompletionRequest request,
        HttpContext http,
        EngineHostService engineHost,
        SettingsService settingsService,
        ContentModerationService moderation,
        AuditService audit,
        RateLimiter rateLimiter,
        AppDbContext db,
        AbTestRouter abTests,
        LoraAdapterService loras,
        ConversationService conversations,
        WebhookService webhooks)
    {
        if (request.Messages is null || request.Messages.Count == 0)
        {
            return Results.Json(
                ErrorResponse.Create("messages is required", code: "invalid_messages"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!http.HasScope("chat") && !http.HasScope("completions"))
        {
            return Results.Json(
                ErrorResponse.Create("Scope 'chat' required.", "permission_error", "insufficient_scope"),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var resolved = await ResolveModelAsync(request.Model, engineHost, db, abTests, http, http.RequestAborted)
            .ConfigureAwait(false);
        var modelId = resolved.Name;

        var imageUrls = ExtractImageUrls(request.Messages);
        var settings = await settingsService.GetAsync(http.RequestAborted).ConfigureAwait(false);
        if (imageUrls.Count > 0 && settings.SpeculativeEnabled)
        {
            return Results.Json(
                ErrorResponse.Create(
                    "Speculative decoding cannot be combined with image_url.",
                    code: "unsupported_parameter"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.ResponseFormat?.Type is "json_schema"
            && request.ResponseFormat.JsonSchema is null)
        {
            return Results.Json(
                ErrorResponse.Create("response_format.json_schema is required when type is json_schema.", code: "invalid_response_format"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var messages = request.Messages.Select(m => new ChatMessage
        {
            Role = ParseRole(m.Role),
            Content = m.GetTextContent(),
            Name = m.Name,
            ToolCallId = m.ToolCallId,
            Parts = ExtractParts(m),
        }).ToList();

        var prompt = ChatTemplate.Format(messages, addGenerationPrompt: true);
        var mod = await moderation.EvaluateAsync(prompt, http.RequestAborted).ConfigureAwait(false);
        if (!mod.Allowed)
        {
            webhooks.FireAndForget("moderation.block", new { endpoint = "/v1/chat/completions", category = mod.Category });
            return Results.Json(
                ErrorResponse.Create(mod.Message ?? "Content blocked by moderation.", "content_filter", "content_filter"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var n = Math.Clamp(request.N ?? 1, 1, 8);
        var loraPaths = await loras.GetActivePathsAsync(http.GetTenantId(), http.RequestAborted).ConfigureAwait(false);
        var timeoutCts = await CreateTimeoutCtsAsync(settingsService, http.RequestAborted).ConfigureAwait(false);
        var engineRequest = new CompletionRequest
        {
            Prompt = prompt,
            Messages = messages,
            StopStrings = ReadStopStrings(request.Stop),
            MaxNewTokens = request.MaxTokens ?? 256,
            Temperature = request.Temperature ?? 0.7f,
            TopP = request.TopP ?? 0.9f,
            TopK = request.TopK ?? 40,
            MinP = request.MinP ?? 0,
            PresencePenalty = request.PresencePenalty ?? 0,
            FrequencyPenalty = request.FrequencyPenalty ?? 0,
            Seed = request.Seed,
            LogitBias = ParseLogitBias(request.LogitBias),
            Logprobs = request.Logprobs == true,
            TopLogprobs = request.TopLogprobs ?? 0,
            JsonSchema = SerializeJsonSchema(request.ResponseFormat),
            ToolsJson = request.Tools is { Count: > 0 } ? JsonSerializer.Serialize(request.Tools) : null,
            ToolChoice = request.ToolChoice?.ToString(),
            LoraPaths = loraPaths,
            ImageUrls = imageUrls,
            Priority = InvertPriority(http.GetPriority()),
            JobId = Guid.NewGuid(),
        };

        Guid? conversationId = null;
        try
        {
            var conv = await conversations.GetOrCreateAsync(
                    request.ConversationId,
                    http.GetTenantId(),
                    null,
                    engineHost.LoadedModelId,
                    messages.LastOrDefault(m => m.Role == ChatRole.User)?.Content,
                    http.RequestAborted)
                .ConfigureAwait(false);
            conversationId = conv.Id;
            await conversations.AppendAsync(conv.Id, "user", messages.LastOrDefault(m => m.Role == ChatRole.User)?.Content ?? prompt, ct: http.RequestAborted)
                .ConfigureAwait(false);
        }
        catch
        {
            // persistence is best-effort
        }

        var started = DateTime.UtcNow;
        try
        {
            EnsureEngineReady(engineHost);
        }
        catch (InvalidOperationException ex)
        {
            timeoutCts.Dispose();
            return OpenAiCompletionRunner.JsonError(ex.Message, "server_error", "engine_not_ready", StatusCodes.Status503ServiceUnavailable);
        }

        if (n > 1 && !request.Stream)
        {
            var tasks = Enumerable.Range(0, n).Select(_ => engineHost.Engine.SubmitAsync(engineRequest with { JobId = Guid.NewGuid() }, timeoutCts.Token));
            CompletionResult[] results;
            try
            {
                results = await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                timeoutCts.Dispose();
                return OpenAiCompletionRunner.JsonError(ex.Message, "server_error", "inference_failed", StatusCodes.Status502BadGateway);
            }

            timeoutCts.Dispose();
            var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var choices = new List<ChatCompletionChoice>();
            var promptTok = 0;
            var completionTok = 0;
            for (var i = 0; i < results.Length; i++)
            {
                var r = results[i];
                promptTok = Math.Max(promptTok, r.PromptTokens);
                completionTok += r.CompletionTokens;
                var outMod = await moderation.EvaluateAsync(r.Text, http.RequestAborted).ConfigureAwait(false);
                if (!outMod.Allowed)
                {
                    webhooks.FireAndForget("moderation.block", new { endpoint = "/v1/chat/completions", side = "output" });
                }

                var (content, toolCalls, finish) = ParseAssistantPayload(r.Text, request.Tools);
                if (!outMod.Allowed)
                {
                    content = null;
                    toolCalls = null;
                    finish = "content_filter";
                }

                choices.Add(new ChatCompletionChoice
                {
                    Index = i,
                    Message = new ChatCompletionResponseMessage { Role = "assistant", Content = content, ToolCalls = toolCalls },
                    FinishReason = r.Cancelled ? "cancelled" : finish,
                });
            }

            return Results.Json(new ChatCompletionResponse
            {
                Id = $"chatcmpl-{engineRequest.JobId:N}",
                Created = created,
                Model = modelId,
                Choices = choices,
                ConversationId = conversationId,
                Usage = new UsageInfo
                {
                    PromptTokens = promptTok,
                    CompletionTokens = completionTok,
                    TotalTokens = promptTok + completionTok,
                },
            }, JsonOptions);
        }

        return await OpenAiCompletionRunner.RunAsync(
            http,
            engineHost.Engine,
            new OpenAiRunContext
            {
                EngineRequest = engineRequest,
                Stream = request.Stream,
                ModelId = modelId,
                Endpoint = "/v1/chat/completions",
                CompletionId = $"chatcmpl-{engineRequest.JobId:N}",
                SseKind = OpenAiSseKind.Chat,
                AbTestId = resolved.AbTestId,
                ModelVariant = resolved.Variant,
                ConversationId = conversationId,
                Moderation = moderation,
                Webhooks = webhooks,
                HasTools = request.Tools is { Count: > 0 },
                Conversations = conversations,
                ToJson = (completed, created) =>
                {
                    var (content, toolCalls, finish) = ParseAssistantPayload(completed.Text, request.Tools);
                    return new ChatCompletionResponse
                    {
                        Id = $"chatcmpl-{completed.JobId:N}",
                        Created = created,
                        Model = modelId,
                        ConversationId = conversationId,
                        Choices =
                        [
                            new ChatCompletionChoice
                            {
                                Index = 0,
                                Message = new ChatCompletionResponseMessage
                                {
                                    Role = "assistant",
                                    Content = content,
                                    ToolCalls = toolCalls,
                                },
                                FinishReason = completed.Cancelled ? "cancelled" : finish,
                            },
                        ],
                        Usage = new UsageInfo
                        {
                            PromptTokens = completed.PromptTokens,
                            CompletionTokens = completed.CompletionTokens,
                            TotalTokens = completed.PromptTokens + completed.CompletionTokens,
                        },
                    };
                },
            },
            timeoutCts,
            started,
            rateLimiter,
            audit).ConfigureAwait(false);
    }

    private static async Task<IResult> CompletionsAsync(
        CompletionRequestDto request,
        HttpContext http,
        EngineHostService engineHost,
        SettingsService settingsService,
        ContentModerationService moderation,
        AuditService audit,
        RateLimiter rateLimiter,
        AppDbContext db,
        AbTestRouter abTests)
    {
        if (!http.HasScope("completions") && !http.HasScope("chat"))
        {
            return Results.Json(
                ErrorResponse.Create("Scope 'completions' required.", "permission_error", "insufficient_scope"),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var prompt = request.GetPromptText();
        if (string.IsNullOrWhiteSpace(prompt))
        {
            return Results.Json(
                ErrorResponse.Create("prompt is required", code: "invalid_prompt"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var mod = await moderation.EvaluateAsync(prompt, http.RequestAborted).ConfigureAwait(false);
        if (!mod.Allowed)
        {
            return Results.Json(
                ErrorResponse.Create(mod.Message ?? "Content blocked by moderation.", "content_filter", "content_filter"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        var resolved = await ResolveModelAsync(request.Model, engineHost, db, abTests, http, http.RequestAborted)
            .ConfigureAwait(false);
        var modelId = resolved.Name;

        var timeoutCts = await CreateTimeoutCtsAsync(settingsService, http.RequestAborted).ConfigureAwait(false);
        var engineRequest = new CompletionRequest
        {
            Prompt = prompt,
            MaxNewTokens = request.MaxTokens ?? 256,
            Temperature = request.Temperature ?? 0.7f,
            TopP = request.TopP ?? 0.9f,
            TopK = request.TopK ?? 40,
            MinP = request.MinP ?? 0,
            PresencePenalty = request.PresencePenalty ?? 0,
            FrequencyPenalty = request.FrequencyPenalty ?? 0,
            Seed = request.Seed,
            LogitBias = ParseLogitBias(request.LogitBias),
            Logprobs = request.Logprobs == true,
            TopLogprobs = request.TopLogprobs ?? 0,
            StopStrings = ReadStopStrings(request.Stop),
            Priority = InvertPriority(http.GetPriority()),
            JobId = Guid.NewGuid(),
        };

        var started = DateTime.UtcNow;
        try
        {
            EnsureEngineReady(engineHost);
        }
        catch (InvalidOperationException ex)
        {
            timeoutCts.Dispose();
            return OpenAiCompletionRunner.JsonError(ex.Message, "server_error", "engine_not_ready", StatusCodes.Status503ServiceUnavailable);
        }

        return await OpenAiCompletionRunner.RunAsync(
            http,
            engineHost.Engine,
            new OpenAiRunContext
            {
                EngineRequest = engineRequest,
                Stream = request.Stream,
                ModelId = modelId,
                Endpoint = "/v1/completions",
                CompletionId = $"cmpl-{engineRequest.JobId:N}",
                SseKind = OpenAiSseKind.Completion,
                AbTestId = resolved.AbTestId,
                ModelVariant = resolved.Variant,
                ToJson = (completed, created) => new CompletionResponse
                {
                    Id = $"cmpl-{completed.JobId:N}",
                    Created = created,
                    Model = modelId,
                    Choices =
                    [
                        new CompletionChoice
                        {
                            Index = 0,
                            Text = completed.Text,
                            FinishReason = completed.Cancelled ? "cancelled" : "stop",
                        },
                    ],
                    Usage = new UsageInfo
                    {
                        PromptTokens = completed.PromptTokens,
                        CompletionTokens = completed.CompletionTokens,
                        TotalTokens = completed.PromptTokens + completed.CompletionTokens,
                    },
                },
            },
            timeoutCts,
            started,
            rateLimiter,
            audit).ConfigureAwait(false);
    }

    private static async Task<IResult> ListModelsAsync(AppDbContext db, EngineHostService engineHost, CancellationToken ct)
    {
        var models = await db.Models.AsNoTracking().OrderBy(m => m.Alias ?? m.Path).ToListAsync(ct).ConfigureAwait(false);
        var data = new List<ModelObject>();

        foreach (var m in models)
        {
            data.Add(new ModelObject
            {
                Id = m.Alias ?? m.Id.ToString("N"),
                Created = new DateTimeOffset(m.CreatedAt, TimeSpan.Zero).ToUnixTimeSeconds(),
            });
        }

        if (data.Count == 0 && engineHost.IsLoaded)
        {
            data.Add(new ModelObject
            {
                Id = engineHost.LoadedModelId?.ToString("N") ?? "default",
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            });
        }

        return Results.Json(new ModelsListResponse { Data = data }, JsonOptions);
    }

    private static async Task<IResult> GetModelAsync(string id, AppDbContext db, CancellationToken ct)
    {
        ModelRecord? model = null;
        if (Guid.TryParse(id, out var guid))
        {
            model = await db.Models.AsNoTracking().FirstOrDefaultAsync(m => m.Id == guid, ct).ConfigureAwait(false);
        }

        model ??= await db.Models.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Alias == id, ct)
            .ConfigureAwait(false);

        if (model is null)
        {
            return Results.Json(
                ErrorResponse.Create($"Model '{id}' not found.", code: "model_not_found"),
                statusCode: StatusCodes.Status404NotFound);
        }

        return Results.Json(new ModelObject
        {
            Id = model.Alias ?? model.Id.ToString("N"),
            Created = new DateTimeOffset(model.CreatedAt, TimeSpan.Zero).ToUnixTimeSeconds(),
        }, JsonOptions);
    }

    private static async Task<IResult> EmbeddingsAsync(
        EmbeddingRequest request,
        HttpContext http,
        EmbeddingService embeddings,
        ContentModerationService moderation,
        EngineHostService engineHost,
        AppDbContext db,
        WebhookService webhooks)
    {
        if (!http.HasScope("embeddings") && !http.HasScope("admin"))
        {
            return Results.Json(
                ErrorResponse.Create("Scope 'embeddings' required.", "permission_error", "insufficient_scope"),
                statusCode: StatusCodes.Status403Forbidden);
        }

        var inputs = request.GetInputTexts();
        if (inputs.Count == 0)
        {
            return Results.Json(
                ErrorResponse.Create("input is required", code: "invalid_input"),
                statusCode: StatusCodes.Status400BadRequest);
        }

        foreach (var text in inputs)
        {
            var mod = await moderation.EvaluateAsync(text, http.RequestAborted).ConfigureAwait(false);
            if (!mod.Allowed)
            {
                webhooks.FireAndForget("moderation.block", new { endpoint = "/v1/embeddings", category = mod.Category });
                return Results.Json(
                    ErrorResponse.Create(mod.Message ?? "Content blocked by moderation.", "content_filter", "content_filter"),
                    statusCode: StatusCodes.Status400BadRequest);
            }
        }

        var vectors = await embeddings.EmbedBatchAsync(inputs, http.RequestAborted).ConfigureAwait(false);
        var modelId = await ResolveModelNameAsync(request.Model, engineHost, db, http.RequestAborted)
            .ConfigureAwait(false);

        var data = new List<EmbeddingData>(vectors.Count);
        for (var i = 0; i < vectors.Count; i++)
        {
            data.Add(new EmbeddingData { Index = i, Embedding = vectors[i] });
        }

        var promptTokens = inputs.Sum(t => Math.Max(1, t.Length / 4));
        return Results.Json(new EmbeddingResponse
        {
            Model = modelId,
            Data = data,
            Usage = new EmbeddingUsage
            {
                PromptTokens = promptTokens,
                TotalTokens = promptTokens,
            },
        }, JsonOptions);
    }

    private static Task<IResult> TokenizeAsync(
        TokenizeRequest request,
        EngineHostService engineHost)
    {
        if (string.IsNullOrEmpty(request.Prompt))
        {
            return Task.FromResult<IResult>(Results.Json(
                ErrorResponse.Create("prompt is required", code: "invalid_prompt"),
                statusCode: StatusCodes.Status400BadRequest));
        }

        try
        {
            var tokens = engineHost.Engine.Tokenize(request.Prompt);
            return Task.FromResult<IResult>(Results.Json(new TokenizeResponse
            {
                Tokens = tokens,
                Count = tokens.Length,
            }, JsonOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult<IResult>(Results.Json(
                ErrorResponse.Create(ex.Message, "server_error"),
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }
    }

    private static Task<IResult> DetokenizeAsync(
        DetokenizeRequest request,
        EngineHostService engineHost)
    {
        try
        {
            var text = engineHost.Engine.Detokenize(request.Tokens);
            return Task.FromResult<IResult>(Results.Json(new DetokenizeResponse { Text = text }, JsonOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult<IResult>(Results.Json(
                ErrorResponse.Create(ex.Message, "server_error"),
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }
    }

    private static Task<IResult> MetricsJsonAsync(EngineHostService engineHost)
    {
        try
        {
            var m = engineHost.Engine.GetMetrics();
            return Task.FromResult<IResult>(Results.Json(new MetricsJsonResponse
            {
                TotalPromptTokens = m.TotalPromptTokens,
                TotalGeneratedTokens = m.TotalGeneratedTokens,
                NumJobsWaiting = m.NumJobsWaiting,
                NumJobsRunning = m.NumJobsRunning,
                NumJobsSwapped = m.NumJobsSwapped,
                NumJobsFinished = m.NumJobsFinished,
                NumPagesUsed = m.NumPagesUsed,
                NumPagesFree = m.NumPagesFree,
                TokensPerSecond = m.TokensPerSecond,
                LastStepMs = m.LastStepMs,
                StepCount = m.StepCount,
                IsMock = m.IsMock,
            }, JsonOptions));
        }
        catch (Exception ex)
        {
            return Task.FromResult<IResult>(Results.Json(
                ErrorResponse.Create(ex.Message, "server_error"),
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }
    }

    private static void EnsureEngineReady(EngineHostService engineHost)
    {
        if (!engineHost.IsLoaded || !engineHost.IsRunning)
        {
            throw new InvalidOperationException("No model loaded. Use POST /api/v1/models/load first.");
        }
    }

    private sealed record ResolvedModel(string Name, Guid? AbTestId = null, string? Variant = null);

    private static async Task<string> ResolveModelNameAsync(
        string? requested,
        EngineHostService engineHost,
        AppDbContext db,
        CancellationToken ct) =>
        (await ResolveModelAsync(requested, engineHost, db, abTests: null, http: null, ct).ConfigureAwait(false)).Name;

    private static async Task<ResolvedModel> ResolveModelAsync(
        string? requested,
        EngineHostService engineHost,
        AppDbContext db,
        AbTestRouter? abTests,
        HttpContext? http,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(requested) && abTests is not null)
        {
            Guid? testId = Guid.TryParse(requested, out var parsed) ? parsed : null;
            AbTest? test = null;
            if (testId is Guid tid)
            {
                test = await db.AbTests.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tid && t.Active, ct)
                    .ConfigureAwait(false);
            }

            test ??= await db.AbTests.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Active && t.Name == requested, ct)
                .ConfigureAwait(false);
            if (test is not null)
            {
                var key = http?.GetKeyId()?.ToString("N") ?? requested;
                var route = abTests.Route(test, key);
                var model = await db.Models.AsNoTracking().FirstOrDefaultAsync(m => m.Id == route.ModelId, ct)
                    .ConfigureAwait(false);
                return new ResolvedModel(model?.Alias ?? route.ModelId.ToString("N"), route.AbTestId, route.Variant);
            }
        }

        if (!string.IsNullOrWhiteSpace(requested))
        {
            return new ResolvedModel(requested);
        }

        if (engineHost.LoadedModelId is Guid id)
        {
            var record = await db.Models.AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == id, ct)
                .ConfigureAwait(false);
            if (record?.Alias is not null)
            {
                return new ResolvedModel(record.Alias);
            }

            return new ResolvedModel(id.ToString("N"));
        }

        return new ResolvedModel("default");
    }

    private static Dictionary<int, float>? ParseLogitBias(Dictionary<string, float>? bias)
    {
        if (bias is null || bias.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<int, float>();
        foreach (var kv in bias)
        {
            if (int.TryParse(kv.Key, out var token))
            {
                map[token] = kv.Value;
            }
        }

        return map.Count == 0 ? null : map;
    }

    private static string? SerializeJsonSchema(ResponseFormat? format)
    {
        if (format?.JsonSchema is not JsonElement schema || schema.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return format?.Type is "json_object" ? """{"type":"object"}""" : null;
        }

        return schema.ValueKind == JsonValueKind.String
            ? schema.GetString()
            : schema.GetRawText();
    }

    private static List<string> ExtractImageUrls(IEnumerable<ChatCompletionMessage> messages)
    {
        var urls = new List<string>();
        foreach (var m in messages)
        {
            if (m.Content is not JsonElement content || content.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var el in content.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!el.TryGetProperty("type", out var type) || type.GetString() != "image_url")
                {
                    continue;
                }

                if (el.TryGetProperty("image_url", out var iu))
                {
                    if (iu.ValueKind == JsonValueKind.String)
                    {
                        urls.Add(iu.GetString() ?? "");
                    }
                    else if (iu.ValueKind == JsonValueKind.Object && iu.TryGetProperty("url", out var url))
                    {
                        urls.Add(url.GetString() ?? "");
                    }
                }
            }
        }

        return urls.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
    }

    private static List<ChatContentPart>? ExtractParts(ChatCompletionMessage m)
    {
        if (m.Content is not JsonElement content || content.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var parts = new List<ChatContentPart>();
        foreach (var el in content.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = el.TryGetProperty("type", out var t) ? t.GetString() ?? "text" : "text";
            string? text = null;
            string? image = null;
            if (el.TryGetProperty("text", out var te))
            {
                text = te.GetString();
            }

            if (el.TryGetProperty("image_url", out var iu))
            {
                image = iu.ValueKind == JsonValueKind.String
                    ? iu.GetString()
                    : iu.TryGetProperty("url", out var u) ? u.GetString() : null;
            }

            parts.Add(new ChatContentPart { Type = type, Text = text, ImageUrl = image });
        }

        return parts.Count == 0 ? null : parts;
    }

    private static (string? Content, List<ChatToolCall>? ToolCalls, string Finish) ParseAssistantPayload(
        string text,
        List<ChatTool>? tools)
    {
        if (tools is not { Count: > 0 } || string.IsNullOrWhiteSpace(text))
        {
            return (text, null, "stop");
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name))
            {
                return (text, null, "stop");
            }

            var args = root.TryGetProperty("arguments", out var a)
                ? a.ValueKind == JsonValueKind.String ? a.GetString() ?? "{}" : a.GetRawText()
                : "{}";
            return (null, [
                new ChatToolCall
                {
                    Id = "call_" + Guid.NewGuid().ToString("N")[..12],
                    Function = new ChatToolCallFunction { Name = name, Arguments = args },
                },
            ], "tool_calls");
        }
        catch (JsonException)
        {
            return (text, null, "stop");
        }
    }

    private static List<string> ReadStopStrings(JsonElement? stop)
    {
        var list = new List<string>();
        if (stop is not { } el)
        {
            return list;
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            var s = el.GetString();
            if (!string.IsNullOrEmpty(s))
            {
                list.Add(s);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var s = item.GetString();
                    if (!string.IsNullOrEmpty(s))
                    {
                        list.Add(s);
                    }
                }
            }
        }

        return list;
    }

    private static ChatRole ParseRole(string role) => role.ToLowerInvariant() switch
    {
        "system" => ChatRole.System,
        "assistant" => ChatRole.Assistant,
        "tool" => ChatRole.Tool,
        _ => ChatRole.User,
    };

    /// <summary>API key priority 1 (highest) -> engine priority: higher number = scheduled sooner.</summary>
    private static int InvertPriority(int apiKeyPriority) => Math.Clamp(11 - apiKeyPriority, 1, 10);

    private static async Task<CancellationTokenSource> CreateTimeoutCtsAsync(
        SettingsService settingsService,
        CancellationToken requestAborted)
    {
        var settings = await settingsService.GetAsync(requestAborted).ConfigureAwait(false);
        var seconds = Math.Clamp(settings.RequestTimeoutSeconds, 1, 3600);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));
        return cts;
    }
}
