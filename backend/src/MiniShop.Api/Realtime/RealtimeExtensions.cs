using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Net.Http.Headers;
using MiniShop.Application;

namespace MiniShop.Api.Realtime;

/// <summary>Đăng ký và map SignalR (N8).</summary>
internal static class RealtimeExtensions
{
    /// <summary>Mọi hub nằm dưới tiền tố này — và CHỈ ở đây JwtBearer mới đọc token từ query string.</summary>
    public const string HubsPrefix = "/api/v1/hubs";

    /// <summary>Tên tham số query mà client SignalR JS gửi token khi dùng WebSocket/SSE (<c>accessTokenFactory</c>).</summary>
    public const string AccessTokenQueryKey = "access_token";

    /// <summary>
    /// SignalR (JSON protocol, enum dạng chuỗi), <see cref="SubjectUserIdProvider"/>, JwtBearer đọc token từ query cho
    /// hub, và handler domain event của Api (<see cref="OrderStatusChangedNotifier"/>).
    /// </summary>
    public static IServiceCollection AddRealtime(this IServiceCollection services)
    {
        services.AddSignalR()
            .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();

        // Infrastructure đã cấu hình JwtBearer (khoá, issuer, audience); ở đây chỉ gắn thêm event đọc token cho hub.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(ReadAccessTokenFromQueryForHubs);

        services.AddDomainEventHandlers(AssemblyReference.Assembly);
        return services;
    }

    /// <summary>Hub chỉ cho người đã đăng nhập; đứng ngoài OpenAPI (endpoint SignalR không có MethodInfo).</summary>
    public static IEndpointRouteBuilder MapRealtimeHubs(this IEndpointRouteBuilder app)
    {
        app.MapHub<OrderHub>(OrderHub.Path).RequireAuthorization();
        return app;
    }

    /// <summary>
    /// Trình duyệt không gắn được header <c>Authorization</c> vào WebSocket/EventSource, nên client SignalR gửi JWT trong
    /// query <c>?access_token=</c>. Chỉ nhận cách này khi path thuộc <see cref="HubsPrefix"/> và request KHÔNG có header
    /// Authorization: các endpoint REST vẫn chỉ nhận header (URL có token dễ lọt vào log, lịch sử, header Referer).
    /// </summary>
    internal static void ReadAccessTokenFromQueryForHubs(JwtBearerOptions bearer)
    {
        bearer.Events ??= new JwtBearerEvents();
        var previous = bearer.Events.OnMessageReceived;
        bearer.Events.OnMessageReceived = async context =>
        {
            await previous(context);

            var request = context.Request;
            if (string.IsNullOrEmpty(context.Token)
                && request.Path.StartsWithSegments(HubsPrefix, StringComparison.OrdinalIgnoreCase)
                && !request.Headers.ContainsKey(HeaderNames.Authorization)
                && request.Query.TryGetValue(AccessTokenQueryKey, out var token)
                && token.Count == 1
                && !string.IsNullOrEmpty(token[0]))
            {
                context.Token = token[0];
            }
        };
    }
}
