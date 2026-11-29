using Mediator;
using MiniShop.Api;
using MiniShop.Application;
using MiniShop.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMediator((MediatorOptions o) =>
{
    o.ServiceLifetime = ServiceLifetime.Scoped;
    o.Assemblies = [typeof(GetProductsQuery)];
    o.PipelineBehaviors = [typeof(ValidationBehavior<,>)];
});
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();            // /openapi/v1.json
    app.MapScalarApiReference(); // /scalar
}

var api = app.MapGroup("/api/v1");
api.MapGet("/products", async (string? search, int? page, int? pageSize, ISender sender, CancellationToken ct) =>
    TypedResults.Ok(await sender.Send(new GetProductsQuery(search, page ?? 1, pageSize ?? 12), ct)));
api.MapGet("/orders", async (ISender sender, CancellationToken ct) =>
    TypedResults.Ok(await sender.Send(new GetOrdersQuery(), ct)));
api.MapPost("/orders/{id:guid}/cancel", async (Guid id, ISender sender, CancellationToken ct) =>
{
    await sender.Send(new CancelOrderCommand(id), ct);
    return TypedResults.NoContent();
});

await app.Services.MigrateAndSeedAsync();
app.Run();
