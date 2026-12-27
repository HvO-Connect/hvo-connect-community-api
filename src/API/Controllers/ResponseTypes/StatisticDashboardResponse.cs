namespace API.Controllers.ResponseTypes;

// Overview for one time range.
// From and To are the first and last day. PreviousProtocolCount is the same length of time right before.
// OpenApprovals does not depend on the range and is null without the right to evaluate.
// The top lists have at most five entries, the "More" values contain the rest.
public sealed record StatisticDashboardResponse(
    string Range,
    DateOnly From,
    DateOnly To,
    long ProtocolCount,
    long PreviousProtocolCount,
    long? OpenApprovals,
    IReadOnlyList<StatisticDashboardEntry> TopGroups,
    int MoreGroupCount,
    long MoreGroupProtocolCount,
    IReadOnlyList<StatisticDashboardEntry> TopTemplates,
    int MoreTemplateCount,
    long MoreTemplateProtocolCount);

public sealed record StatisticDashboardEntry(
    string Id,
    string Name,
    long Count);
