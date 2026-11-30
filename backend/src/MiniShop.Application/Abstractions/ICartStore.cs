namespace MiniShop.Application.Abstractions;

/// <summary>
/// Giỏ hàng tạm theo người dùng, có thời hạn (TTL, gia hạn mỗi lần ghi). Chỉ lưu <c>productId → quantity</c>; tên, giá
/// và trạng thái ẩn/xoá luôn đọc lại từ DB khi hiển thị và khi đặt hàng (Quy tắc 1, 3).
/// </summary>
/// <remarks>
/// Implementation Redis (<c>RedisCartStore</c>, T4.1). Mọi thao tác ghi là nguyên tử ở phía kho (không đọc-rồi-ghi ở
/// tầng ứng dụng) để hai request thêm cùng lúc không làm mất số lượng của nhau. Kho không tới được thì ném
/// <see cref="Common.ServiceUnavailableException"/> (Api trả 503).
/// </remarks>
public interface ICartStore
{
    /// <summary>Giỏ của <paramref name="userId"/>; giỏ rỗng nếu chưa có hoặc đã hết hạn. Không gia hạn TTL.</summary>
    Task<Cart> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Cộng thêm <paramref name="quantity"/> (&gt; 0) vào dòng của <paramref name="productId"/> (chưa có thì tạo dòng),
    /// trong giới hạn <paramref name="limits"/>; vượt giới hạn thì giỏ giữ nguyên. Gia hạn TTL khi ghi.
    /// </summary>
    Task<CartAddResult> AddAsync(Guid userId, Guid productId, int quantity, CartLimits limits, CancellationToken cancellationToken);

    /// <summary>
    /// Đặt số lượng (&gt; 0) cho dòng ĐÃ có trong giỏ; <c>false</c> (không ghi gì) nếu giỏ không có dòng này — không
    /// dùng được để thêm sản phẩm mới (thêm phải đi qua <see cref="AddAsync"/>, nơi kiểm tra sản phẩm còn bán). Gia hạn TTL.
    /// </summary>
    Task<bool> UpdateQuantityAsync(Guid userId, Guid productId, int quantity, CancellationToken cancellationToken);

    /// <summary>Bỏ dòng của <paramref name="productId"/>; không có thì thôi (idempotent). Gia hạn TTL nếu giỏ còn dòng.</summary>
    Task RemoveAsync(Guid userId, Guid productId, CancellationToken cancellationToken);

    /// <summary>Xoá cả giỏ (khách bấm "Xoá giỏ"). Sau khi đặt hàng dùng <see cref="RemoveOrderedAsync"/>, không dùng hàm này.</summary>
    Task ClearAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Sau khi đặt hàng: trừ khỏi giỏ đúng phần đã đặt (<paramref name="orderedQuantities"/>: productId → số lượng đã
    /// đặt), NGUYÊN TỬ ở phía kho. Với mỗi sản phẩm: số lượng hiện tại ≤ số đã đặt (kể cả tab khác vừa giảm) thì bỏ dòng,
    /// lớn hơn (tab khác vừa tăng) thì giữ phần dư. Dòng không có trong <paramref name="orderedQuantities"/> (tab khác thêm
    /// trong lúc đặt hàng) giữ nguyên. Giỏ hết dòng thì mất; còn dòng thì gia hạn TTL.
    /// </summary>
    Task RemoveOrderedAsync(Guid userId, IReadOnlyDictionary<Guid, int> orderedQuantities, CancellationToken cancellationToken);

    /// <summary>
    /// Khoá "đang đặt hàng" của <paramref name="userId"/> (chống bấm "Đặt hàng" hai lần: hai request cùng đọc một giỏ
    /// rồi tạo hai đơn). Đặt NGUYÊN TỬ chỉ khi chưa ai giữ, tự hết hạn sau <paramref name="duration"/> (request chết
    /// giữa chừng không khoá giỏ mãi). Trả token để mở khoá; <c>null</c> nếu đang có request đặt hàng khác giữ khoá.
    /// </summary>
    Task<string?> TryLockCheckoutAsync(Guid userId, TimeSpan duration, CancellationToken cancellationToken);

    /// <summary>Mở khoá đã lấy bằng <see cref="TryLockCheckoutAsync"/>; chỉ xoá nếu khoá vẫn mang đúng <paramref name="lockToken"/>.</summary>
    Task UnlockCheckoutAsync(Guid userId, string lockToken, CancellationToken cancellationToken);
}

public sealed record Cart(IReadOnlyList<CartLine> Items)
{
    public static Cart Empty { get; } = new([]);
}

public sealed record CartLine(Guid ProductId, int Quantity);

/// <summary>Giới hạn nghiệp vụ mà kho phải kiểm NGUYÊN TỬ cùng lúc ghi (do Application quyết định giá trị).</summary>
/// <param name="MaxQuantityPerLine">Số lượng tối đa của một dòng.</param>
/// <param name="MaxLines">Số dòng (sản phẩm khác nhau) tối đa của một giỏ.</param>
public sealed record CartLimits(int MaxQuantityPerLine, int MaxLines);

public enum CartAddOutcome
{
    /// <summary>Đã ghi; <see cref="CartAddResult.Quantity"/> là số lượng mới của dòng.</summary>
    Added,

    /// <summary>Sản phẩm chưa có trong giỏ và giỏ đã đủ <see cref="CartLimits.MaxLines"/> dòng.</summary>
    LineLimitReached,

    /// <summary>Số lượng sau khi cộng vượt <see cref="CartLimits.MaxQuantityPerLine"/>; <see cref="CartAddResult.Quantity"/> là số lượng hiện có.</summary>
    QuantityLimitExceeded,
}

/// <param name="Outcome">Kết quả.</param>
/// <param name="Quantity">Số lượng của dòng sau thao tác (không đổi nếu bị từ chối).</param>
public sealed record CartAddResult(CartAddOutcome Outcome, int Quantity);
