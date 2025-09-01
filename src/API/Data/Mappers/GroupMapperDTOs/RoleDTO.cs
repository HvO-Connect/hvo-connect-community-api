namespace API.Data.Mappers.GroupMapperDTOs;

public record RoleDTO(Guid Id, string Name, ICollection<string> Permissions, ICollection<Guid> MemberIds);
