namespace API.Controllers;

public record CreateRoleModel(string Name, string[] PermissionsIdentifiers);