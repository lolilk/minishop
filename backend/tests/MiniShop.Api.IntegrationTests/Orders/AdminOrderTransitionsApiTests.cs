using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// T5.2 — Admin chuyển trạng thái đơn (F19) qua HTTP thật + PostgreSQL thật: đủ 12 ô của bảng chuyển trạng thái, 404,
/// 401/403, và <c>xmin</c> chặn hai admin thao tác cùng lúc (người lưu sau nhận 409).
/// </summary>
public sealed class AdminOrderTransitionsApiTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private const string _adminOrders = "/api/v1/admin/orders";
    private const string _invalidTransition = "order.invalid_transition";
    private const string _concurrencyConflict = "concurrency_conflict";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    /// <summary>Từ trạng thái, hành động (đoạn URL), trạng thái kỳ vọng (<c>null</c> = phải 409 sai luồng).</summary>
    public static TheoryData<OrderStatus, string, OrderStatus?> StateTable => new()
    {
        { OrderStatus.New, "confirm", OrderStatus.Confirmed },
        { OrderStatus.New, "complete", null },
        { OrderStatus.New, "cancel", OrderStatus.Cancelled },
        { OrderStatus.Confirmed, "confirm", null },
        { OrderStatus.Confirmed, "complete", OrderStatus.Completed },
        { OrderStatus.Confirmed, "cancel", null },
        { OrderStatus.Completed, "confirm", null },
        { OrderStatus.Completed, "complete", null },
        { OrderStatus.Completed, "cancel", null },
        { OrderStatus.Cancelled, "confirm", null },
        { OrderStatus.Cancelled, "complete", null },
        { OrderStatus.Cancelled, "cancel", null },
    };

    // ── Luồng hợp lệ ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Confirm_then_complete_moves_a_new_order_to_completed_and_returns_the_fresh_detail()
    {
        var (customer, email) = await CreateCustomerAsync(fullName: "Phạm Thị Dung");
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New, price: 50_000, quantity: 2);
        using var admin = AdminClient();

        // Trước khi đổi: New → chỉ confirm/cancel hợp lệ.
        var before = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}/{orderId}", _ct);
        ShouldHaveFlags(before, canConfirm: true, canComplete: false, canCancel: true);
        before.TryGetProperty("updatedAt", out _).ShouldBeFalse(); // null bị bỏ khỏi JSON: chưa đổi lần nào

        var confirmed = await PostOkAsync(admin, orderId, "confirm");
        confirmed.GetProperty("id").GetGuid().ShouldBe(orderId);
        confirmed.GetProperty("status").GetString().ShouldBe("Confirmed");
        confirmed.GetProperty("updatedAt").ValueKind.ShouldBe(JsonValueKind.String);
        confirmed.GetProperty("customer").GetProperty("email").GetString().ShouldBe(email);
        confirmed.GetProperty("total").GetDecimal().ShouldBe(100_000m);
        confirmed.GetProperty("items").GetArrayLength().ShouldBe(1);
        ShouldHaveFlags(confirmed, canConfirm: false, canComplete: true, canCancel: false);
        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Confirmed);

        var completed = await PostOkAsync(admin, orderId, "complete");
        completed.GetProperty("status").GetString().ShouldBe("Completed");
        ShouldHaveFlags(completed, canConfirm: false, canComplete: false, canCancel: false);
        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Completed);

        // Response của POST trùng với GET chi tiết (đọc lại từ DB, không phải dựng tay).
        var detail = await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}/{orderId}", _ct);
        detail.GetRawText().ShouldBe(completed.GetRawText());

        // Danh sách cũng mang cờ khớp trạng thái.
        var row = (await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status=Completed&pageSize=100", _ct))
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == orderId);
        ShouldHaveFlags(row, canConfirm: false, canComplete: false, canCancel: false);
    }

    [Fact]
    public async Task Cancel_moves_a_new_order_to_cancelled()
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        using var admin = AdminClient();

        var cancelled = await PostOkAsync(admin, orderId, "cancel");

        cancelled.GetProperty("status").GetString().ShouldBe("Cancelled");
        ShouldHaveFlags(cancelled, canConfirm: false, canComplete: false, canCancel: false);
        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Cancelled);
    }

    [Fact]
    public async Task List_flags_follow_each_status()
    {
        var (customer, _) = await CreateCustomerAsync();
        var ids = new Dictionary<OrderStatus, Guid>();
        foreach (var status in Enum.GetValues<OrderStatus>())
        {
            ids[status] = await SeedOrderInStatusAsync(customer, status);
        }

        using var admin = AdminClient();
        foreach (var (status, id) in ids)
        {
            var row = (await admin.GetFromJsonAsync<JsonElement>($"{_adminOrders}?status={status}&pageSize=100", _ct))
                .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == id);
            ShouldHaveFlags(row, OrderTransitions.CanConfirm(status), OrderTransitions.CanComplete(status),
                OrderTransitions.CanCancel(status));
        }
    }

    // ── Đủ bảng: hợp lệ → 200, sai luồng → 409 ──────────────────────────────────────────────────

    [Theory, MemberData(nameof(StateTable))]
    public async Task Every_cell_of_the_state_table_is_enforced_over_http(OrderStatus from, string action, OrderStatus? expected)
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, from);
        using var admin = AdminClient();

        using var response = await admin.PostAsync($"{_adminOrders}/{orderId}/{action}", null, _ct);

        if (expected is { } next)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
            (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("status").GetString()
                .ShouldBe(next.ToString());
            (await StatusInDbAsync(orderId)).ShouldBe(next);
        }
        else
        {
            var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
            problem.GetProperty("code").GetString().ShouldBe(_invalidTransition);
            problem.GetProperty("title").GetString().ShouldBe("Trạng thái đơn không cho phép thao tác này");
            problem.GetProperty("detail").GetString().ShouldBe(
                $"Không thể {VietnameseAction(action)} đơn đang ở trạng thái {VietnameseStatus(from)}.");
            (await StatusInDbAsync(orderId)).ShouldBe(from); // không đổi gì
        }
    }

    [Fact]
    public async Task Completing_a_new_order_returns_409_invalid_transition()
    {
        // Test bắt buộc trong skill TEST §3: "Admin complete đơn đang New → 409".
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        using var admin = AdminClient();

        using var response = await admin.PostAsync($"{_adminOrders}/{orderId}/complete", null, _ct);

        (await ShouldBeProblemAsync(response, HttpStatusCode.Conflict)).GetProperty("code").GetString()
            .ShouldBe(_invalidTransition);
        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.New);
    }

    [Theory]
    [InlineData("confirm")]
    [InlineData("complete")]
    [InlineData("cancel")]
    public async Task Action_on_a_missing_order_returns_404(string action)
    {
        using var admin = AdminClient();

        using var response = await admin.PostAsync($"{_adminOrders}/{Guid.CreateVersion7()}/{action}", null, _ct);

        await ShouldBeProblemAsync(response, HttpStatusCode.NotFound);
    }

    // ── Concurrency: xmin ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Second_admin_saving_on_a_stale_order_gets_409_concurrency_conflict()
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        await using var host = WithHookedOrderRepository();
        using var adminA = AdminClient(host);
        using var adminB = AdminClient(); // host gốc, không hook

        // Admin A nạp đơn (còn New) … đúng lúc đó admin B xác nhận và lưu trước bằng một request thật khác.
        Hook(host).AfterNextLoad = async () =>
        {
            using var confirm = await adminB.PostAsync($"{_adminOrders}/{orderId}/confirm", null, _ct);
            confirm.StatusCode.ShouldBe(HttpStatusCode.OK);
        };

        // … rồi A huỷ trên bản cũ: Domain cho phép (bản cũ vẫn New) nhưng xmin đã đổi → 409.
        using var response = await adminA.PostAsync($"{_adminOrders}/{orderId}/cancel", null, _ct);

        Hook(host).AfterNextLoad.ShouldBeNull(); // hook thực sự đã chạy
        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe(_concurrencyConflict);
        problem.GetProperty("title").GetString()!.ShouldContain("tải lại");
        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Confirmed); // thay đổi của B giữ nguyên
    }

    [Fact]
    public async Task Two_admins_confirming_at_the_same_time_only_one_succeeds()
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        using var adminA = AdminClient();
        using var adminB = AdminClient();

        var responses = await Task.WhenAll(
            adminA.PostAsync($"{_adminOrders}/{orderId}/confirm", null, _ct),
            adminB.PostAsync($"{_adminOrders}/{orderId}/confirm", null, _ct));
        try
        {
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
            var loser = responses.Single(r => r.StatusCode != HttpStatusCode.OK);
            // Thua trong khe đua → xmin (concurrency_conflict); đến sau khi bên kia đã lưu → sai luồng. Cả hai đều 409.
            (await ShouldBeProblemAsync(loser, HttpStatusCode.Conflict)).GetProperty("code").GetString()
                .ShouldBeOneOf(_concurrencyConflict, _invalidTransition);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.Confirmed);
    }

    // ── Phân quyền: chỉ Admin ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("confirm")]
    [InlineData("complete")]
    [InlineData("cancel")]
    public async Task Actions_return_401_without_token_and_403_for_a_customer_even_for_own_order(string action)
    {
        var (customer, _) = await CreateCustomerAsync();
        var orderId = await SeedOrderInStatusAsync(customer, OrderStatus.New);
        var url = $"{_adminOrders}/{orderId}/{action}";

        using var anonymous = fixture.Api.CreateClient();
        using (var response = await anonymous.PostAsync(url, null, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        }

        using var owner = ClientWithRole(AppRoles.Customer, customer);
        using (var response = await owner.PostAsync(url, null, _ct))
        {
            await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        }

        (await StatusInDbAsync(orderId)).ShouldBe(OrderStatus.New);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

    private static string VietnameseAction(string action) => action switch
    {
        "confirm" => "xác nhận",
        "complete" => "hoàn thành",
        "cancel" => "huỷ",
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    private static string VietnameseStatus(OrderStatus status) => status switch
    {
        OrderStatus.New => "Mới",
        OrderStatus.Confirmed => "Đã xác nhận",
        OrderStatus.Completed => "Hoàn thành",
        OrderStatus.Cancelled => "Đã huỷ",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static void ShouldHaveFlags(JsonElement order, bool canConfirm, bool canComplete, bool canCancel)
    {
        order.GetProperty("canConfirm").GetBoolean().ShouldBe(canConfirm, "canConfirm");
        order.GetProperty("canComplete").GetBoolean().ShouldBe(canComplete, "canComplete");
        order.GetProperty("canCancel").GetBoolean().ShouldBe(canCancel, "canCancel");
    }

    private async Task<JsonElement> PostOkAsync(HttpClient client, Guid orderId, string action)
    {
        using var response = await client.PostAsync($"{_adminOrders}/{orderId}/{action}", null, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(_ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
    }

    /// <summary>Đơn ở trạng thái cho trước, đi đúng đường chuyển trạng thái của Domain.</summary>
    private async Task<Guid> SeedOrderInStatusAsync(Guid customerId, OrderStatus status, decimal price = 100_000, int quantity = 1)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var category = Category.Create($"Chuyển trạng thái {Guid.NewGuid():N}");
        db.Categories.Add(category);
        var product = Product.Create($"Sản phẩm {Guid.NewGuid():N}", null, Money.Vnd(price), category.Id);
        db.Products.Add(product);
        var order = Order.Create(
            customerId,
            ShippingInfo.Create("Nguyễn Văn A", "0901234567", "12 Lê Lợi, Q.1, TP.HCM"),
            [OrderLine.From(product, quantity)]);
        switch (status)
        {
            case OrderStatus.Confirmed:
                order.Confirm(DateTimeOffset.UtcNow);
                break;
            case OrderStatus.Completed:
                order.Confirm(DateTimeOffset.UtcNow);
                order.Complete(DateTimeOffset.UtcNow);
                break;
            case OrderStatus.Cancelled:
                order.Cancel(DateTimeOffset.UtcNow);
                break;
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(_ct);
        return order.Id;
    }

    private async Task<OrderStatus> StatusInDbAsync(Guid orderId)
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, _ct)).Status;
    }

    private async Task<(Guid Id, string Email)> CreateCustomerAsync(string fullName = "Khách chuyển trạng thái")
    {
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"admin-transitions-{Guid.NewGuid():N}@test.local";
        var user = new AppUser { UserName = email, Email = email, FullName = fullName };
        (await users.CreateAsync(user)).Succeeded.ShouldBeTrue();
        return (user.Id, email);
    }

    private HttpClient AdminClient(WebApplicationFactory<Program>? host = null) =>
        ClientWithRole(AppRoles.Admin, Guid.CreateVersion7(), host);

    private HttpClient ClientWithRole(string role, Guid userId, WebApplicationFactory<Program>? host = null)
    {
        host ??= fixture.Api;
        var token = host.Services.GetRequiredService<ITokenService>()
            .CreateAccessToken(new AuthenticatedUser(userId, $"{role}@test.local", role, [role]));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return client;
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        return problem;
    }

    /// <summary>Host cùng DB/Redis nhưng <see cref="IOrderRepository"/> được bọc để chèn thao tác vào khe nạp → lưu.</summary>
    private WebApplicationFactory<Program> WithHookedOrderRepository() => fixture.Api.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            var original = services.Single(d => d.ServiceType == typeof(IOrderRepository)).ImplementationType!;
            services.AddScoped(original);
            services.AddSingleton<OrderLoadHook>();
            services.AddScoped<IOrderRepository>(sp => new HookedOrderRepository(
                (IOrderRepository)sp.GetRequiredService(original), sp.GetRequiredService<OrderLoadHook>()));
        }));

    private static OrderLoadHook Hook(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<OrderLoadHook>();

    /// <summary><see cref="AfterNextLoad"/> chạy MỘT lần ngay sau lần nạp đơn kế tiếp (trước khi handler lưu).</summary>
    private sealed class OrderLoadHook
    {
        private Func<Task>? _afterNextLoad;

        public Func<Task>? AfterNextLoad
        {
            get => Volatile.Read(ref _afterNextLoad);
            set => Volatile.Write(ref _afterNextLoad, value);
        }

        public Func<Task>? Take() => Interlocked.Exchange(ref _afterNextLoad, null);
    }

    private sealed class HookedOrderRepository(IOrderRepository inner, OrderLoadHook hook) : IOrderRepository
    {
        public async Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
        {
            var order = await inner.GetByIdAsync(id, cancellationToken);
            if (hook.Take() is { } afterLoad)
            {
                await afterLoad();
            }

            return order;
        }

        public void Add(Order order) => inner.Add(order);
    }
}
