namespace Ticketing.Core.Contracts;

/// <summary>
/// Declares a permission required by an endpoint. Identity's authorization handler
/// reads this metadata and evaluates the permission at the request's organization scope.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public class RequirePermissionAttribute : Attribute
{
    public string Permission { get; }

    public RequirePermissionAttribute(string permission) => Permission = permission;
}
