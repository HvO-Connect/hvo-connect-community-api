namespace API.Data
{
    public sealed record ParentEvalRule(Guid ParentId, Guid ChildId, IReadOnlyCollection<string> EvalTemplateIds);
}
