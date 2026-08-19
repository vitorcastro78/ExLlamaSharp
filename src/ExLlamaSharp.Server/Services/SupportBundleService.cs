using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ExLlamaSharp.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace ExLlamaSharp.Server.Services;

public sealed class SupportBundleService
{
    private readonly AboutService _about;
    private readonly HealthService _health;
    private readonly LiveLogBuffer _logs;
    private readonly SettingsService _settings;
    private readonly IServiceScopeFactory _scopeFactory;

    public SupportBundleService(
        AboutService about,
        HealthService health,
        LiveLogBuffer logs,
        SettingsService settings,
        IServiceScopeFactory scopeFactory)
    {
        _about = about;
        _health = health;
        _logs = logs;
        _settings = settings;
        _scopeFactory = scopeFactory;
    }

    public async Task<byte[]> CreateZipAsync(CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(zip, "about.json", _about.GetAboutJson(), cancellationToken).ConfigureAwait(false);
            await WriteEntryAsync(zip, "health.json", await _health.GetHealthJsonAsync(cancellationToken).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);

            var settings = await _settings.GetAsync(cancellationToken).ConfigureAwait(false);
            var redacted = new
            {
                settings.BindAddress,
                settings.Port,
                settings.Cors,
                tls_cert_path = settings.TlsCertPath,
                tls_key_path = settings.TlsKeyPath,
                tls_cert_password = string.IsNullOrEmpty(settings.TlsCertPassword) ? null : "(redacted)",
                settings.MaxNumSeqs,
                settings.MaxChunkSize,
                settings.MaxBatchedTokens,
                settings.GpuMemoryUtilization,
                settings.CudaVisibleDevices,
                settings.ParallelismMode,
                settings.SpeculativeEnabled,
                settings.DraftK,
                settings.ModelsPath,
                webhook_url = settings.WebhookUrl,
                webhook_secret = string.IsNullOrEmpty(settings.WebhookSecret) ? null : "(redacted)",
                settings.ContentModerationEnabled,
                settings.MultiTenancyEnabled,
            };
            await WriteEntryAsync(
                    zip,
                    "settings.redacted.json",
                    JsonSerializer.Serialize(redacted, new JsonSerializerOptions { WriteIndented = true }),
                    cancellationToken)
                .ConfigureAwait(false);

            var logSb = new StringBuilder();
            foreach (var e in _logs.Snapshot(400))
            {
                logSb.Append(e.Timestamp.ToString("o"))
                    .Append(' ')
                    .Append(e.Level)
                    .Append(' ')
                    .Append(e.Category)
                    .Append(' ')
                    .Append(e.Message);
                if (!string.IsNullOrEmpty(e.Exception))
                {
                    logSb.AppendLine().Append(e.Exception);
                }

                logSb.AppendLine();
            }

            await WriteEntryAsync(zip, "live-logs.txt", logSb.ToString(), cancellationToken).ConfigureAwait(false);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var errors = await db.AuditLogs.AsNoTracking()
                .Where(a => a.Error != null)
                .OrderByDescending(a => a.Timestamp)
                .Take(50)
                .Select(a => new { a.Timestamp, a.Endpoint, a.StatusCode, a.Error, a.DurationMs })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            await WriteEntryAsync(
                    zip,
                    "audit-errors.json",
                    JsonSerializer.Serialize(errors, new JsonSerializerOptions { WriteIndented = true }),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return ms.ToArray();
    }

    private static async Task WriteEntryAsync(ZipArchive zip, string name, string content, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, Encoding.UTF8);
        await writer.WriteAsync(content.AsMemory(), ct).ConfigureAwait(false);
    }
}
