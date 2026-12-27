using API.Controllers.CsvExport.Models.Internal;
using API.Controllers.CsvExport.Models.Results;
using HVO.Domain;

namespace API.Controllers.CsvExport.Evaluator;

public sealed class BasicStatisticEvaluator
{
    public BasicStatisticResult Evaluate(
        ProtocolGroupBucket bucket,
        DateTimeOffset startTime,
        DateTimeOffset endTime)
    {
        ArgumentNullException.ThrowIfNull(bucket);

        var protocols = bucket.Protocols;

        var protocolsByWeekday = Enum
            .GetValues<DayOfWeek>()
            .ToDictionary(
                day => day,
                day => protocols.Count(protocol =>
                    protocol.Date.DayOfWeek == day));

        var protocolsByHourOfDay = Enumerable
            .Range(0, 24)
            .ToDictionary(
                hour => hour,
                hour => protocols.Count(protocol =>
                    protocol.Date.Hour == hour));

        return new BasicStatisticResult
        {
            Metadata = new StatisticResultMetadata
            {
                TemplateId = bucket.TemplateId,
                TemplateName = bucket.TemplateName,
                GroupId = bucket.GroupId,
                GroupName = bucket.GroupName,
                StartTime = startTime,
                EndTime = endTime,

                TotalProtocols = protocols.Count,

                NotApprovedCount = protocols.Count(protocol =>
                    protocol.Protocol.ProtocolModel.State ==
                    ProtocolState.NotApproved),

                InApprovalCount = protocols.Count(protocol =>
                    protocol.Protocol.ProtocolModel.State ==
                    ProtocolState.InApproval),

                ApprovedCount = protocols.Count(protocol =>
                    protocol.Protocol.ProtocolModel.State ==
                    ProtocolState.Approved),

                FirstProtocolDate = protocols.Count > 0
                    ? protocols.Min(protocol => (DateTimeOffset)protocol.Date)
                    : null,

                LastProtocolDate = protocols.Count > 0
                    ? protocols.Max(protocol => (DateTimeOffset)protocol.Date)
                    : null,
            },

            ProtocolsByWeekday = protocolsByWeekday,
            ProtocolsByHourOfDay = protocolsByHourOfDay
        };
    }
}