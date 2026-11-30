using Microsoft.EntityFrameworkCore;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>AuditInterceptor điền CreatedBy/UpdatedBy từ ICurrentUser (T1.6).</summary>
public sealed class AuditInterceptorTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Created_and_updated_by_are_filled_from_current_user()
    {
        var creator = Guid.CreateVersion7();
        var editor = Guid.CreateVersion7();
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        var product = Product.Create("Mũ", null, Money.Vnd(50_000m), category.Id);

        fx.CurrentUser.UserId = creator;
        await using (var db = fx.CreateContext())
        {
            db.Categories.Add(category);
            db.Products.Add(product);
            await db.SaveChangesAsync(_ct);
        }

        fx.CurrentUser.UserId = editor;
        await using (var db = fx.CreateContext())
        {
            (await db.Products.SingleAsync(p => p.Id == product.Id, _ct)).ChangePrice(Money.Vnd(55_000m));
            await db.SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        var loaded = await verify.Products.SingleAsync(p => p.Id == product.Id, _ct);
        loaded.CreatedBy.ShouldBe(creator);
        loaded.UpdatedBy.ShouldBe(editor);
    }

    [Fact]
    public async Task Created_by_is_null_when_anonymous()
    {
        fx.CurrentUser.UserId = null;
        var category = Category.Create($"Cat {Guid.NewGuid():N}");
        await using (var db = fx.CreateContext())
        {
            db.Categories.Add(category);
            await db.SaveChangesAsync(_ct);
        }

        await using var verify = fx.CreateContext();
        (await verify.Categories.SingleAsync(c => c.Id == category.Id, _ct)).CreatedBy.ShouldBeNull();
    }
}
