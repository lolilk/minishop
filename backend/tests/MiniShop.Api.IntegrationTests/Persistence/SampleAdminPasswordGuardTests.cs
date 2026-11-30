using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using MiniShop.Infrastructure.Persistence.Seed;
using Npgsql;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// T6.2 (việc tồn từ cổng G1): ngoài Development, admin seed còn dùng mật khẩu mẫu công khai của <c>.env.example</c>
/// → Warning (demo compose vẫn chạy), hoặc dừng khởi động khi <c>Seed:RequireStrongAdminPassword=true</c>. Mỗi test một
/// database riêng trong container của <see cref="PostgresFixture"/>.
/// </summary>
public sealed class SampleAdminPasswordGuardTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private const string _adminEmail = "admin@minishop.local";
    private const string _strongPassword = "Private@Admin-2026";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Outside_development_sample_password_still_seeds_but_logs_a_warning_without_the_password()
    {
        var database = NewDatabase();
        var logs = new CapturingLoggerProvider();
        await using var provider = BuildProvider(database, Environments.Production, SeedOptions.SampleAdminPassword, logs: logs);

        await provider.MigrateAndSeedAsync(_ct);

        (await AdminHasPasswordAsync(provider, SeedOptions.SampleAdminPassword)).ShouldBeTrue(); // demo "1 lệnh" vẫn đăng nhập được
        var warning = logs.Entries.ShouldHaveSingleItem();
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldContain(_adminEmail);
        warning.Message.ShouldContain("Seed__AdminPassword");
        warning.Message.ShouldNotContain(SeedOptions.SampleAdminPassword);
    }

    [Fact]
    public async Task Development_with_sample_password_logs_no_warning()
    {
        var logs = new CapturingLoggerProvider();
        await using var provider = BuildProvider(NewDatabase(), Environments.Development, SeedOptions.SampleAdminPassword, logs: logs);

        await provider.MigrateAndSeedAsync(_ct);

        logs.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Outside_development_private_password_logs_no_warning()
    {
        var logs = new CapturingLoggerProvider();
        await using var provider = BuildProvider(NewDatabase(), Environments.Production, _strongPassword, logs: logs);

        await provider.MigrateAndSeedAsync(_ct);

        (await AdminHasPasswordAsync(provider, _strongPassword)).ShouldBeTrue();
        logs.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Require_strong_password_refuses_to_seed_the_sample_password_and_creates_no_admin()
    {
        await using var provider = BuildProvider(NewDatabase(), Environments.Production, SeedOptions.SampleAdminPassword, requireStrong: true);

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => provider.MigrateAndSeedAsync(_ct));

        exception.Message.ShouldContain("Seed__AdminPassword");
        exception.Message.ShouldNotContain(SeedOptions.SampleAdminPassword);
        await using var scope = provider.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(_adminEmail)).ShouldBeNull();
    }

    [Fact]
    public async Task Require_strong_password_refuses_to_start_when_existing_admin_still_has_the_sample_password()
    {
        var database = NewDatabase();
        await using (var demo = BuildProvider(database, Environments.Production, SeedOptions.SampleAdminPassword))
        {
            await demo.MigrateAndSeedAsync(_ct);
        }

        // Cấu hình mật khẩu trống (admin đã tồn tại nên seed không cần) nhưng tài khoản vẫn mang mật khẩu mẫu.
        await using var strict = BuildProvider(database, Environments.Production, adminPassword: null, requireStrong: true);

        await Should.ThrowAsync<InvalidOperationException>(() => strict.MigrateAndSeedAsync(_ct));
    }

    [Fact]
    public async Task Admin_seeded_with_the_sample_password_gets_the_configured_private_password_on_next_start()
    {
        var database = NewDatabase();
        await using (var demo = BuildProvider(database, Environments.Production, SeedOptions.SampleAdminPassword))
        {
            await demo.MigrateAndSeedAsync(_ct);
        }

        var logs = new CapturingLoggerProvider();
        await using var hardened = BuildProvider(database, Environments.Production, _strongPassword, requireStrong: true, logs: logs);
        await hardened.MigrateAndSeedAsync(_ct);

        (await AdminHasPasswordAsync(hardened, SeedOptions.SampleAdminPassword)).ShouldBeFalse();
        (await AdminHasPasswordAsync(hardened, _strongPassword)).ShouldBeTrue();
        logs.Entries.ShouldBeEmpty(); // không còn mật khẩu mẫu → không cảnh báo

        // Lần khởi động sau với cấu hình khác: mật khẩu admin đã riêng → seed không đụng tới.
        await using var again = BuildProvider(database, Environments.Production, "Another@Admin-2026");
        await again.MigrateAndSeedAsync(_ct);
        (await AdminHasPasswordAsync(again, _strongPassword)).ShouldBeTrue();
    }

    [Fact]
    public async Task Configured_password_violating_the_policy_keeps_the_old_password()
    {
        var database = NewDatabase();
        await using (var demo = BuildProvider(database, Environments.Production, SeedOptions.SampleAdminPassword))
        {
            await demo.MigrateAndSeedAsync(_ct);
        }

        await using var weak = BuildProvider(database, Environments.Production, "short");
        await Should.ThrowAsync<InvalidOperationException>(() => weak.MigrateAndSeedAsync(_ct));

        (await AdminHasPasswordAsync(weak, SeedOptions.SampleAdminPassword)).ShouldBeTrue(); // không bị mất mật khẩu
    }

    [Fact]
    public void Sample_password_constant_matches_env_example_and_development_settings()
    {
        var repoRoot = FindRepoRoot();

        File.ReadAllLines(Path.Combine(repoRoot, ".env.example"))
            .ShouldContain($"Seed__AdminPassword={SeedOptions.SampleAdminPassword}");
        File.ReadAllText(Path.Combine(repoRoot, "backend", "src", "MiniShop.Api", "appsettings.Development.json"))
            .ShouldContain($"\"AdminPassword\": \"{SeedOptions.SampleAdminPassword}\"");
    }

    private string NewDatabase() => new NpgsqlConnectionStringBuilder(fx.ConnectionString)
    {
        Database = $"seed_guard_{Guid.NewGuid():N}",
    }.ConnectionString;

    private static async Task<bool> AdminHasPasswordAsync(IServiceProvider provider, string password)
    {
        await using var scope = provider.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = await users.FindByEmailAsync(_adminEmail);
        admin.ShouldNotBeNull();
        return await users.CheckPasswordAsync(admin, password);
    }

    private static ServiceProvider BuildProvider(
        string connectionString,
        string environment,
        string? adminPassword,
        bool requireStrong = false,
        CapturingLoggerProvider? logs = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Seed:AdminPassword"] = adminPassword,
                ["Seed:CustomerPassword"] = "Test@Customer1",
                ["Seed:RequireStrongAdminPassword"] = requireStrong ? "true" : "false",
            })
            .Build();

        return new ServiceCollection()
            .AddLogging(builder =>
            {
                if (logs is not null)
                {
                    builder.AddProvider(logs);
                }
            })
            .AddInfrastructure(configuration)
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment })
            .AddScoped<ICurrentUser, FakeCurrentUser>()
            .BuildServiceProvider();
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ".env.example")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Không tìm thấy .env.example phía trên thư mục chạy test.");
    }

    /// <summary>Chỉ giữ log Warning trở lên của <see cref="DataSeeder"/>.</summary>
    internal sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public IReadOnlyList<(LogLevel Level, string Message)> Entries => [.. _entries];

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel) && category.EndsWith(nameof(DataSeeder), StringComparison.Ordinal))
                {
                    owner._entries.Enqueue((logLevel, formatter(state, exception)));
                }
            }
        }
    }
}
