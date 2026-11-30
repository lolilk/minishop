using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;
using Npgsql;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Nâng cấp DB dev tạo từ G1 (migration Initial, chưa có cột full_name) lên schema G2 rồi seed lại. Migration
/// AddUserFullNameAndRefreshTokens thêm cột với default ''; seeder phải điền họ tên cho tài khoản seed cũ đang rỗng
/// nhưng không ghi đè họ tên đã có. Dùng database riêng trong container của <see cref="PostgresFixture"/> để không đụng schema đã
/// migrate đầy đủ của test khác.
/// </summary>
public sealed class SeedUpgradeTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private const string _initialMigration = "20261114103727_Initial";
    private const string _adminEmail = "admin@minishop.local";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Admin_seeded_before_full_name_migration_gets_its_full_name_after_upgrade_and_reseed()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(fx.ConnectionString)
        {
            Database = $"seed_upgrade_{Guid.NewGuid():N}",
        }.ConnectionString;
        await using var provider = BuildProvider(connectionString);

        // DB như cuối G1: chỉ có migration Initial, admin đã được seed (chưa có cột full_name).
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.GetService<IMigrator>().MigrateAsync(_initialMigration, _ct);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO asp_net_users (id, user_name, normalized_user_name, email, normalized_email, email_confirmed,
                    security_stamp, concurrency_stamp, phone_number_confirmed, two_factor_enabled, lockout_enabled, access_failed_count)
                VALUES ({Guid.CreateVersion7()}, {_adminEmail}, {_adminEmail.ToUpperInvariant()}, {_adminEmail},
                    {_adminEmail.ToUpperInvariant()}, true, {Guid.NewGuid().ToString()}, {Guid.NewGuid().ToString()},
                    false, false, true, 0)
                """, _ct);
        }

        // Act: lên schema G2 + seed lại như lúc app khởi động.
        await provider.MigrateAndSeedAsync(_ct);

        await using (var verify = provider.CreateAsyncScope())
        {
            var users = verify.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var admin = await users.FindByEmailAsync(_adminEmail);
            admin.ShouldNotBeNull();
            admin.FullName.ShouldNotBeNullOrWhiteSpace();

            // Người dùng đổi tên sau đó: seed chạy lại không được ghi đè.
            admin.FullName = "Tên do người dùng đặt";
            (await users.UpdateAsync(admin)).Succeeded.ShouldBeTrue();
        }

        await provider.MigrateAndSeedAsync(_ct);

        await using var reseeded = provider.CreateAsyncScope();
        var again = await reseeded.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(_adminEmail);
        again.ShouldNotBeNull();
        again.FullName.ShouldBe("Tên do người dùng đặt");
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Postgres"] = connectionString,
                ["Seed:AdminPassword"] = "Test@Admin1",
                ["Seed:CustomerPassword"] = "Test@Customer1",
            })
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration)
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Production })
            .AddScoped<ICurrentUser, FakeCurrentUser>()
            .BuildServiceProvider();
    }
}
