using BaseMVC.Infrastructure.Identity;

namespace BaseMVC.Infrastructure.Authorization;

public sealed record PermissionDefinition(string Module, string Action)
{
    public string Name => PermissionClaim.Create(Module, Action);
}

public static class PermissionCatalog
{
    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new("Users", "Read"),
        new("Users", "Create"),
        new("Users", "Update"),
        new("Users", "Delete"),
        new("Roles", "Read"),
        new("Roles", "Create"),
        new("Roles", "Update"),
        new("Roles", "Delete"),
        new("Access", "Read"),
        new("Access", "Manage"),
        new("Audit", "Read"),
        new("Database", "Backup"),
        new("Database", "Restore"),
        new("Faculties", "Read"),
        new("Faculties", "Create"),
        new("Faculties", "Update"),
        new("Faculties", "Delete"),
        new("ExamTypes", "Read"),
        new("ExamTypes", "Create"),
        new("ExamTypes", "Update"),
        new("ExamTypes", "Delete"),
        new("Exams", "Read"),
        new("Exams", "Create"),
        new("Exams", "Update"),
        new("Exams", "Delete"),
        new("Exams", "ChangeStatus"),
        new("Students", "Read"),
        new("Students", "Create"),
        new("Students", "Update"),
        new("Students", "Delete")
    ];

    public static IReadOnlyList<PermissionDefinition> ForRole(string roleName) =>
        roleName switch
        {
            IdentitySeedRoles.SuperAdmin => All,
            IdentitySeedRoles.Administrator => All
                .Where(permission =>
                    permission.Module is "Users" or "Roles" or "Faculties" or "Students" or "ExamTypes" or "Exams"
                    || permission is { Module: "Access", Action: "Read" })
                .ToArray(),
            _ => []
        };
}
