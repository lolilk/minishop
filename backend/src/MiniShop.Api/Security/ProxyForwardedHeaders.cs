using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace MiniShop.Api.Security;

/// <summary>
/// Reverse proxy được tin để đọc <c>X-Forwarded-For</c>/<c>X-Forwarded-Proto</c> (mục <c>ForwardedHeaders</c>).
/// Biến môi trường: <c>ForwardedHeaders__KnownNetworks__0=172.28.0.0/16</c> (CIDR, phần host = 0),
/// <c>ForwardedHeaders__KnownProxies__0=10.0.0.5</c> (IP đơn).
/// </summary>
/// <remarks>
/// Không cấu hình gì = chỉ tin loopback (mặc định của ASP.NET Core: <c>127.0.0.0/8</c>, <c>::1</c>): request đến thẳng
/// từ máy khác mà tự gửi <c>X-Forwarded-For</c> thì header bị bỏ qua, không giả được IP để né rate limit.
/// </remarks>
public sealed class TrustedProxyOptions
{
    public const string SectionName = "ForwardedHeaders";

    public string[] KnownNetworks { get; init; } = [];

    public string[] KnownProxies { get; init; } = [];

    /// <summary>
    /// CIDR chặt: có <c>/prefix</c> và phần host = 0. <c>172.28.0.5/16</c> bị từ chối (không đoán người cấu hình
    /// muốn cả mạng hay chỉ một máy).
    /// </summary>
    internal static bool IsValidNetwork(string? network) => TryParseNetwork(network, out _);

    internal static bool TryParseNetwork(string? network, out System.Net.IPNetwork parsed)
    {
        parsed = default;
        var value = network?.Trim();
        var slash = value?.IndexOf('/', StringComparison.Ordinal) ?? -1;
        return slash > 0
               && IPAddress.TryParse(value.AsSpan(0, slash), out var address)
               && System.Net.IPNetwork.TryParse(value, out parsed)
               && parsed.BaseAddress.Equals(address);
    }

    internal static bool IsValidProxy(string? proxy) =>
        IPAddress.TryParse(proxy?.Trim(), out _);
}

internal static class ProxyForwardedHeaders
{
    /// <summary>
    /// API chạy sau nginx (T6.4): nginx GHI ĐÈ <c>X-Forwarded-For $remote_addr</c> và đặt <c>X-Forwarded-Proto</c>.
    /// <c>ForwardLimit = 1</c>: chỉ lấy đúng 1 hop do proxy tin cậy thêm vào (giá trị cuối), phần client tự nối phía
    /// trước bị bỏ. Cấu hình sai định dạng → app dừng lúc khởi động.
    /// </summary>
    public static IServiceCollection AddProxyForwardedHeaders(this IServiceCollection services)
    {
        services.AddOptions<TrustedProxyOptions>()
            .BindConfiguration(TrustedProxyOptions.SectionName)
            .Validate(
                options => options.KnownNetworks.All(TrustedProxyOptions.IsValidNetwork)
                           && options.KnownProxies.All(TrustedProxyOptions.IsValidProxy),
                "ForwardedHeaders: KnownNetworks phải là CIDR hợp lệ với phần host = 0 (vd. 172.28.0.0/16), "
                + "KnownProxies phải là địa chỉ IP.")
            .ValidateOnStart();

        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<TrustedProxyOptions>>((forwarded, trusted) =>
            {
                forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                forwarded.ForwardLimit = 1;
                // Giữ mặc định loopback, cộng thêm proxy trong cấu hình. Giá trị sai đã bị Validate ở trên chặn.
                foreach (var network in trusted.Value.KnownNetworks)
                {
                    if (TrustedProxyOptions.TryParseNetwork(network, out var parsed))
                    {
                        forwarded.KnownIPNetworks.Add(parsed);
                    }
                }

                foreach (var proxy in trusted.Value.KnownProxies)
                {
                    if (IPAddress.TryParse(proxy.Trim(), out var parsed))
                    {
                        forwarded.KnownProxies.Add(parsed);
                    }
                }
            });

        return services;
    }
}
