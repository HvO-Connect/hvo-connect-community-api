namespace API.Data.Mappers.GroupMapperDTOs;

public record ChildLinkDTO(
    Guid ChildId,
    IReadOnlyList<string> AllowedTemplateIdsToEvaluate,
    IReadOnlyList<string> AllowedTemplateIdsToView
);