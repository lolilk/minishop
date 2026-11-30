using System.Net;
using System.Text.Json;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// ApiExceptionHandler + ProblemDetails (RFC 9457) đi qua pipeline thật của Program.cs.
/// </summary>
public sealed class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string _problemJson = "application/problem+json";

    [Fact]
    public async Task Validation_failure_returns_400_rfc9457_with_camel_case_errors_per_field()
    {
        using var client = factory.CreateClient();
        var correlationId = Guid.NewGuid().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.Validation);
        request.Headers.Add("X-Correlation-Id", correlationId);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(_problemJson);
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("type").GetString().ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.1");
        problem.GetProperty("title").GetString().ShouldBe("Dữ liệu không hợp lệ");
        problem.GetProperty("status").GetInt32().ShouldBe(400);
        problem.GetProperty("instance").GetString().ShouldBe(ProbeEndpoints.Validation);
        problem.GetProperty("traceId").GetString().ShouldBe(correlationId);

        var errors = problem.GetProperty("errors");
        errors.EnumerateObject().Select(p => p.Name)
            .ShouldBe(["receiverName", "quantity", "shippingAddress.postalCode"], ignoreOrder: true);
        Messages(errors, "receiverName").ShouldBe(["Vui lòng nhập tên người nhận."]);
        Messages(errors, "quantity").ShouldBe(["Số lượng từ 1 đến 99."]);
        Messages(errors, "shippingAddress.postalCode").ShouldBe(["Vui lòng nhập mã bưu chính."]);
    }

    [Fact]
    public async Task Valid_message_passes_validation_behavior_and_reaches_handler()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.ValidationOk, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("handled");
    }

    [Fact]
    public async Task Not_found_exception_returns_404_problem()
    {
        var problem = await GetProblemAsync(ProbeEndpoints.NotFound, HttpStatusCode.NotFound);

        problem.GetProperty("title").GetString().ShouldBe("Không tìm thấy");
        problem.GetProperty("detail").GetString()!.ShouldContain("Product");
    }

    [Fact]
    public async Task Order_of_another_customer_returns_404_without_detail_or_code()
    {
        var problem = await GetProblemAsync(ProbeEndpoints.NotOwned, HttpStatusCode.NotFound);

        problem.GetProperty("title").GetString().ShouldBe("Không tìm thấy");
        problem.TryGetProperty("detail", out _).ShouldBeFalse();
        problem.TryGetProperty("code", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_order_transition_returns_409_with_code()
    {
        var problem = await GetProblemAsync(ProbeEndpoints.InvalidTransition, HttpStatusCode.Conflict);

        problem.GetProperty("code").GetString().ShouldBe("order.invalid_transition");
        problem.GetProperty("title").GetString().ShouldBe("Trạng thái đơn không cho phép thao tác này");
    }

    [Fact]
    public async Task Domain_rule_violation_returns_409_with_domain_code()
    {
        var problem = await GetProblemAsync(ProbeEndpoints.Domain, HttpStatusCode.Conflict);

        problem.GetProperty("code").GetString().ShouldBe("order.product_unavailable");
    }

    [Fact]
    public async Task Concurrency_conflict_returns_409_with_concurrency_code()
    {
        var problem = await GetProblemAsync(ProbeEndpoints.Concurrency, HttpStatusCode.Conflict);

        problem.GetProperty("code").GetString().ShouldBe("concurrency_conflict");
    }

    [Fact]
    public async Task Unhandled_exception_returns_500_problem_without_message_or_stack_trace_even_in_development()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.Unhandled, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(_problemJson);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("hunter2");
        body.ShouldNotContain(nameof(InvalidOperationException));
        body.ShouldNotContain(nameof(ProbeEndpoints));
    }

    [Fact]
    public async Task Unknown_route_returns_404_problem()
    {
        await GetProblemAsync("/api/v1/does-not-exist", HttpStatusCode.NotFound);
    }

    private async Task<JsonElement> GetProblemAsync(string path, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected);
        response.Content.Headers.ContentType!.MediaType.ShouldBe(_problemJson);
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("status").GetInt32().ShouldBe((int)expected);
        problem.GetProperty("type").GetString().ShouldNotBeNullOrWhiteSpace();
        problem.GetProperty("traceId").GetString().ShouldBe(response.Headers.GetValues("X-Correlation-Id").Single());
        return problem;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: TestContext.Current.CancellationToken);
        return document.RootElement.Clone();
    }

    private static string?[] Messages(JsonElement errors, string field) =>
        [.. errors.GetProperty(field).EnumerateArray().Select(e => e.GetString())];
}
