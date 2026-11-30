using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.ShoppingCart.Queries;

/// <summary>
/// F9 — Xem giỏ của người dùng đang đăng nhập (id lấy từ JWT). Tên/giá/ảnh là dữ liệu HIỆN HÀNH; dòng có sản phẩm đã
/// ẩn hoặc xoá được giữ lại với <c>unavailable = true</c> (Quy tắc 3). Không gia hạn TTL.
/// </summary>
public sealed record GetCartQuery : IQuery<CartDto>;

public sealed class GetCartQueryHandler(ICurrentUser currentUser, ICartStore store, ICartQueries queries)
    : IQueryHandler<GetCartQuery, CartDto>
{
    public async ValueTask<CartDto> Handle(GetCartQuery query, CancellationToken cancellationToken) =>
        await CartView.LoadAsync(store, queries, currentUser.RequireUserId(), cancellationToken);
}
