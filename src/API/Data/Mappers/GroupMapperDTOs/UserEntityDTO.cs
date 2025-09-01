namespace API.Data.Mappers.GroupMapperDTOs;

public record UserEntityDTO(
    Guid Id,
    string Name,
    IEnumerable<LeanGroupDTO>? MemberOfGroups,
    IEnumerable<LeanGroupEntityDTO>? MemberOfGroupEntities,
    IEnumerable<LeanGroupEntityDTO>? MemberOfGroupRoles,
    IEnumerable<LeanGroupEntityDTO>? MemberOfAppRoles,
    string? FirstName,
    string? LastName);
