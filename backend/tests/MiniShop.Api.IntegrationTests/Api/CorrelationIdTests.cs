using MiniShop.Api.Middleware;

namespace MiniShop.Api.IntegrationTests.Api;

public sealed class CorrelationIdTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string _header = "X-Correlation-Id";

    [Fact]
    public async Task Valid_guid_from_client_is_echoed()
    {
        var id = Guid.NewGuid().ToString();

        var returned = await SendAsync(id);

        returned.ShouldBe(id);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef")]        // $request_id của nginx (32 hex)
    [InlineData("req-42_web.client:1")]                      // chữ/số + - _ . :
    [InlineData("A")]
    public async Task Safe_non_guid_value_from_client_is_echoed_verbatim(string id)
    {
        var returned = await SendAsync(id);

        returned.ShouldBe(id);
    }

    [Fact]
    public async Task Missing_header_gets_a_new_guid()
    {
        var first = await SendAsync(correlationId: null);
        var second = await SendAsync(correlationId: null);

        Guid.TryParse(first, out _).ShouldBeTrue();
        Guid.TryParse(second, out _).ShouldBeTrue();
        first.ShouldNotBe(second);
    }

    [Theory]
    [InlineData("attacker-controlled {value}")]              // khoảng trắng + ngoặc nhọn (chèn template log)
    [InlineData("fake\" level=Error msg=\"pwned")]           // giả field log
    [InlineData("<script>alert(1)</script>")]
    [InlineData("a,b")]                                      // nhiều giá trị gộp
    [InlineData("tiếng-việt")]                               // ngoài ASCII
    public async Task Unsafe_value_from_client_is_replaced_by_new_guid(string malicious)
    {
        var returned = await SendAsync(malicious);

        returned.ShouldNotBe(malicious);
        Guid.TryParse(returned, out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Too_long_value_is_replaced_by_new_guid()
    {
        var tooLong = new string('a', CorrelationIdMiddleware.MaxLength + 1);

        var returned = await SendAsync(tooLong);

        returned.ShouldNotBe(tooLong);
        Guid.TryParse(returned, out _).ShouldBeTrue();
        (await SendAsync(new string('a', CorrelationIdMiddleware.MaxLength))).ShouldBe(new string('a', CorrelationIdMiddleware.MaxLength));
    }

    [Fact]
    public async Task Multiple_header_values_are_replaced_by_new_guid()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.ValidationOk);
        request.Headers.Add(_header, ["first", "second"]);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Guid.TryParse(response.Headers.GetValues(_header).Single(), out _).ShouldBeTrue();
    }

    [Theory]
    [InlineData("line\nbreak")]
    [InlineData("line\rbreak")]
    [InlineData("tab\there")]
    [InlineData("")]
    public void Control_characters_and_empty_are_invalid(string value) =>
        CorrelationIdMiddleware.IsValid(value).ShouldBeFalse();

    [Fact]
    public async Task Header_survives_error_responses()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.Unhandled, TestContext.Current.CancellationToken);

        Guid.TryParse(response.Headers.GetValues(_header).Single(), out _).ShouldBeTrue();
    }

    private async Task<string> SendAsync(string? correlationId)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.ValidationOk);
        if (correlationId is not null)
        {
            request.Headers.TryAddWithoutValidation(_header, correlationId).ShouldBeTrue();
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.Headers.GetValues(_header).Single();
    }
}
