using System.Threading.RateLimiting;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;
using Touchmark.Api.Modules;
using Touchmark.Api.Platform;
using Touchmark.Api.Reading;

var builder = WebApplication.CreateBuilder(args);
if (Environment.GetEnvironmentVariable("PORT") is { } port) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.WebHost.ConfigureKestrel(k => { k.Limits.MaxRequestBodySize = PageTools.MaxBytes + 64 * 1024; k.AddServerHeader = false; });
var connection = Db.Normalise(builder.Configuration["DATABASE_URL"] ?? throw new InvalidOperationException("DATABASE_URL is not set"));

var s = builder.Services;
s.AddSingleton(_ => NpgsqlDataSource.Create(connection));
s.AddSingleton<Db>(); s.AddSingleton<Vault>(); s.AddSingleton<Sessions>(); s.AddSingleton<JobQueue>();
s.AddSingleton<ModelReader>(); s.AddSingleton<ReadingService>(); s.AddTransient<JobRunner>();
s.AddHttpClient("reader", c => c.Timeout = TimeSpan.FromSeconds(60));
s.ConfigureHttpJsonOptions(o => Json.Make(o.SerializerOptions));
s.Configure<ForwardedHeadersOptions>(o => { o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto; o.KnownIPNetworks.Clear(); o.KnownProxies.Clear(); o.ForwardLimit = null; }); // two hosts stand in front, so the visitor is the first address in the list
s.AddRateLimiter(o =>
{
    static string Who(HttpContext h) => h.Request.Cookies[Sessions.Cookie] ?? h.Connection.RemoteIpAddress?.ToString() ?? "?";
    static string Address(HttpContext h) => h.Connection.RemoteIpAddress?.ToString() ?? "?";
    o.RejectionStatusCode = 429;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(h => RateLimitPartition.GetFixedWindowLimiter(Who(h), _ => new() { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("start", h => RateLimitPartition.GetFixedWindowLimiter(Address(h), _ => new() { PermitLimit = builder.Configuration.GetValue<int?>("START_LIMIT") ?? 12, Window = TimeSpan.FromMinutes(10) }));
    o.AddPolicy("upload", h => RateLimitPartition.GetFixedWindowLimiter(Who(h), _ => new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
});
s.AddHangfire(h => h.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UsePostgreSqlStorage(p => p.UseNpgsqlConnection(connection), new PostgreSqlStorageOptions { QueuePollInterval = TimeSpan.FromSeconds(5), PrepareSchemaIfNecessary = true }));
s.AddHangfireServer(h => { h.WorkerCount = 2; h.SchedulePollingInterval = TimeSpan.FromSeconds(15); h.HeartbeatInterval = TimeSpan.FromMinutes(1); });
s.AddHostedService<OutboxDispatcher>();

var app = builder.Build();
await Migrator.Run(app.Services.GetRequiredService<NpgsqlDataSource>(), app.Logger);
await app.Services.GetRequiredService<Vault>().Load(app.Services.GetRequiredService<NpgsqlDataSource>(), app.Configuration);

app.UseForwardedHeaders();
app.UseTouchmark();
var api = app.MapGroup("/api/v1");
Auth.Map(api); Intake.Map(api); Invoices.Map(api); Approvals.Map(api); Orders.Map(api); Suppliers.Map(api); Control.Map(api);
app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<JobRunner>("sweep", j => j.Sweep(), "*/10 * * * *");
app.Run();

public partial class Program;
