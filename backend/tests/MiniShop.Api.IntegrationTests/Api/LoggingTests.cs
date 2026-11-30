using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using MiniShop.Api.Middleware;
using Serilog.Events;
using Serilog.Parsing;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// T6.1: mọi log trong một request mang <c>CorrelationId</c> của request đó; không log mật khẩu, token, cookie; định dạng
/// console và mức log request.
/// </summary>
public sealed class LoggingTests(LogCaptureApiFactory factory) : IClassFixture<LogCaptureApiFactory>
{
    private const string _password = "BodyP@ssw0rd-never-logged";
    private const string _queryPassword = "QueryP@ssw0rd-never-logged";
    private const string _bearer = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJuZXZlci1sb2dnZWQifQ.c2lnbmF0dXJlLW5ldmVyLWxvZ2dlZA";
    private const string _refreshCookie = "refresh-cookie-value-never-logged";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Application_logs_inside_a_request_carry_its_correlation_id()
    {
        var correlationId = Guid.NewGuid().ToString();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.Domain);
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);

        using var response = await client.SendAsync(request, _ct);

        // ApiExceptionHandler (ILogger<T> → Serilog) ghi Warning; dòng log request ghi sau khi response xong.
        var handled = await WaitForAsync(e => e.MessageTemplate.Text.StartsWith("Request failed", StringComparison.Ordinal)
                                               && HasCorrelationId(e, correlationId));
        handled.Level.ShouldBe(LogEventLevel.Warning);
        await WaitForAsync(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal) && HasCorrelationId(e, correlationId));
    }

    [Fact]
    public async Task Passwords_tokens_and_cookies_are_never_logged()
    {
        var correlationId = Guid.NewGuid().ToString();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ProbeEndpoints.Unhandled}?password={_queryPassword}")
        {
            Content = new StringContent($$"""{"email":"a@b.vn","password":"{{_password}}"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearer);
        request.Headers.Add("Cookie", $"minishop_refresh={_refreshCookie}");

        using var response = await client.SendAsync(request, _ct);
        await WaitForAsync(e => e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal) && HasCorrelationId(e, correlationId));

        string[] secrets = [_password, _queryPassword, _bearer, _refreshCookie];
        foreach (var logEvent in factory.Sink.Events)
        {
            var text = logEvent.RenderMessage(CultureInfo.InvariantCulture) + " "
                + string.Join(" ", logEvent.Properties.Select(p => p.Key + "=" + p.Value)) + " "
                + logEvent.Exception;
            foreach (var secret in secrets)
            {
                text.ShouldNotContain(secret, Case.Sensitive, $"Log '{logEvent.MessageTemplate.Text}' chứa dữ liệu nhạy cảm.");
            }
        }
    }

    [Theory]
    [InlineData("Json", null, true)]
    [InlineData("json", "false", true)]
    [InlineData("Text", "true", false)]          // ghi đè tường minh thắng phát hiện container
    [InlineData(null, "true", true)]             // image .NET đặt DOTNET_RUNNING_IN_CONTAINER=true
    [InlineData("", "true", true)]
    [InlineData(null, null, false)]              // dev trên host → text dễ đọc
    public void Console_format_is_json_in_containers_unless_overridden(string? format, string? inContainer, bool expectedJson)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ApiLogging.ConsoleFormatKey] = format,
                ["DOTNET_RUNNING_IN_CONTAINER"] = inContainer,
            })
            .Build();

        ApiLogging.UseJson(configuration).ShouldBe(expectedJson);
    }

    [Theory]
    [InlineData("Json")]
    [InlineData("Text")]
    public void Console_output_carries_the_correlation_id(string format)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiLogging.ConsoleFormatKey] = format })
            .Build();
        var correlationId = Guid.NewGuid().ToString();
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            exception: null,
            new MessageTemplateParser().Parse("Order {OrderCode} placed"),
            [
                new LogEventProperty("OrderCode", new ScalarValue("ORD-1")),
                new LogEventProperty(CorrelationIdMiddleware.LogProperty, new ScalarValue(correlationId)),
            ]);
        using var output = new StringWriter(CultureInfo.InvariantCulture);

        ApiLogging.CreateConsoleFormatter(configuration).Format(logEvent, output);

        var line = output.ToString();
        if (format == "Json")
        {
            // Mỗi event một dòng JSON (CLEF): property có cấu trúc, message đã render.
            var json = JsonDocument.Parse(line).RootElement;
            json.GetProperty("CorrelationId").GetString().ShouldBe(correlationId);
            json.GetProperty("OrderCode").GetString().ShouldBe("ORD-1");
            json.GetProperty("@m").GetString().ShouldBe("Order \"ORD-1\" placed");
        }
        else
        {
            line.ShouldContain($"INF] {correlationId} ");
            line.ShouldContain("Order ORD-1 placed");      // {Message:lj}: chuỗi không bọc nháy
        }
    }

    [Theory]
    [InlineData("/health", 200, LogEventLevel.Debug)]
    [InlineData("/health/live", 200, LogEventLevel.Debug)]
    [InlineData("/health/ready", 503, LogEventLevel.Error)]
    [InlineData("/api/v1/products", 200, LogEventLevel.Information)]
    [InlineData("/api/v1/products", 404, LogEventLevel.Information)]
    [InlineData("/healthz", 200, LogEventLevel.Information)]     // chỉ đúng đoạn /health
    [InlineData("/api/v1/orders", 500, LogEventLevel.Error)]
    public void Request_log_level_quiets_successful_health_checks(string path, int status, LogEventLevel expected)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;

        ApiLogging.GetRequestLevel(context, 1, exception: null).ShouldBe(expected);
    }

    [Fact]
    public void Request_log_level_is_error_when_an_exception_escaped()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/health";

        ApiLogging.GetRequestLevel(context, 1, new InvalidOperationException()).ShouldBe(LogEventLevel.Error);
    }

    private static bool HasCorrelationId(LogEvent logEvent, string correlationId) =>
        logEvent.Properties.TryGetValue(CorrelationIdMiddleware.LogProperty, out var id)
        && ((ScalarValue)id).Value?.ToString() == correlationId;

    private async Task<LogEvent> WaitForAsync(Func<LogEvent, bool> predicate)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (factory.Sink.Events.FirstOrDefault(predicate) is { } match)
            {
                return match;
            }

            await Task.Delay(20, _ct);
        }

        throw new TimeoutException($"Không thấy log mong đợi. Sink có {factory.Sink.Events.Count} event.");
    }
}
