namespace App.Core.Authentication;

/// <summary>
/// Lenser role catalog defining read-only Viewers, operational triage Users (Operators), and Admins.
/// </summary>
public sealed class LenserRoleCatalog : IRoleCatalog
{
    public const string ViewerRole = "Viewer";

    private static readonly IReadOnlyList<AppRoleDefinition> Roles =
    [
        new(
            ViewerRole,
            "Viewer",
            "Read-only access to dashboards, logs, traces, hosts, security radar, and incidents.",
            IsAdmin: false
        ),
        new(
            AppRoles.User,
            "Operator",
            "Operational access to triage issues, acknowledge/resolve incidents, and evaluate alarm rules.",
            IsAdmin: false
        ),
        new(
            AppRoles.Admin,
            "Administrator",
            "Full administrative control over applications, ingestion keys, alarm rules, notification channels, retention, and users.",
            IsAdmin: true
        ),
    ];

    public IReadOnlyList<AppRoleDefinition> GetRoles() => Roles;

    public bool TryGetRole(string? roleName, out AppRoleDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var trimmed = roleName.Trim();
            foreach (var role in Roles)
            {
                if (string.Equals(role.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = role;
                    return true;
                }
            }
        }

        definition = Roles[1];
        return false;
    }

    public AppRoleDefinition GetRequiredRoleOrDefault(string? roleName) =>
        TryGetRole(roleName, out var definition) ? definition : Roles[1];
}
