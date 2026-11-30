using System.Text;
using System.Text.Json.Serialization;
using Mediator;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Api;
using MiniShop.Api.Endpoints;
using MiniShop.Application;
using MiniShop.Infrastructure;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Context;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Log có cấu trúc (JSON mỗi dòng), mức log đọc từ appsettings.{Môi trường}.json
builder.Services.AddSerilog((sp, lc) => lc.ReadFrom.Configuration(config).Enrich.FromLogContext()
    .WriteTo.Console(new CompactJsonFormatter()));

builder.Services.AddMediator((MediatorOptions o) =>
{
    o.ServiceLifetime = ServiceLifetime.Scoped;
    o.Assemblies = [typeof(GetProductsQuery)];
    o.PipelineBehaviors = [typeof(ValidationBehavior<,>)];
});
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

// JWT: kiểm chữ ký, issuer, audience, hạn dùng (15 phút)
builder.Services.AddAuthentication("Bearer").AddJwtBearer("Bearer", o =>
{
    o.MapInboundClaims = false; // giữ tên claim gốc: sub, email
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = config["Jwt:Issuer"],
        ValidAudience = config["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? string.Empty)),
        NameClaimType = "name",
        ClockSkew = TimeSpan.FromSeconds(30),
    };
});
// Phân quyền theo vai trò; "chỉ đơn của chính mình" kiểm ở handler bằng CustomerId (đơn người khác → 404)
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Admin", p => p.RequireRole(Roles.Admin))
    .AddPolicy("Customer", p => p.RequireRole(Roles.Customer));

// CORS: chỉ cho origin của frontend (đọc từ cấu hình)
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p
    .WithOrigins(config.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

builder.Services.AddHealthChecks()
    .AddNpgSql(config.GetConnectionString("Postgres")!, name: "postgres")
    .AddRedis(config.GetConnectionString("Redis")!, name: "redis");

builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
    c.ProblemDetails.Extensions["correlationId"] = c.HttpContext.Items["CorrelationId"] as string ?? c.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// Số trong JSON phải là số (không nhận "123"): OpenAPI ghi đúng kiểu number → orval sinh type number
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
builder.Services.AddOpenApi();

var app = builder.Build();

// Correlation id: lấy từ header X-Correlation-Id (hoặc tự sinh), trả lại trong response, gắn vào MỌI dòng log của request
app.Use(async (http, next) =>
{
    var header = http.Request.Headers["X-Correlation-Id"].ToString();
    var id = header.Length is > 0 and <= 64 ? header : http.TraceIdentifier;
    http.Items["CorrelationId"] = id;
    http.Response.Headers["X-Correlation-Id"] = id;
    using (LogContext.PushProperty("CorrelationId", id))
    {
        await next(http);
    }
});
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages(); // 401/403/404 không có body → vẫn trả ProblemDetails
app.UseCors("frontend");
app.UseAuthentication();
app.UseAuthorization();

var images = Path.GetFullPath(config["Storage:ImagesPath"] ?? "uploads");
Directory.CreateDirectory(images);
app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(images), RequestPath = "/uploads" });

// OpenAPI + Scalar bật cả khi chạy Docker để demo và để frontend sinh client (orval)
app.MapOpenApi();            // /openapi/v1.json
app.MapScalarApiReference(); // /scalar
app.MapHealthChecks("/health");

var api = app.MapGroup("/api/v1");
api.MapPublicEndpoints();
api.MapCustomerEndpoints();
api.MapAdminEndpoints();

await app.Services.MigrateAndSeedAsync();
app.Run();
