using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>Bắt mọi log event của Serilog (Program.cs đọc sink từ DI qua <c>ReadFrom.Services</c>).</summary>
public sealed class CapturingSink : ILogEventSink
{
    public ConcurrentQueue<LogEvent> Events { get; } = new();

    public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
}

public sealed class LogCaptureApiFactory : ApiFactory
{
    public CapturingSink Sink { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(Sink));
    }
}

/// <summary>
/// Dòng log request của Serilog phải ghi status THẬT client nhận. Trước đây RequestLogging nằm trong exception
/// handler nên thấy exception bay qua và luôn ghi "responded 500" mức Error, dù client nhận 401/404/409.
/// </summary>
public sealed class RequestLoggingTests(LogCaptureApiFactory factory) : IClassFixture<LogCaptureApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("POST", "/api/v1/auth/refresh", 401)]   // AuthenticationFailedException → 401
    [InlineData("GET", ProbeEndpoints.NotFound, 404)]   // NotFoundException → 404
    [InlineData("GET", ProbeEndpoints.Domain, 409)]     // DomainException → 409
    [InlineData("GET", "/api/v1/admin/ping", 401)]      // challenge của JwtBearer
    public async Task Handled_errors_are_logged_with_the_status_the_client_received(string method, string path, int status)
    {
        var request = await SendAsync(method, path, status);

        request.Level.ShouldBe(LogEventLevel.Information);
        ((ScalarValue)request.Properties["StatusCode"]).Value.ShouldBe(status);
    }

    [Fact]
    public async Task Unhandled_exception_is_still_logged_as_500_error()
    {
        var request = await SendAsync("GET", ProbeEndpoints.Unhandled, 500);

        request.Level.ShouldBe(LogEventLevel.Error);
        ((ScalarValue)request.Properties["StatusCode"]).Value.ShouldBe(500);
    }

    /// <summary>Gửi request với correlation id riêng, trả về đúng dòng log request của nó.</summary>
    private async Task<LogEvent> SendAsync(string method, string path, int expectedStatus)
    {
        using var client = factory.CreateClient();
        var correlationId = Guid.NewGuid().ToString();
        using var message = new HttpRequestMessage(new HttpMethod(method), path);
        message.Headers.Add("X-Correlation-Id", correlationId);

        using var response = await client.SendAsync(message, _ct);
        ((int)response.StatusCode).ShouldBe(expectedStatus);

        // RequestLogging ghi sau khi response hoàn tất; chờ ngắn để event tới sink.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var match = factory.Sink.Events.FirstOrDefault(e =>
                e.MessageTemplate.Text.StartsWith("HTTP ", StringComparison.Ordinal)
                && e.Properties.TryGetValue("CorrelationId", out var id)
                && ((ScalarValue)id).Value?.ToString() == correlationId);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(20, _ct);
        }

        throw new TimeoutException($"Không thấy dòng log request cho {method} {path}. Sink có {factory.Sink.Events.Count} event: " + string.Join(" | ", factory.Sink.Events.Take(5).Select(e => e.MessageTemplate.Text + string.Join(",", e.Properties.Keys))));
    }
}
