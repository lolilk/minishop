namespace MiniShop.Application.Abstractions;

/// <summary>
/// Cổng tới kho người dùng (ASP.NET Core Identity ở Infrastructure). Application không biết <c>AppUser</c>,
/// <c>UserManager</c> hay cách băm mật khẩu.
/// </summary>
public interface IIdentityService
{
    /// <summary>Email đã thuộc về một tài khoản (so khớp theo dạng chuẩn hoá của Identity, không phân biệt hoa thường).</summary>
    Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken);

    /// <summary>Kiểm mật khẩu theo policy Identity đã cấu hình. Trả về các thông báo lỗi; rỗng khi hợp lệ.</summary>
    Task<IReadOnlyList<string>> ValidatePasswordAsync(string password, CancellationToken cancellationToken);

    /// <summary>
    /// Băm mật khẩu bằng password hasher của Identity (cùng thuật toán với tài khoản thật). Dùng lúc đăng ký: mật khẩu
    /// được băm NGAY, đăng ký chờ xác thực email chỉ giữ bản băm.
    /// </summary>
    string HashPassword(string password);

    /// <summary>
    /// Tạo tài khoản (mật khẩu là bản băm có sẵn; <see cref="NewCustomer.EmailConfirmed"/> true chỉ khi đã qua OTP) và gán role Customer trong một transaction. Lỗi
    /// mà validator không chặn kịp (vd. email vừa được tạo qua đăng nhập Google) được trả về theo field, không ném
    /// exception.
    /// </summary>
    Task<RegistrationResult> RegisterCustomerAsync(NewCustomer customer, CancellationToken cancellationToken);

    /// <summary>
    /// Kiểm email + mật khẩu, có tính lockout của Identity (sai nhiều lần thì khoá tạm). Trả <c>null</c> khi sai
    /// email, sai mật khẩu hoặc đang bị khoá — cố ý không phân biệt để không lộ email nào đã đăng ký.
    /// </summary>
    Task<AuthenticatedUser?> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>
    /// Người dùng của một phiên đang làm mới (refresh): trả <c>null</c> chỉ khi tài khoản không còn tồn tại. Role đọc
    /// lại từ kho để access token mới phản ánh role hiện tại.
    /// </summary>
    /// <remarks>
    /// Cố ý KHÔNG từ chối khi tài khoản đang bị lockout: lockout của Identity sinh ra do nhập sai mật khẩu, ai biết email
    /// cũng gây ra được. Nếu refresh tôn trọng lockout, kẻ tấn công chỉ cần nhập sai 5 lần là đá nạn nhân ra khỏi phiên
    /// đang chạy. Lockout chỉ chặn đăng nhập mới (<see cref="CheckCredentialsAsync"/>).
    /// </remarks>
    Task<AuthenticatedUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Tài khoản đã gắn login ngoài (<paramref name="provider"/>, <paramref name="providerKey"/>) — bảng
    /// <c>AspNetUserLogins</c> (N11). <c>null</c> khi chưa gắn.
    /// </summary>
    Task<UserAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken);

    /// <summary>Tài khoản có email này (so khớp theo dạng chuẩn hoá của Identity). <c>null</c> khi không có.</summary>
    Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>
    /// Gắn login ngoài vào tài khoản có sẵn. <c>false</c> khi Identity từ chối (vd. cặp provider/key đã thuộc tài khoản
    /// khác do hai request chạy song song).
    /// </summary>
    Task<bool> AddExternalLoginAsync(Guid userId, ExternalLogin login, CancellationToken cancellationToken);

    /// <summary>
    /// Tạo tài khoản Customer KHÔNG mật khẩu, gán role Customer và gắn login ngoài trong một transaction. <c>null</c>
    /// khi Identity từ chối (vd. email vừa bị một request khác đăng ký).
    /// </summary>
    Task<AuthenticatedUser?> CreateExternalCustomerAsync(NewExternalCustomer customer, CancellationToken cancellationToken);
}

/// <summary>Tài khoản đã có, kèm các cờ handler cần để áp quy tắc (không lộ tên role của Identity ra Application).</summary>
/// <param name="User">Thông tin người dùng (role đọc từ kho).</param>
/// <param name="IsAdmin">Có role Admin.</param>
/// <param name="IsCustomer">Có role Customer.</param>
/// <param name="IsLockedOut">Đang bị khoá (lockout của Identity).</param>
public sealed record UserAccount(AuthenticatedUser User, bool IsAdmin, bool IsCustomer, bool IsLockedOut);

/// <summary>Một login ngoài: tên provider (vd. <c>Google</c>) và id người dùng phía provider (claim <c>sub</c>).</summary>
public sealed record ExternalLogin(string Provider, string ProviderKey)
{
    public override string ToString() => $"{nameof(ExternalLogin)} {{ Provider = {Provider} }}";
}

/// <summary>Dữ liệu tạo tài khoản khách từ login ngoài (đã chuẩn hoá ở handler).</summary>
public sealed record NewExternalCustomer(string FullName, string Email, bool EmailConfirmed, ExternalLogin Login)
{
    public override string ToString() => $"{nameof(NewExternalCustomer)} {{ Provider = {Login.Provider} }}";
}

/// <summary>Dữ liệu tạo tài khoản khách đã xác thực email (đã chuẩn hoá ở handler; mật khẩu đã băm).</summary>
public sealed record NewCustomer(string FullName, string Email, string PasswordHash, bool EmailConfirmed)
{
    public override string ToString() => $"{nameof(NewCustomer)} {{ Email = {Email} }}"; // không in hash
}

/// <summary>Người dùng đã xác thực: đủ để phát token và trả thông tin cho SPA.</summary>
public sealed record AuthenticatedUser(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles);

/// <summary>Lỗi gắn với một field của request (tên property của command, vd. <c>Email</c>).</summary>
public sealed record FieldError(string Field, string Message);

/// <summary>Kết quả đăng ký: có <see cref="User"/> khi thành công, ngược lại có <see cref="Errors"/>.</summary>
public sealed record RegistrationResult(AuthenticatedUser? User, IReadOnlyList<FieldError> Errors)
{
    public static RegistrationResult Success(AuthenticatedUser user) => new(user, []);

    public static RegistrationResult Failure(IReadOnlyList<FieldError> errors) => new(null, errors);
}
