using ExLlamaSharp.Server.Services;
using Microsoft.AspNetCore.Cors.Infrastructure;

namespace ExLlamaSharp.Server.Auth;

/// <summary>Builds CORS from <see cref="AppSettings.Cors"/> (comma-separated origins or *).</summary>
public sealed class SettingsCorsPolicyProvider : ICorsPolicyProvider
{
    public const string PolicyName = "exllamasharp";

    public Task<CorsPolicy?> GetPolicyAsync(HttpContext context, string? policyName)
    {
        var settings = context.RequestServices.GetRequiredService<SettingsService>().PeekOrDefault();
        var builder = new CorsPolicyBuilder()
            .AllowAnyHeader()
            .AllowAnyMethod();

        var cors = settings.Cors?.Trim();
        if (string.IsNullOrWhiteSpace(cors) || cors == "*")
        {
            builder.AllowAnyOrigin();
        }
        else
        {
            var origins = cors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (origins.Length == 0)
            {
                builder.AllowAnyOrigin();
            }
            else
            {
                builder.WithOrigins(origins).AllowCredentials();
            }
        }

        return Task.FromResult<CorsPolicy?>(builder.Build());
    }
}
