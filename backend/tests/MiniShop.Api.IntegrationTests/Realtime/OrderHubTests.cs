using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.Realtime;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.IntegrationTests.Realtime;

/// <summary>
/// N8 qua host thật (in-memory, không DB/Redis): hub chỉ cho người đã đăng nhập, JWT qua query chỉ được nhận ở path hub,
/// và handler domain event đẩy đúng payload tới đúng chủ đơn qua WebSocket.
/// </summary>
public sealed class OrderHubTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string _negotiate = OrderHub.Path + "/negotiate?negotiateVersion=1";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Negotiate_without_token_is_401()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(_negotiate, content: null, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Negotiate_with_bearer_header_is_200_and_offers_websockets()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, _negotiate);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.For(Guid.CreateVersion7()));

        using var response = await client.SendAsync(request, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_ct));
        body.RootElement.GetProperty("connectionToken").GetString().ShouldNotBeNullOrEmpty();
        body.RootElement.GetProperty("availableTransports").EnumerateArray()
            .Select(t => t.GetProperty("transport").GetString()).ShouldContain("WebSockets");
    }

    [Fact]
    public async Task Negotiate_with_access_token_query_is_200()
    {
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(
            $"{_negotiate}&access_token={TestJwt.For(Guid.CreateVersion7())}", content: null, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Expired_access_token_in_query_is_401()
    {
        using var client = factory.CreateClient();
        var expired = TestJwt.For(Guid.CreateVersion7(), lifetime: TimeSpan.FromMinutes(-10));

        using var response = await client.PostAsync($"{_negotiate}&access_token={expired}", content: null, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Query_token_is_only_a_fallback_when_there_is_no_authorization_header()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"{_negotiate}&access_token={TestJwt.For(Guid.CreateVersion7())}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-jwt");

        using var response = await client.SendAsync(request, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // header (sai) thắng, không lén dùng query
    }

    [Fact]
    public async Task Access_token_query_is_ignored_outside_the_hub_path()
    {
        using var client = factory.CreateClient();
        var admin = TestJwt.For(Guid.CreateVersion7(), role: "Admin");

        using var viaQuery = await client.GetAsync($"/api/v1/admin/ping?access_token={admin}", _ct);
        using var viaHeader = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/ping");
        viaHeader.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
        using var withHeader = await client.SendAsync(viaHeader, _ct);

        viaQuery.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        withHeader.StatusCode.ShouldBe(HttpStatusCode.NoContent); // cùng token, đúng chỗ (header) thì hợp lệ
    }

    [Fact]
    public async Task Negotiate_preflight_from_the_frontend_origin_is_allowed_with_credentials()
    {
        // Khi SPA chạy khác origin (Cors:AllowedOrigins; dev = http://localhost:5173) thì negotiate là request CORS.
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, _negotiate);
        request.Headers.Add("Origin", "http://localhost:5173");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,x-requested-with,x-signalr-user-agent");

        using var response = await client.SendAsync(request, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe(["http://localhost:5173"]);
        response.Headers.GetValues("Access-Control-Allow-Credentials").ShouldBe(["true"]);
    }

    [Fact]
    public async Task Hub_exposes_no_method_for_clients_to_call()
    {
        using var timeout = Timeout();
        await using var connection = await HubWireClient.ConnectAsync(
            factory.Server, TestJwt.For(Guid.CreateVersion7()), timeout.Token);

        connection.ProbeCompletion.GetProperty("error").GetString().ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Status_change_is_pushed_over_websocket_only_to_the_order_owner()
    {
        using var timeout = Timeout();
        var owner = Guid.CreateVersion7();
        var someoneElse = Guid.CreateVersion7();
        await using var ownerTab = await HubWireClient.ConnectAsync(factory.Server, TestJwt.For(owner), timeout.Token);
        await using var otherTab = await HubWireClient.ConnectAsync(factory.Server, TestJwt.For(someoneElse), timeout.Token);
        var otherOrder = Guid.CreateVersion7();
        var ownOrder = Guid.CreateVersion7();
        var at = new DateTimeOffset(2026, 11, 22, 8, 30, 0, TimeSpan.Zero);

        // Như dispatcher sau commit: resolve handler đã đăng ký trong host thật (kiểm luôn việc đăng ký).
        using (var scope = factory.Services.CreateScope())
        {
            var notifier = scope.ServiceProvider.GetServices<IDomainEventHandler<OrderStatusChanged>>()
                .OfType<OrderStatusChangedNotifier>().ShouldHaveSingleItem();
            await notifier.HandleAsync(new OrderStatusChanged(otherOrder, someoneElse, OrderStatus.Cancelled, at), timeout.Token);
            await notifier.HandleAsync(new OrderStatusChanged(ownOrder, owner, OrderStatus.Confirmed, at), timeout.Token);
        }

        // Message đầu tiên chủ đơn nhận là của chính đơn mình — event của người khác không tới đây.
        var pushed = await ownerTab.ReceiveInvocationAsync(timeout.Token);
        pushed.GetProperty("target").GetString().ShouldBe("OrderStatusChanged");
        var payload = pushed.GetProperty("arguments").EnumerateArray().ShouldHaveSingleItem();
        payload.EnumerateObject().Select(p => p.Name).ShouldBe(["orderId", "status", "occurredAt"]);
        payload.GetProperty("orderId").GetGuid().ShouldBe(ownOrder);
        payload.GetProperty("status").GetString().ShouldBe("Confirmed");
        payload.GetProperty("occurredAt").GetDateTimeOffset().ShouldBe(at);

        var other = await otherTab.ReceiveInvocationAsync(timeout.Token);
        other.GetProperty("arguments")[0].GetProperty("orderId").GetGuid().ShouldBe(otherOrder);
    }

    [Fact]
    public async Task Hub_endpoints_stay_out_of_the_openapi_document()
    {
        using var client = factory.CreateClient();

        var json = await client.GetStringAsync("/openapi/v1.json", _ct);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name)
            .ShouldNotContain(path => path.StartsWith(RealtimeExtensions.HubsPrefix, StringComparison.Ordinal));
    }

    private CancellationTokenSource Timeout()
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        return cts;
    }
}
