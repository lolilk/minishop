using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Security;

/// <summary>
/// TestServer không có kết nối TCP (RemoteIpAddress = null). Middleware chỉ có trong test này đặt IP "kết nối" từ header
/// <see cref="Header"/>, chạy TRƯỚC toàn bộ pipeline của Program.cs — giống Kestrel thấy IP của nginx hoặc của client.
/// </summary>
internal sealed class SimulatedRemoteIp : IStartupFilter
{
    public const string Header = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(Header, out var value))
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(value.ToString());
                context.Request.Headers.Remove(Header);
            }

            return nextMiddleware(context);
        });
        next(app);
    };
}

/// <summary>Host không cấu hình <c>ForwardedHeaders</c>: chỉ tin loopback.</summary>
public class DefaultProxyApiFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("RateLimiting:Login:PermitLimit", "2");
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, SimulatedRemoteIp>());
    }
}

/// <summary>Host tin mạng proxy <c>10.0.0.0/8</c> (như compose tin subnet <c>172.28.0.0/16</c>) và proxy đơn 192.168.50.1.</summary>
public sealed class TrustedProxyApiFactory : DefaultProxyApiFactory
{
    public const string ProxyIp = "10.0.0.5";
    public const string SingleProxyIp = "192.168.50.1";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/8");
        builder.UseSetting("ForwardedHeaders:KnownProxies:0", SingleProxyIp);
    }
}

/// <summary>
/// T6.2: sau nginx, rate limit và log phải thấy IP client thật (từ <c>X-Forwarded-For</c> của proxy TIN CẬY); request từ
/// nguồn khác tự gửi <c>X-Forwarded-For</c> thì header bị bỏ qua (không giả IP để né rate limit).
/// </summary>
public sealed class TrustedProxyForwardedHeadersTests(TrustedProxyApiFactory factory) : IClassFixture<TrustedProxyApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(TrustedProxyApiFactory.ProxyIp)]
    [InlineData(TrustedProxyApiFactory.SingleProxyIp)]
    [InlineData("::ffff:10.0.0.5")] // Kestrel nghe [::] thấy IPv4 dạng mapped
    public async Task Trusted_proxy_forwards_client_ip_and_scheme(string proxyIp)
    {
        var client = await ProbeAsync(factory, proxyIp, forwardedFor: "203.0.113.7", forwardedProto: "https");

        client.RemoteIp.ShouldBe("203.0.113.7");
        client.Scheme.ShouldBe("https");
    }

    [Fact]
    public async Task Only_the_last_hop_is_trusted_so_a_client_cannot_prepend_a_fake_ip()
    {
        var client = await ProbeAsync(factory, TrustedProxyApiFactory.ProxyIp, forwardedFor: "1.2.3.4, 203.0.113.8");

        client.RemoteIp.ShouldBe("203.0.113.8");
    }

    [Fact]
    public async Task Untrusted_source_cannot_spoof_ip_or_scheme()
    {
        var client = await ProbeAsync(factory, "198.51.100.20", forwardedFor: "203.0.113.9", forwardedProto: "https");

        client.RemoteIp.ShouldBe("198.51.100.20");
        client.Scheme.ShouldBe("http");
    }

    [Fact]
    public async Task Login_rate_limit_through_the_proxy_is_per_client_ip_not_shared_by_the_proxy()
    {
        using var http = factory.CreateClient();

        (await LoginAsync(http, TrustedProxyApiFactory.ProxyIp, "203.0.113.10")).ShouldBe(HttpStatusCode.BadRequest);
        (await LoginAsync(http, TrustedProxyApiFactory.ProxyIp, "203.0.113.10")).ShouldBe(HttpStatusCode.BadRequest);
        (await LoginAsync(http, TrustedProxyApiFactory.ProxyIp, "203.0.113.10")).ShouldBe(HttpStatusCode.TooManyRequests);

        // Client khác sau CÙNG proxy có bucket riêng.
        (await LoginAsync(http, TrustedProxyApiFactory.ProxyIp, "203.0.113.11")).ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Login_rate_limit_from_untrusted_source_ignores_x_forwarded_for()
    {
        using var http = factory.CreateClient();
        const string attacker = "198.51.100.30";

        (await LoginAsync(http, attacker, "203.0.113.20")).ShouldBe(HttpStatusCode.BadRequest);
        (await LoginAsync(http, attacker, "203.0.113.21")).ShouldBe(HttpStatusCode.BadRequest);
        // Đổi X-Forwarded-For mỗi lần không giúp né: vẫn chung bucket của IP kết nối.
        (await LoginAsync(http, attacker, "203.0.113.22")).ShouldBe(HttpStatusCode.TooManyRequests);
    }

    internal static async Task<ClientResponse> ProbeAsync(
        ApiFactory factory, string remoteIp, string forwardedFor, string? forwardedProto = null)
    {
        using var http = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.Client);
        request.Headers.Add(SimulatedRemoteIp.Header, remoteIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (forwardedProto is not null)
        {
            request.Headers.Add("X-Forwarded-Proto", forwardedProto);
        }

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>(TestContext.Current.CancellationToken))!;
    }

    private async Task<HttpStatusCode> LoginAsync(HttpClient http, string remoteIp, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "", password = "" }), // 400 ở validator, không cần DB
        };
        request.Headers.Add(SimulatedRemoteIp.Header, remoteIp);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        using var response = await http.SendAsync(request, _ct);
        return response.StatusCode;
    }
}

/// <summary>Không cấu hình proxy → mặc định an toàn: chỉ loopback được tin.</summary>
public sealed class DefaultForwardedHeadersTests(DefaultProxyApiFactory factory) : IClassFixture<DefaultProxyApiFactory>
{
    [Theory]
    [InlineData("172.28.0.3")]   // IP nginx trong compose nhưng chưa khai báo KnownNetworks
    [InlineData("198.51.100.40")]
    public async Task Without_configuration_forwarded_headers_from_other_hosts_are_ignored(string remoteIp)
    {
        var client = await TrustedProxyForwardedHeadersTests.ProbeAsync(factory, remoteIp, forwardedFor: "203.0.113.30", forwardedProto: "https");

        client.RemoteIp.ShouldBe(remoteIp);
        client.Scheme.ShouldBe("http");
    }

    [Fact]
    public async Task Without_configuration_loopback_proxy_is_still_trusted()
    {
        var client = await TrustedProxyForwardedHeadersTests.ProbeAsync(factory, "127.0.0.1", forwardedFor: "203.0.113.31");

        client.RemoteIp.ShouldBe("203.0.113.31");
    }
}

/// <summary>Cấu hình proxy sai định dạng → app dừng ngay lúc khởi động.</summary>
public sealed class ForwardedHeadersConfigurationTests
{
    [Theory]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "172.28.0.0")]      // thiếu /prefix
    [InlineData("ForwardedHeaders:KnownNetworks:0", "172.28.0.5/16")]   // phần host khác 0
    [InlineData("ForwardedHeaders:KnownNetworks:0", "not-a-network")]
    [InlineData("ForwardedHeaders:KnownProxies:0", "nginx")]            // tên host, không phải IP
    public async Task App_refuses_to_start_with_malformed_proxy_configuration(string key, string value)
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?> { [key] = value });

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("ForwardedHeaders");
    }

    [Fact]
    public async Task App_starts_with_the_compose_network()
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?>
        {
            ["ForwardedHeaders:KnownNetworks:0"] = "172.28.0.0/16",
        });

        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
