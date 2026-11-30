using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.Auth;
using MiniShop.Infrastructure.Caching;
using MiniShop.Infrastructure.Email;
using MiniShop.Infrastructure.Files;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using MiniShop.Infrastructure.Persistence.DomainEvents;
using MiniShop.Infrastructure.Persistence.Interceptors;
using MiniShop.Infrastructure.Persistence.Queries;
using MiniShop.Infrastructure.Persistence.Repositories;
using MiniShop.Infrastructure.Persistence.Seed;
using MiniShop.Infrastructure.Redis;
using StackExchange.Redis;

namespace MiniShop.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Đăng ký tầng Infrastructure: persistence (EF Core + Npgsql, repository, unit of work), Identity + JWT +
    /// refresh token, kho file, HybridCache cho catalog public, giỏ hàng Redis (<see cref="ICartStore"/>).
    /// </summary>
    /// <remarks>
    /// Host phải tự đăng ký <see cref="ICurrentUser"/> (Api: đọc từ HttpContext) — cố ý không có mặc định
    /// "ẩn danh" để quên đăng ký thì lỗi ngay lúc resolve, không âm thầm bỏ trống audit/Quy tắc 2.
    /// Thời gian dùng <see cref="TimeProvider"/> của BCL thay cho <c>IClock</c> tự viết.
    /// </remarks>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Thiếu connection string 'ConnectionStrings:Postgres'.");

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseNpgsql(connectionString)
            .AddInterceptors(sp.GetRequiredService<AuditInterceptor>()));

        services.AddAuth();

        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddScoped<IOrderQueries, OrderQueries>();
        services.AddScoped<IAdminOrderQueries, AdminOrderQueries>();
        services.AddScoped<IProductRepository, ProductRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IAdminCatalogQueries, AdminCatalogQueries>();
        services.AddScoped<DomainEventDispatcher>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddCatalogCache(configuration);

        services.AddCart(configuration);
        services.AddRegistration();

        services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();

        services.Configure<SeedOptions>(configuration.GetSection(SeedOptions.SectionName));
        services.AddScoped<DataSeeder>();

        return services;
    }

    /// <summary>
    /// Phía đọc catalog public = <see cref="CachedCatalogQueries"/> bọc <see cref="CatalogQueries"/>. HybridCache có L2
    /// Redis khi <c>ConnectionStrings:Redis</c> có giá trị; trống thì chỉ L1 (bộ nhớ) — app vẫn chạy đúng.
    /// </summary>
    private static void AddCatalogCache(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CatalogCacheOptions>()
            .BindConfiguration(CatalogCacheOptions.SectionName)
            .Validate(
                o => o.Expiration > TimeSpan.Zero && o.LocalExpiration > TimeSpan.Zero && o.LocalExpiration <= o.Expiration
                     && o.DetailExpiration > TimeSpan.Zero,
                "Caching:Catalog: Expiration, LocalExpiration, DetailExpiration phải > 0 và LocalExpiration ≤ Expiration.")
            .ValidateOnStart();

        var redis = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
        {
            services.AddStackExchangeRedisCache(o =>
            {
                o.ConfigurationOptions = CreateRedisCacheConfiguration(redis);
                o.InstanceName = "minishop:";
            });
        }

        services.AddHybridCache();

        services.AddScoped<CatalogQueries>();
        services.AddScoped<ICatalogQueries, CachedCatalogQueries>();
        services.AddSingleton<ICatalogCacheInvalidator, HybridCatalogCacheInvalidator>();
    }

    /// <summary>
    /// Giỏ hàng (T4.1): Redis là NƠI LƯU giỏ (không phải cache) — thiếu <c>ConnectionStrings:Redis</c> thì host vẫn chạy
    /// nhưng endpoint giỏ lỗi 500 (lỗi cấu hình); Redis không tới được → 503 <c>cart.unavailable</c>.
    /// </summary>
    private static void AddCart(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CartOptions>()
            .BindConfiguration(CartOptions.SectionName)
            .Validate(o => o.Ttl >= TimeSpan.FromSeconds(1), "Cart:Ttl phải ≥ 1 giây.")
            .ValidateOnStart();

        var redis = configuration.GetConnectionString("Redis");
        services.AddSingleton(_ => new RedisConnection(redis));
        services.AddSingleton<ICartStore, RedisCartStore>();
        services.AddScoped<ICartQueries, CartQueries>();
    }

    /// <summary>
    /// Đăng ký có xác thực email: đăng ký chờ nằm trong Redis (cùng <see cref="RedisConnection"/> với giỏ, có TTL — không
    /// ghi DB trước khi xác thực), mã gửi qua SMTP. <c>Registration</c> và <c>Smtp</c> được kiểm lúc khởi động.
    /// </summary>
    private static void AddRegistration(this IServiceCollection services)
    {
        services.AddOptions<RegistrationOtpSettings>()
            .BindConfiguration(RegistrationOtpSettings.SectionName)
            .Validate(o => o.IsValid(),
                "Registration: CodeLifetime ≥ 1 phút, 0 ≤ ResendCooldown < CodeLifetime, MaxFailedAttempts trong 1–20.")
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<RegistrationOtpSettings>>().Value);
        services.AddSingleton<IPendingRegistrationStore, RedisPendingRegistrationStore>();

        services.AddOptions<SmtpOptions>()
            .BindConfiguration(SmtpOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
    }

    /// <summary>
    /// Redis là cache, không phải nguồn dữ liệu: Redis chết thì request public vẫn phải trả từ DB. Không chặn lúc khởi
    /// động khi chưa kết nối được (<c>AbortOnConnectFail = false</c>, tự nối lại nền) và lệnh gửi lúc mất kết nối lỗi
    /// NGAY (<see cref="BacklogPolicy.FailFast"/>) thay vì xếp hàng chờ tới timeout — HybridCache ghi log lỗi L2 rồi coi
    /// như miss.
    /// </summary>
    internal static ConfigurationOptions CreateRedisCacheConfiguration(string connectionString)
    {
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;
        return options;
    }

    /// <summary>
    /// Identity (băm mật khẩu, policy, lockout) + JWT Bearer + refresh token. Cấu hình <c>Jwt</c> được kiểm lúc khởi
    /// động (<c>ValidateOnStart</c>): thiếu <c>Jwt__SigningKey</c> thì app dừng ngay thay vì phát token yếu.
    /// </summary>
    private static void AddAuth(this IServiceCollection services)
    {
        services.AddIdentityCore<AppUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;               // + mặc định: chữ hoa, chữ thường, số, ký tự đặc biệt
                options.Lockout.MaxFailedAccessAttempts = 5;      // chống dò mật khẩu, kết hợp rate limiter ở Api
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddErrorDescriber<VietnameseIdentityErrorDescriber>();

        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;                 // giữ tên claim ngắn: sub, role
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = jwt.CreateSigningKey(),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AuthClaimTypes.Subject,
                    RoleClaimType = AuthClaimTypes.Role,       // IsInRole/RequireRole đọc claim "role"
                };
            });

        services.AddScoped<IIdentityService, IdentityService>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
    }
}
