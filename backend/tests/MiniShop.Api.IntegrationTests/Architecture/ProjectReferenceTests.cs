using System.Xml.Linq;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>
/// Kiểm ràng buộc ở mức file <c>.csproj</c> (skill ARCH §1 #5). NetArchTest chỉ thấy package khi có type
/// được dùng, còn <c>PackageReference</c> khai báo mà chưa dùng thì compiler bỏ khỏi metadata.
/// Tham chiếu project sai chiều không cần test riêng: MSBuild báo lỗi vòng phụ thuộc (MSB4006).
/// </summary>
public sealed class ProjectReferenceTests
{
    [Fact]
    public void Domain_project_has_no_package_reference()
    {
        var domainProject = XDocument.Load(
            Path.Combine(FindBackendRoot(), "src", "MiniShop.Domain", "MiniShop.Domain.csproj"));

        domainProject.Descendants("PackageReference")
            .Select(e => e.Attribute("Include")?.Value)
            .ShouldBeEmpty();
    }

    private static string FindBackendRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MiniShop.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Không tìm thấy MiniShop.slnx phía trên thư mục chạy test.");
    }
}
