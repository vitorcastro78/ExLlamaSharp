using ExLlamaSharp.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace ExLlamaSharp.Server.Services;

public sealed class TenantQuotaService
{
    private readonly IServiceScopeFactory _scopeFactory;

    public TenantQuotaService(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task EnsureCanCreateUserAsync(string tenantId, CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quota = await db.TenantQuotas.AsNoTracking().FirstOrDefaultAsync(q => q.TenantId == tenantId, ct)
            .ConfigureAwait(false);
        if (quota is null)
        {
            return;
        }

        var count = await db.Users.CountAsync(u => u.TenantId == tenantId, ct).ConfigureAwait(false);
        if (count >= quota.MaxUsers)
        {
            throw new InvalidOperationException($"Tenant '{tenantId}' has reached MaxUsers ({quota.MaxUsers}).");
        }
    }

    public async Task EnsureCanCreateKeyAsync(string tenantId, CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quota = await db.TenantQuotas.AsNoTracking().FirstOrDefaultAsync(q => q.TenantId == tenantId, ct)
            .ConfigureAwait(false);
        if (quota is null)
        {
            return;
        }

        var count = await db.ApiKeys.CountAsync(k => k.TenantId == tenantId && !k.Revoked, ct).ConfigureAwait(false);
        if (count >= quota.MaxKeys)
        {
            throw new InvalidOperationException($"Tenant '{tenantId}' has reached MaxKeys ({quota.MaxKeys}).");
        }
    }

    public async Task EnsureCanAddModelAsync(string tenantId, CancellationToken ct = default)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var quota = await db.TenantQuotas.AsNoTracking().FirstOrDefaultAsync(q => q.TenantId == tenantId, ct)
            .ConfigureAwait(false);
        if (quota is null)
        {
            return;
        }

        var count = await db.Models.CountAsync(m => m.TenantId == tenantId, ct).ConfigureAwait(false);
        if (count >= quota.MaxModels)
        {
            throw new InvalidOperationException($"Tenant '{tenantId}' has reached MaxModels ({quota.MaxModels}).");
        }
    }
}
