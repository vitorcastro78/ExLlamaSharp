using ExLlamaSharp.Server.Services;

namespace ExLlamaSharp.Server.Auth;

/// <summary>
/// When multi-tenancy is enabled, overlay path/subdomain/header tenant onto the API-key tenant.
/// </summary>
public sealed class TenantMiddleware
{
    private readonly RequestDelegate _next;

    public TenantMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, TenantResolver resolver, SettingsService settings)
    {
        var snap = settings.PeekOrDefault();
        if (!snap.MultiTenancyEnabled)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var resolved = resolver.Resolve(context);
        var keyTenant = context.GetTenantId();
        var isAdmin = context.Items.TryGetValue(AuthContextKeys.IsAdmin, out var adminObj)
            && adminObj is true;

        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, TenantResolver.DefaultTenantId, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(resolved, keyTenant, StringComparison.OrdinalIgnoreCase)
            && !isAdmin)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                error = new { message = "Tenant mismatch.", type = "permission_error", code = "tenant_mismatch" },
            }).ConfigureAwait(false);
            return;
        }

        if (!string.IsNullOrWhiteSpace(resolved))
        {
            context.Items[AuthContextKeys.TenantId] = resolved;
            context.Items[TenantResolver.HttpContextItemKey] = resolved;
        }

        await _next(context).ConfigureAwait(false);
    }
}
