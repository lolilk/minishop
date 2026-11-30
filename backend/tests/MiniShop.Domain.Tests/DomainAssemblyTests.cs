namespace MiniShop.Domain.Tests;

/// <summary>
/// Khung cho unit test Domain (T1.x sẽ thêm test cho Order, Money, Email...).
/// Test này xác nhận project test tham chiếu đúng assembly Domain.
/// </summary>
public sealed class DomainAssemblyTests
{
    [Fact]
    public void Domain_assembly_is_loaded_with_expected_name()
    {
        AssemblyReference.Assembly.GetName().Name.ShouldBe("MiniShop.Domain");
    }
}
