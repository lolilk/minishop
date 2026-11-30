using MiniShop.Api;
using MiniShop.Api.Endpoints;
using MiniShop.Api.Health;
using MiniShop.Api.Middleware;
using MiniShop.Api.Realtime;
using MiniShop.Api.Security;
using MiniShop.Application;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure;
using MiniShop.Infrastructure.Persistence;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;

var builder = WebApplication.CreateBuilder(args);

// Log có cấu trúc: mức log ở mục "Serilog" của appsettings, sink console chọn ở ApiLogging (JSON khi chạy container,
// text khi dev), thêm sink Seq khi có Seq:ServerUrl. CorrelationId đến từ LogContext (CorrelationIdMiddleware).
// preserveStaticLogger: ILogger<T> dùng logger của CHÍNH host này, không gán Log.Logger tĩnh (nhiều host trong test chạy
// song song thì log của host này không chạy sang sink của host khác).
builder.Services.AddSerilog(
    (services, logger) => logger
        .ReadFrom.Configuration(builder.Configuration)
        // Ghim sau ReadFrom.Configuration (override sau thắng): log "Request starting …" của hosting in cả query string,
        // mà kết nối SignalR qua WebSocket mang JWT trong ?access_token= (N8). Bật Microsoft.AspNetCore=Debug để gỡ lỗi
        // cũng không làm token lọt vào log; dòng log request của Serilog bên dưới đã đủ (path, status, thời gian).
        .MinimumLevel.Override("Microsoft.AspNetCore.Hosting.Diagnostics", LogEventLevel.Warning)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteToConsole(builder.Configuration)
        // Seq (N5) tuỳ chọn: chỉ khi có Seq:ServerUrl (compose profile `observability`). Đọc IConfiguration của host
        // (đủ nguồn cấu hình, kể cả ghi đè của test).
        .WriteToSeqIfConfigured(services.GetRequiredService<IConfiguration>()),
    preserveStaticLogger: true);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApi(builder.Configuration);
builder.Services.AddApiHealthChecks(builder.Configuration);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

var app = builder.Build();

// ── Pipeline: thứ tự có ý nghĩa ─────────────────────────────────────────────────────────────
// Correlation id + request log nằm NGOÀI exception handler: Serilog RequestLogging thấy exception bay qua thì luôn ghi
// "500" mức Error, kể cả khi ApiExceptionHandler sau đó trả 401/404/409. Đặt ngoài thì nó chỉ thấy response cuối cùng.
app.UseForwardedHeaders();                          // 0. IP/scheme thật từ nginx (chỉ proxy tin cậy) — TRƯỚC log và rate limiter
app.UseMiddleware<CorrelationIdMiddleware>();       // 1. correlation id → TraceIdentifier, LogContext, header
app.UseSerilogRequestLogging(options =>             // 2. 1 dòng log/request với status THẬT (không log query, header, body)
{
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>(); // logger của host này, không phải Log.Logger tĩnh
    options.GetLevel = ApiLogging.GetRequestLevel;                    // /health thành công → Debug (không ngập log)
});
app.UseExceptionHandler();                          // 3. exception → ProblemDetails (ApiExceptionHandler)
app.UseStatusCodePages();                           //    4xx/5xx không body (404 route lạ, 405, 401/403) → ProblemDetails
app.UseUploadedFiles();                             //    ảnh sản phẩm /uploads/** (public, chỉ jpg/png/webp), trả sớm trước auth
app.UseCors(FrontendCors.PolicyName);               // 4. chỉ origin SPA (Cors:AllowedOrigins) + credentials; trả preflight sớm
app.UseRateLimiter();                               // 5. chặn flood (login theo IP) TRƯỚC khi tốn công xác thực
app.UseAuthentication();                            // 6. Bearer JWT → HttpContext.User
app.UseAuthorization();                             // 7. policy của endpoint: thiếu/sai token → 401, sai role → 403
app.UseOutputCache();                               //    N10: chỉ endpoint có CacheOutput (GET catalog public, ẩn danh); SAU
                                                    //    CORS (header CORS tính theo từng request) và auth (biết request có danh tính)

// OpenAPI + Scalar chỉ bật ở Development (/openapi/v1.json, /scalar).
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => options.WithTitle("MiniShop API"));
}

app.MapApiHealthChecks();                           //    /health, /health/ready (Postgres + Redis), /health/live
app.MapApiV1();                                     // 8. endpoint nghiệp vụ dưới /api/v1
app.MapRealtimeHubs();                              //    SignalR /api/v1/hubs/orders (đăng nhập; JWT qua query chỉ cho hub)

// Migrate + seed khi Development hoặc chạy trong container (image .NET đặt DOTNET_RUNNING_IN_CONTAINER=true).
// Ghi đè tường minh bằng Database__MigrateOnStartup=true|false.
var migrateOnStartup = app.Configuration.GetValue<bool?>("Database:MigrateOnStartup")
    ?? (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("DOTNET_RUNNING_IN_CONTAINER"));
if (migrateOnStartup)
{
    await app.Services.MigrateAndSeedAsync();
}

await app.RunAsync();
