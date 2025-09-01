namespace API.Data.Mappers.GroupMapperDTOs;

public record MemberDTO(Guid Id, string Name, IEnumerable<RoleDTO>? Roles = null);
