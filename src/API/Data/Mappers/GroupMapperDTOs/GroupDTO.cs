namespace API.Data.Mappers.GroupMapperDTOs;

public record GroupDTO(Guid Id, string Name, Guid OwnerId, bool IsArchived, IEnumerable<Guid> Parents, IEnumerable<Guid> Children);
