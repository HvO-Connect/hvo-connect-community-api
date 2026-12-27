using System.Collections;
using API.Controllers;
using HVO.Domain;
using HVO.Domain.Conditions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace API.Filters;

// Converts old rules of every template in a response to the current format, so that no endpoint can forget it.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NormalizeTemplateConditionsAttribute : ResultFilterAttribute
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: { } value })
            Normalize(value);
    }

    private static void Normalize(object? value)
    {
        switch (value)
        {
            case TemplateModel model:
                LegacyRulesetConverter.Normalize(model);
                break;
            case TemplateOwner { templateModel: { } model }:
                LegacyRulesetConverter.Normalize(model);
                break;
            case TemplateController.TemplateOwnerWithGroups { templateModel: { } model }:
                LegacyRulesetConverter.Normalize(model);
                break;
            case PredefinedTemplate { TemplateModel: { } model }:
                LegacyRulesetConverter.Normalize(model);
                break;
            case IEnumerable items and not string:
                foreach (var item in items)
                    Normalize(item);
                break;
        }
    }
}
