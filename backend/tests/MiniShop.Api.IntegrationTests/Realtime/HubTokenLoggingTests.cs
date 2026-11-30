using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Api;
using Serilog.Core;
using Serilog.Events;

namespace MiniShop.Api.IntegrationTests.Realtime;

/// <summary>Host bật log Microsoft.AspNetCore ở mức Debug (như khi gỡ lỗi) và bắt mọi log event.</summary>
public sealed class VerboseLogCaptureApiFactory : ApiFactory
{
    public CapturingSink Sink { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Serilog:MinimumLevel:Default", "Debug");
        builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore", "Debug");
        builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(Sink));
    }
}

/// <summary>
/// N8 — JWT trong <c>?access_token=</c> (WebSocket của SignalR) không bao giờ lọt vào log, kể cả khi bật log
/// Microsoft.AspNetCore mức Debug (log "Request starting …" của hosting in cả query string).
/// </summary>
public sealed class HubTokenLoggingTests(VerboseLogCaptureApiFactory factory) : IClassFixture<VerboseLogCaptureApiFactory>
{
    [Fact]
    public async Task Access_token_in_query_is_never_logged()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = TestJwt.For(Guid.CreateVersion7());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));

        using (var client = factory.CreateClient())
        {
            using var negotiate = await client.PostAsync(
                $"/api/v1/hubs/orders/negotiate?negotiateVersion=1&access_token={token}", content: null, ct);
            negotiate.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        }

        await using (await HubWireClient.ConnectAsync(factory.Server, token, timeout.Token))
        {
            // mở rồi đóng kết nối WebSocket thật (token chỉ ở query)
        }

        // Log Debug của ASP.NET Core thật sự được bật (test không xanh "nhờ" không có log nào).
        factory.Sink.Events.ShouldContain(e => e.Level == LogEventLevel.Debug
            && e.Properties.ContainsKey("SourceContext")
            && e.Properties["SourceContext"].ToString().Contains("Microsoft.AspNetCore", StringComparison.Ordinal));

        // Chữ ký là phần cuối của JWT: thấy nó trong log = đã lộ token dùng được.
        var signature = token[(token.LastIndexOf('.') + 1)..];
        foreach (var logEvent in factory.Sink.Events)
        {
            var text = logEvent.RenderMessage(CultureInfo.InvariantCulture) + " "
                + string.Join(" ", logEvent.Properties.Select(p => p.Key + "=" + p.Value)) + " " + logEvent.Exception;
            text.ShouldNotContain(signature, Case.Sensitive, $"Log '{logEvent.MessageTemplate.Text}' chứa access token.");
        }
    }
}
