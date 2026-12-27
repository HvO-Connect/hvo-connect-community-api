namespace API.Data.Mappers;
public record TemplateInfoDto(string Id, string Name);

public record TemplatesForGroupDto(
    IReadOnlyList<TemplateInfoDto> View,
    IReadOnlyList<TemplateInfoDto> Evaluate
);