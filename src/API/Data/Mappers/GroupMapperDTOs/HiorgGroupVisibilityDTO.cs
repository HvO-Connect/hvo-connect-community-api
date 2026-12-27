namespace API.Data.Mappers.GroupMapperDTOs;

public record HiorgGroupVisibilityDTO(string Name, bool CannotSeeOtherGroups, bool CannotSeeOtherGroupsEvenWithAdvancedPermissions);
