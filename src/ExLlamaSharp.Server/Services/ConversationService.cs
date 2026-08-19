using ExLlamaSharp.Server.Data;
using ExLlamaSharp.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ExLlamaSharp.Server.Services;

public sealed class ConversationService
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ConversationService(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<Conversation> GetOrCreateAsync(
        Guid? conversationId,
        string tenantId,
        Guid? userId,
        Guid? modelId,
        string? title,
        CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (conversationId is Guid id)
        {
            var existing = await db.Conversations.FirstOrDefaultAsync(
                    c => c.Id == id && c.TenantId == tenantId,
                    ct)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                existing.UpdatedAt = DateTime.UtcNow;
                if (modelId is Guid mid)
                {
                    existing.ModelId = mid;
                }

                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                return existing;
            }
        }

        var conv = new Conversation
        {
            Title = string.IsNullOrWhiteSpace(title) ? "New chat" : title.Trim(),
            TenantId = string.IsNullOrWhiteSpace(tenantId) ? "default" : tenantId,
            UserId = userId,
            ModelId = modelId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Conversations.Add(conv);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return conv;
    }

    public async Task AppendAsync(
        Guid conversationId,
        string role,
        string content,
        int? promptTokens = null,
        int? completionTokens = null,
        CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ConversationMessages.Add(new ConversationMessage
        {
            ConversationId = conversationId,
            Role = role,
            Content = content,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            CreatedAt = DateTime.UtcNow,
        });
        var conv = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct).ConfigureAwait(false);
        if (conv is not null)
        {
            conv.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Conversation>> ListAsync(string tenantId, int take = 50, CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Conversations.AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .OrderByDescending(c => c.UpdatedAt)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<Conversation?> GetWithMessagesAsync(Guid id, string tenantId, CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Conversations.AsNoTracking()
            .Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == tenantId, ct)
            .ConfigureAwait(false);
    }
}
