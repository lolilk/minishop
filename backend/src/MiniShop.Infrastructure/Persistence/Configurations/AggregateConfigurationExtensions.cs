using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MiniShop.Domain.Common;

namespace MiniShop.Infrastructure.Persistence.Configurations;

/// <summary>Cấu hình lặp lại cho mọi aggregate có audit.</summary>
internal static class AggregateConfigurationExtensions
{
    /// <summary>Tên shadow property dùng làm concurrency token (map vào cột hệ thống <c>xmin</c> của PostgreSQL).</summary>
    public const string VersionProperty = "Version";

    /// <summary>
    /// Khoá chính do Domain sinh (Guid v7) nên <c>ValueGeneratedNever</c>; bỏ qua <c>DomainEvents</c>
    /// (không lưu DB); cột audit do <c>AuditInterceptor</c> điền.
    /// </summary>
    public static EntityTypeBuilder<T> ConfigureAuditableAggregate<T>(this EntityTypeBuilder<T> builder)
        where T : AuditableAggregateRoot<Guid>
    {
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Ignore(e => e.DomainEvents);

        builder.Property(e => e.CreatedAt).IsRequired();
        builder.Property(e => e.CreatedBy);
        builder.Property(e => e.UpdatedAt);
        builder.Property(e => e.UpdatedBy);
        return builder;
    }

    /// <summary>
    /// Optimistic concurrency bằng cột hệ thống <c>xmin</c>: Npgsql map shadow property <c>uint</c> + <c>IsRowVersion()</c>
    /// vào <c>xmin</c>, không tạo cột mới. Client gửi lại version đã đọc để phát hiện ghi đè (409).
    /// </summary>
    public static EntityTypeBuilder<T> HasXminConcurrencyToken<T>(this EntityTypeBuilder<T> builder)
        where T : class
    {
        builder.Property<uint>(VersionProperty)
            .HasColumnName("xmin")
            .IsRowVersion();
        return builder;
    }
}
