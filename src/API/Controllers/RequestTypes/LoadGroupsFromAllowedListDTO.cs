namespace API.Controllers.RequestTypes;

public record LoadGroupsFromAllowedListDTO(
    List<string>? TemplateIds,
    string? GroupId
);

