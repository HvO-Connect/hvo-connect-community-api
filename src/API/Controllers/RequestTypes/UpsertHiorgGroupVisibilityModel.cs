namespace API.Controllers.RequestTypes;

public record UpsertHiorgGroupVisibilityModel(string Name, bool CannotSeeOtherGroups, bool CannotSeeOtherGroupsEvenWithAdvancedPermissions);
