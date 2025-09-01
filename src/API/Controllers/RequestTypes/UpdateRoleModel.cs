namespace API.Controllers.RequestTypes;

public record UpdateRoleModel(Guid Id, string Name, string[] PermissionsIdentifiers);
