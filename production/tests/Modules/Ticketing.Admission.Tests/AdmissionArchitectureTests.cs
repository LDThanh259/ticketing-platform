using System.Reflection;
using Ticketing.Admission;
using Xunit;

namespace Ticketing.Admission.Tests;

/// <summary>
/// Prompt 6/7 — kiến trúc module, kiểm bằng test chứ không bằng quy ước miệng.
///
/// <para>Repo có nhiều module và quy tắc phụ thuộc một chiều; quy tắc đúng không tự giữ được
/// nếu không có test. Test ở đây chặn ba lỗi dễ xảy ra nhất khi làm tiếp Phase 9: Admission
/// chạm DbContext của Ticketing, phụ thuộc vòng, và rò type nội bộ ra ranh giới contract.</para>
/// </summary>
public sealed class AdmissionArchitectureTests
{
    private static readonly Assembly Admission = typeof(AdmissionModuleExtensions).Assembly;

    /// <summary>Assembly mà Admission được phép biết: shared kernel, infrastructure, và chính nó.</summary>
    private static readonly string[] AllowedReferences =
    [
        "Ticketing.Core",
        "Ticketing.Infrastructure",
        "Ticketing.Admission",
        "System",
        "Microsoft",
        "netstandard",
        "Npgsql"
    ];

    [Fact]
    public void Admission_DoesNotReferenceOtherBusinessModules()
    {
        var forbidden = Admission.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => name.StartsWith("Ticketing.", StringComparison.Ordinal))
            .Where(name => !AllowedReferences.Contains(name))
            .OrderBy(name => name)
            .ToArray();

        // Đặc biệt là Ticketing.Ticketing, Booking, Catalog, Payment: Admission đi qua contract
        // (ITicketStateReader/ITicketStateGuard) chứ không gọi vào module khác.
        Assert.Empty(forbidden);
    }

    [Fact]
    public void Admission_TypesOnlyComeFromItsOwnNamespaces()
    {
        // Chặn "lách" dependency: dù không tham chiếu assembly, một type nội bộ của Ticketing
        // không thể xuất hiện trong API công khai của Admission.
        var leaked = Admission.GetExportedTypes()
            .Where(t => t.Namespace is { } ns && ns.StartsWith("Ticketing.", StringComparison.Ordinal))
            .Where(t => !AllowedReferences.Any(a => t.Namespace!.StartsWith(a, StringComparison.Ordinal)))
            .Select(t => t.FullName!)
            .OrderBy(n => n)
            .ToArray();

        Assert.Empty(leaked);
    }

    [Fact]
    public void PublicSurface_NeverMentionsATypeFromAnotherBusinessModule()
    {
        // Cùng ý với test trên nhưng sâu hơn một bước: quét cả chữ ký hàm, kiểu thuộc tính,
        // trường và base type. Nếu sau này ai đó lỡ tay đưa một type của Ticketing vào API
        // công khai của Admission (ví dụ trả về entity nội bộ), test này bắt được dù project
        // reference có hay không.
        var allowedPrefixes = new[] { "Ticketing.Core", "Ticketing.Infrastructure", "Ticketing.Admission" };

        var offenders = new List<string>();
        foreach (var type in Admission.GetExportedTypes())
        {
            foreach (var candidate in SurfaceTypes(type))
            {
                var ns = candidate.Namespace ?? string.Empty;
                if (!ns.StartsWith("Ticketing.", StringComparison.Ordinal)) continue;
                if (allowedPrefixes.Any(p => ns.StartsWith(p, StringComparison.Ordinal))) continue;
                offenders.Add($"{type.FullName} -> {candidate.FullName}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheTwoTicketingContractsLiveInTheSharedKernel()
    {
        // Admission gặp Ticketing qua đúng hai contract, và cả hai đều nằm NGOÀI module
        // Ticketing — nếu chúng nằm trong Ticketing thì Admission sẽ phải tham chiếu project
        // đó và phụ thuộc trở thành vòng.
        Assert.Equal("Ticketing.Core.Contracts", typeof(global::Ticketing.Core.Contracts.ITicketStateReader).Namespace);
        Assert.Equal("Ticketing.Core.Contracts", typeof(global::Ticketing.Core.Contracts.TicketQrVerifier).Namespace);
        Assert.Equal("Ticketing.Infrastructure.Persistence",
            typeof(global::Ticketing.Infrastructure.Persistence.ITicketStateGuard).Namespace);
    }

    private static IEnumerable<Type> SurfaceTypes(Type type)
    {
        if (type.BaseType is { } baseType) yield return baseType;
        foreach (var iface in type.GetInterfaces()) yield return iface;

        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var property in type.GetProperties(flags))
        {
            yield return property.PropertyType;
            if (property.GetIndexParameters() is { Length: > 0 } parameters)
                foreach (var parameter in parameters) yield return parameter.ParameterType;
        }
        foreach (var field in type.GetFields(flags)) yield return field.FieldType;
        foreach (var method in type.GetMethods(flags))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters()) yield return parameter.ParameterType;
        }
    }
}
