namespace API.Data.Mappers.GroupMapperDTOs;

public record GroupHierarchyDTO(
    Guid Id,
    string Name,
    bool IsArchived,
    IReadOnlyList<ChildLinkDTO> Children
);