using System.Runtime;
using ExLlamaSharp.Performance;
using ExLlamaSharp.Server;
using ExLlamaSharp.Server.Data;
using ExLlamaSharp.Server.Services;
using Microsoft.EntityFrameworkCore;

// .NET 10 performance: sustained low latency for /v1 hot path
GcTuning.EnableSustainedLowLatency();

// Windows Service cwd is System32; always pin content root to the install folder.
var options = new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
};
var builder = WebApplication.CreateBuilder(options);

builder.Host.UseWindowsService(options =>
{
    options.ServiceName = "ExLlamaSharp";
});

// Port bind / shutdown races must not take down the process via a background timer cancel.
builder.Services.Configure<HostOptions>(o =>
{
    o.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

var dataRoot = Environment.GetEnvironmentVariable("EXLLAMASHARP_DATA_ROOT");
if (string.IsNullOrWhiteSpace(dataRoot))
{
    dataRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "ExLlamaSharp");
}

Directory.CreateDirectory(dataRoot);
Directory.CreateDirectory(Path.Combine(dataRoot, "logs"));
Directory.CreateDirectory(Path.Combine(dataRoot, "models"));
Directory.CreateDirectory(Path.Combine(dataRoot, "backups"));

var dbPath = Path.Combine(dataRoot, "app.db");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite($"Data Source={dbPath}"));

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();

builder.Services.AddSingleton<LiveLogBuffer>();
builder.Services.AddSingleton<KeyCacheService>();
builder.Services.AddSingleton<RateLimiter>();
builder.Services.AddSingleton<SettingsService>();
builder.Services.AddSingleton<AbTestRouter>();
builder.Services.AddSingleton<TenantResolver>();
builder.Services.AddSingleton<ContentModerationService>();
builder.Services.AddSingleton<EmbeddingService>();
builder.Services.AddSingleton<AboutService>();
builder.Services.AddSingleton<HealthService>();
builder.Services.AddSingleton<WebhookService>();
builder.Services.AddSingleton<ModelJobsService>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddSingleton<MultiGpuPlanner>();
builder.Services.AddSingleton<ArchitectureDetector>();
builder.Services.AddSingleton<LoraAdapterService>();
builder.Services.AddSingleton<PythonModelTools>();
builder.Services.AddSingleton<GpuWorkLock>();
builder.Services.AddSingleton<SupportBundleService>();
builder.Services.AddSingleton<TenantQuotaService>();
builder.Services.AddSingleton<ConversationService>();
builder.Services.AddSingleton<EngineHostService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<EngineHostService>());
builder.Services.AddSingleton<AuditService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AuditService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<BackupService>());

builder.Services.AddExLlamaSharpUi();

builder.Logging.AddConsole();
builder.Logging.AddDebug();
builder.Services.AddSingleton<ILoggerProvider, LiveLogLoggerProvider>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new() { Title = "ExLlamaSharp API", Version = "v1" });
});

builder.Services.AddCors();
builder.Services.AddSingleton<Microsoft.AspNetCore.Cors.Infrastructure.ICorsPolicyProvider, ExLlamaSharp.Server.Auth.SettingsCorsPolicyProvider>();

builder.WebHost.ConfigureKestrel((context, options) =>
{
    var port = context.Configuration.GetValue("Kestrel:Port", 14563);
    var bind = context.Configuration.GetValue("Kestrel:Bind", "0.0.0.0") ?? "0.0.0.0";
    string? tlsCert = null;
    string? tlsKey = null;
    string? tlsPassword = null;
    SchemaPatcher.Apply(dataRoot);
    TryApplyListenSettingsFromDatabase(dataRoot, ref bind, ref port, ref tlsCert, ref tlsKey, ref tlsPassword);

    void Listen(System.Net.IPAddress? ip, bool any, bool loopback)
    {
        void Configure(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions lo)
        {
            TryUseHttps(lo, tlsCert, tlsKey, tlsPassword);
        }

        if (any)
        {
            options.ListenAnyIP(port, Configure);
        }
        else if (loopback)
        {
            options.ListenLocalhost(port, Configure);
        }
        else if (ip is not null)
        {
            options.Listen(ip, port, Configure);
        }
        else
        {
            options.ListenAnyIP(port, Configure);
        }
    }

    if (bind is "0.0.0.0" or "*")
    {
        Listen(null, any: true, loopback: false);
    }
    else if (bind is "127.0.0.1" or "localhost")
    {
        Listen(null, any: false, loopback: true);
    }
    else if (System.Net.IPAddress.TryParse(bind, out var ip))
    {
        Listen(ip, any: false, loopback: false);
    }
    else
    {
        Listen(null, any: true, loopback: false);
    }

    options.Limits.MaxConcurrentConnections = 1000;
    options.Limits.Http2.MaxStreamsPerConnection = 100;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
    await DbInitializer.InitializeAsync(db, logger);
    var inventory = scope.ServiceProvider.GetRequiredService<ModelInventoryService>();
    await inventory.SyncFromDiskAsync();
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseStaticFiles();
app.UseCors(ExLlamaSharp.Server.Auth.SettingsCorsPolicyProvider.PolicyName);
app.UseExLlamaSharpApi();
app.MapExLlamaSharpEndpoints();
app.MapExLlamaSharpUi();

app.Logger.LogInformation(
    "ExLlamaSharp listening. GC LatencyMode={Mode}, DataRoot={DataRoot}",
    GCSettings.LatencyMode,
    dataRoot);

await app.RunAsync();

static void TryApplyListenSettingsFromDatabase(
    string root,
    ref string bind,
    ref int port,
    ref string? tlsCert,
    ref string? tlsKey,
    ref string? tlsPassword)
{
    try
    {
        var dbPath = Path.Combine(root, "app.db");
        if (!File.Exists(dbPath))
        {
            return;
        }

        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT BindAddress, Port, TlsCertPath, TlsKeyPath, TlsCertPassword FROM Settings LIMIT 1";
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return;
        }

        if (!reader.IsDBNull(0))
        {
            var dbBind = reader.GetString(0);
            if (!string.IsNullOrWhiteSpace(dbBind))
            {
                bind = dbBind.Trim();
            }
        }

        if (!reader.IsDBNull(1))
        {
            var dbPort = reader.GetInt32(1);
            if (dbPort is > 0 and < 65536)
            {
                port = dbPort;
            }
        }

        if (reader.FieldCount > 2 && !reader.IsDBNull(2))
        {
            tlsCert = reader.GetString(2);
        }

        if (reader.FieldCount > 3 && !reader.IsDBNull(3))
        {
            tlsKey = reader.GetString(3);
        }

        if (reader.FieldCount > 4 && !reader.IsDBNull(4))
        {
            tlsPassword = reader.GetString(4);
        }
    }
    catch
    {
        // first run / schema not ready — keep appsettings defaults
    }
}

static void TryUseHttps(
    Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions listen,
    string? certPath,
    string? keyPath,
    string? password)
{
    if (string.IsNullOrWhiteSpace(certPath) || !File.Exists(certPath))
    {
        return;
    }

    try
    {
        if (!string.IsNullOrWhiteSpace(keyPath) && File.Exists(keyPath))
        {
            listen.UseHttps(System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPemFile(certPath, keyPath));
            return;
        }

        listen.UseHttps(certPath, password);
    }
    catch
    {
        // invalid cert — stay on HTTP rather than fail to boot
    }
}

public partial class Program;
