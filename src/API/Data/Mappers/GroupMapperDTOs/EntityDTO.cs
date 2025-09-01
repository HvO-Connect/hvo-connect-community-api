namespace API.Data.Mappers.GroupMapperDTOs;

public record EntityDTO(Guid Id, string Name, IEnumerable<LeanGroupDTO>? MemberOfGroups = null);
