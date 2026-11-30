using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MiniShop.Api.Middleware;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// N5: sink Seq chỉ bật khi có <c>Seq:ServerUrl</c>. Có thì log của request (kèm <c>CorrelationId</c>) đi tới Seq; không
/// thì app chạy như cũ (mọi factory khác không đặt Seq:ServerUrl).
/// </summary>
public sealed class SeqLoggingTests(SeqApiFactory factory) : IClassFixture<SeqApiFactory>
{
    private const string _bearer = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJzZXEtbmV2ZXIifQ.c2VxLXNpZ25hdHVyZS1uZXZlcg";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Without_server_url_no_seq_sink_is_registered(string? serverUrl)
    {
        var configuration = Configuration(serverUrl, apiKey: "only-api-key-is-not-enough");

        ApiLogging.GetSeqServerUrl(configuration).ShouldBeNull();
    }

    [Theory]
    [InlineData("http://seq:5341", "http://seq:5341/")]
    [InlineData(" https://seq.example.com/ ", "https://seq.example.com/")]
    public void With_server_url_seq_sink_uses_it(string serverUrl, string expected)
    {
        ApiLogging.GetSeqServerUrl(Configuration(serverUrl)).ShouldBe(new Uri(expected));
    }

    [Theory]
    [InlineData("seq:5341")]
    [InlineData("not a url")]
    [InlineData("ftp://seq:21")]
    [InlineData("http://admin:secret-pass@seq:5341")]
    public void Invalid_server_url_fails_fast_without_echoing_the_value(string serverUrl)
    {
        var error = Should.Throw<InvalidOperationException>(() => ApiLogging.GetSeqServerUrl(Configuration(serverUrl)));

        error.Message.ShouldContain(ApiLogging.SeqServerUrlKey);
        error.Message.ShouldNotContain("secret-pass");
    }

    [Fact]
    public async Task Request_logs_reach_seq_with_correlation_id_and_without_tokens()
    {
        var correlationId = Guid.NewGuid().ToString();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ProbeEndpoints.NotFound}?access_token={_bearer}");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearer);

        using var response = await client.SendAsync(request, _ct);

        // Sink Seq gửi theo lô (mặc định 2 giây/lô) → chờ tới khi fake Seq nhận được dòng log request có correlation id.
        var batch = await factory.Seq.WaitForAsync(b => b.Contains(correlationId, StringComparison.Ordinal), _ct);
        batch.ShouldContain("\"CorrelationId\":\"" + correlationId + "\"");
        batch.ShouldContain("HTTP {RequestMethod} {RequestPath} responded {StatusCode}");
        foreach (var received in factory.Seq.Batches)
        {
            received.ShouldNotContain(_bearer);
        }

        factory.Seq.ApiKeys.ShouldAllBe(k => k == SeqApiFactory.ApiKey);
    }

    private static IConfiguration Configuration(string? serverUrl, string? apiKey = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [ApiLogging.SeqServerUrlKey] = serverUrl,
                [ApiLogging.SeqApiKeyKey] = apiKey,
            })
            .Build();
}

/// <summary>API trỏ <c>Seq:ServerUrl</c> vào <see cref="FakeSeqServer"/> (Kestrel thật trên 127.0.0.1, cổng ngẫu nhiên).</summary>
public sealed class SeqApiFactory : ApiFactory
{
    public const string ApiKey = "test-only-seq-api-key";

    public FakeSeqServer Seq { get; } = FakeSeqServer.Start();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting(ApiLogging.SeqServerUrlKey, Seq.BaseUrl);
        builder.UseSetting(ApiLogging.SeqApiKeyKey, ApiKey);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Seq.DisposeAsync();
    }
}

/// <summary>Giả endpoint ingest của Seq: nhận mọi POST (body CLEF), trả 201 như Seq thật.</summary>
public sealed class FakeSeqServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakeSeqServer(WebApplication app, string baseUrl)
    {
        _app = app;
        BaseUrl = baseUrl;
    }

    public string BaseUrl { get; }

    public ConcurrentQueue<string> Batches { get; } = new();

    public ConcurrentQueue<string> ApiKeys { get; } = new();

    public static FakeSeqServer Start()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        FakeSeqServer? server = null;
        app.MapPost("/{**path}", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            server!.Batches.Enqueue(await reader.ReadToEndAsync());
            server.ApiKeys.Enqueue(request.Headers["X-Seq-ApiKey"].ToString());
            return Results.Text("{\"MinimumLevelAccepted\":null}", "application/json", statusCode: StatusCodes.Status201Created);
        });
        app.StartAsync().GetAwaiter().GetResult();
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>()
            .Addresses.First();
        server = new FakeSeqServer(app, address);
        return server;
    }

    public async Task<string> WaitForAsync(Func<string, bool> predicate, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (Batches.FirstOrDefault(predicate) is { } match)
            {
                return match;
            }

            await Task.Delay(100, ct);
        }

        throw new TimeoutException($"Fake Seq không nhận được log mong đợi ({Batches.Count} lô).");
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
