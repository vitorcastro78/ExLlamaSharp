using ExLlamaSharp.Chat;

namespace ExLlamaSharp.Engine.Worker;

internal static class WorkerSubmitPayload
{
    public static object FromRequest(CompletionRequest request)
    {
        var stops = BuildStopList(request);
        object? messages = null;
        if (request.Messages is { Count: > 0 })
        {
            messages = request.Messages.Select(m => new
            {
                role = RoleWire(m.Role),
                content = ContentWire(m),
                tool_call_id = m.ToolCallId,
                name = m.Name,
            }).ToList();
        }

        return new
        {
            cmd = "submit",
            messages,
            prompt = request.Prompt,
            max_new_tokens = request.MaxNewTokens,
            temperature = request.Temperature,
            top_p = request.TopP,
            top_k = request.TopK,
            min_p = request.MinP,
            presence_penalty = request.PresencePenalty,
            frequency_penalty = request.FrequencyPenalty,
            seed = request.Seed,
            logit_bias = request.LogitBias,
            logprobs = request.Logprobs,
            top_logprobs = request.TopLogprobs,
            json_schema = request.JsonSchema,
            tools = request.ToolsJson,
            tool_choice = request.ToolChoice,
            loras = request.LoraPaths,
            image_urls = request.ImageUrls,
            stop = stops,
        };
    }

    private static string RoleWire(ChatRole role) => role switch
    {
        ChatRole.System => "system",
        ChatRole.User => "user",
        ChatRole.Assistant => "assistant",
        ChatRole.Tool => "tool",
        _ => "user",
    };

    private static object ContentWire(ChatMessage m)
    {
        if (m.Parts is { Count: > 0 })
        {
            return m.Parts.Select(p => (object)new
            {
                type = p.Type,
                text = p.Text,
                image_url = p.ImageUrl is null ? null : new { url = p.ImageUrl },
            }).ToList();
        }

        return m.Content ?? "";
    }

    private static List<object> BuildStopList(CompletionRequest request)
    {
        var stops = new List<object>();
        if (request.StopTokenId >= 0)
        {
            stops.Add(request.StopTokenId);
        }

        foreach (var s in ChatTemplate.DefaultStopStrings)
        {
            stops.Add(s);
        }

        if (request.StopStrings is { Count: > 0 })
        {
            foreach (var s in request.StopStrings)
            {
                if (!string.IsNullOrEmpty(s))
                {
                    stops.Add(s);
                }
            }
        }

        return stops;
    }
}
