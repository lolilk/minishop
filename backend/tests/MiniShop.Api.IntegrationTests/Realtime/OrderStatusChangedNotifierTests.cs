using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniShop.Api.Realtime;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.IntegrationTests.Realtime;

/// <summary>N8 — handler đẩy SignalR, với <c>IHubContext</c> giả (không cần server, DB hay Docker).</summary>
public sealed class OrderStatusChangedNotifierTests
{
    private static readonly DateTimeOffset _at = new(2026, 11, 22, 8, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Sends_the_new_status_only_to_the_order_owner()
    {
        var hub = new RecordingHubContext();
        var customerId = Guid.CreateVersion7();
        var orderId = Guid.CreateVersion7();

        await new OrderStatusChangedNotifier(hub)
            .HandleAsync(new OrderStatusChanged(orderId, customerId, OrderStatus.Confirmed, _at), CancellationToken.None);

        var (user, message) = hub.Clients.Sent.ShouldHaveSingleItem();
        user.ShouldBe(customerId.ToString()); // = claim "sub" trong JWT
        message.ShouldBe(new OrderStatusChangedMessage(orderId, OrderStatus.Confirmed, _at));
    }

    [Fact]
    public void Payload_serializes_to_the_contract_shape_camel_case_with_enum_as_string()
    {
        // Dùng đúng JsonHubProtocolOptions mà AddRealtime() cấu hình cho SignalR.
        using var provider = new ServiceCollection().AddLogging().AddRealtime().BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<JsonHubProtocolOptions>>().Value.PayloadSerializerOptions;
        var orderId = Guid.CreateVersion7();

        var json = JsonSerializer.SerializeToElement(new OrderStatusChangedMessage(orderId, OrderStatus.Cancelled, _at), options);

        json.EnumerateObject().Select(p => p.Name).ShouldBe(["orderId", "status", "occurredAt"]);
        json.GetProperty("orderId").GetGuid().ShouldBe(orderId);
        json.GetProperty("status").GetString().ShouldBe("Cancelled");
        json.GetProperty("occurredAt").GetDateTimeOffset().ShouldBe(_at);
    }

    /// <summary>Chỉ cài phần notifier dùng (<c>Clients.User</c>); phần khác ném để lộ ngay nếu handler gửi rộng hơn.</summary>
    private sealed class RecordingHubContext : IHubContext<OrderHub, IOrderClient>
    {
        public RecordingClients Clients { get; } = new();

        IHubClients<IOrderClient> IHubContext<OrderHub, IOrderClient>.Clients => Clients;

        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class RecordingClients : IHubClients<IOrderClient>
    {
        public List<(string User, OrderStatusChangedMessage Message)> Sent { get; } = [];

        public IOrderClient All => throw new NotSupportedException();

        public IOrderClient User(string userId) => new Recorder(this, userId);

        public IOrderClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IOrderClient Client(string connectionId) => throw new NotSupportedException();

        public IOrderClient Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IOrderClient Group(string groupName) => throw new NotSupportedException();

        public IOrderClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
            throw new NotSupportedException();

        public IOrderClient Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IOrderClient Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();

        private sealed class Recorder(RecordingClients owner, string userId) : IOrderClient
        {
            public Task OrderStatusChanged(OrderStatusChangedMessage message)
            {
                owner.Sent.Add((userId, message));
                return Task.CompletedTask;
            }
        }
    }
}
