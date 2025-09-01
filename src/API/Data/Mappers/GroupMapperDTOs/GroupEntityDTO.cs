namespace API.Data.Mappers.GroupMapperDTOs;

public record GroupEntityDTO(
    Guid Id,
    string Name,
    IEnumerable<LeanGroupDTO>? MemberOfGroups,
    IEnumerable<LeanUserEntity>? Members);