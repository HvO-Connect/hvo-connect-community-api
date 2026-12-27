namespace HVO.Domain.Conditions;

// Converts old rules of a template (Schema.Ruleset) into conditions of the fields, for every returned and saved
// template.
// Stored templates are not changed, so old versions will always need this.
// Rules that can't be converted exactly are listed in TemplateModel.ConversionWarnings.
public static class LegacyRulesetConverter
{
    private const string ShowField = "showField";
    private const string HideField = "hideField";
    private const string DeactivateMandatory = "deactivateMandatory";
    private const string YesNoType = "YesNo";
    private const string CheckboxType = "Checkbox";

    // For returned templates. Can be called several times.
    public static void Normalize(TemplateModel template)
    {
        template.ConditionFormat = ConditionKeys.CurrentFormat;

        var schemas = template.Schema ?? [];
        if (schemas.Exists(s => s?.Ruleset is { Count: > 0 }))
        {
            var warnings = new WarningCollector();
            Convert(schemas, warnings);
            template.ConversionWarnings = warnings.ToList();
        }
        else
        {
            // Already converted, so only keep the warnings of existing fields.
            template.ConversionWarnings = OnExistingFields(template, template.ConversionWarnings);
        }

        foreach (var schema in schemas)
        {
            if (schema is not null)
                schema.Ruleset = null;
        }
    }

    // For saving. Returns the new warnings, because a client can't set the stored ones itself.
    public static List<ConversionWarning>? PrepareForStorage(TemplateModel template)
    {
        template.ConversionWarnings = null;
        Normalize(template);
        var warnings = template.ConversionWarnings;
        template.ConversionWarnings = null;
        return warnings;
    }

    // Returns the warnings to store. A client can only mark warnings as done. Null from older apps changes nothing.
    // The result is never null, because OpenSearch would then keep the old warnings.
    public static List<ConversionWarning> UpdateWarnings(TemplateModel template, List<ConversionWarning>? previous,
        List<ConversionWarning>? open, List<ConversionWarning>? fromRequest)
    {
        IEnumerable<ConversionWarning> kept = previous ?? [];
        if (open is not null)
        {
            var openKeys = open.Where(w => w is not null).Select(WarningKey).ToHashSet();
            kept = kept.Where(w => openKeys.Contains(WarningKey(w)));
        }

        return OnExistingFields(template, kept.Concat(fromRequest ?? [])) ?? [];
    }

    // Removes duplicates and warnings of fields that no longer exist.
    private static List<ConversionWarning>? OnExistingFields(TemplateModel template, IEnumerable<ConversionWarning>? warnings)
    {
        if (warnings is null)
            return null;

        var ids = (template.Schema ?? [])
            .SelectMany(s => s?.Elements ?? [])
            .Select(e => e?.ID)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var result = warnings
            .Where(w => w?.TargetId is not null && ids.Contains(w.TargetId))
            .DistinctBy(WarningKey)
            .ToList();
        return result.Count > 0 ? result : null;
    }

    private static (string? TargetId, string? Code) WarningKey(ConversionWarning warning) =>
        (warning.TargetId?.ToUpperInvariant(), warning.Code);

    private static void Convert(List<Schema> schemas, WarningCollector warnings)
    {
        var elements = new Dictionary<string, Element>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in schemas.SelectMany(s => s?.Elements ?? []))
        {
            if (element?.ID is not null)
                elements.TryAdd(element.ID, element);
        }

        // In the order of the rules, because the last one counts.
        var visibility = new Dictionary<Element, List<(string Mode, FieldCondition Condition)>>();
        var mandatory = new Dictionary<Element, List<FieldCondition>>();

        // Old data can contain null, and one broken template must not stop the whole list.
        foreach (var rule in schemas.SelectMany(s => s?.Ruleset ?? []).OfType<Ruleset>())
        {
            var targets = (rule.Actions ?? [])
                .OfType<RuleAction>()
                .SelectMany(a => (a.TargetFieldIds ?? []).OfType<string>().Select(id => (a.Type, Id: id)))
                .Select(t => (t.Type, Target: elements.GetValueOrDefault(t.Id)))
                .Where(t => t.Target is not null)
                .Select(t => (t.Type, Target: t.Target!))
                .ToList();

            if (!elements.TryGetValue(rule.TriggerFieldId ?? string.Empty, out var trigger))
            {
                warnings.Add(targets.Select(t => t.Target), ConversionWarning.TriggerMissing);
                continue;
            }

            var condition = ToCondition(trigger, rule.Condition);
            if (condition is null)
            {
                warnings.Add(targets.Select(t => t.Target), ConversionWarning.UnsupportedRule);
                continue;
            }

            var unansweredChanged = string.Equals(trigger.Type, YesNoType, StringComparison.OrdinalIgnoreCase)
                                    && string.Equals(condition.Value, ConditionKeys.ValueFalse, StringComparison.Ordinal);

            foreach (var (type, target) in targets)
            {
                if (string.Equals(type, DeactivateMandatory, StringComparison.OrdinalIgnoreCase))
                    GetList(mandatory, target).Add(condition);
                else if (string.Equals(type, ShowField, StringComparison.OrdinalIgnoreCase))
                    GetList(visibility, target).Add((ConditionKeys.ShowIf, condition));
                else if (string.Equals(type, HideField, StringComparison.OrdinalIgnoreCase))
                    GetList(visibility, target).Add((ConditionKeys.HideIf, condition));
                else
                {
                    warnings.Add([target], ConversionWarning.UnsupportedRule);
                    continue;
                }

                if (unansweredChanged)
                    warnings.Add([target], ConversionWarning.YesNoUnansweredChanged);
            }
        }

        foreach (var (target, entries) in visibility)
        {
            // Already in the new format
            if (target.Visibility is not null)
                continue;

            var mode = entries[^1].Mode;
            if (entries.Exists(e => !string.Equals(e.Mode, mode, StringComparison.Ordinal)))
                warnings.Add([target], ConversionWarning.MixedShowHide);

            target.Visibility = new VisibilityRule
            {
                Mode = mode,
                Match = ConditionKeys.MatchAny,
                Conditions = Distinct(entries.Where(e => string.Equals(e.Mode, mode, StringComparison.Ordinal)).Select(e => e.Condition)),
            };
        }

        foreach (var (target, conditions) in mandatory)
        {
            target.MandatoryOffIf ??= new ConditionGroup { Match = ConditionKeys.MatchAny, Conditions = Distinct(conditions) };
        }

        RemoveCycles(elements, warnings);
    }

    private static FieldCondition? ToCondition(Element trigger, RuleCondition? condition)
    {
        var supportedTrigger = string.Equals(trigger.Type, YesNoType, StringComparison.OrdinalIgnoreCase)
                               || string.Equals(trigger.Type, CheckboxType, StringComparison.OrdinalIgnoreCase);
        if (!supportedTrigger || condition is null
            || !string.Equals(condition.Operator, ConditionKeys.OperatorEquals, StringComparison.OrdinalIgnoreCase))
            return null;

        var value = condition.Value?.Trim();
        if (string.Equals(value, ConditionKeys.ValueTrue, StringComparison.OrdinalIgnoreCase))
            value = ConditionKeys.ValueTrue;
        else if (string.Equals(value, ConditionKeys.ValueFalse, StringComparison.OrdinalIgnoreCase))
            value = ConditionKeys.ValueFalse;
        else
            return null;

        return new FieldCondition { FieldId = trigger.ID, Operator = ConditionKeys.OperatorEquals, Value = value };
    }

    // Removes the conditions of fields that depend on each other. The old rules also left these fields visible.
    private static void RemoveCycles(Dictionary<string, Element> elements, WarningCollector warnings)
    {
        // From a field to the fields that depend on it
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in elements.Values)
        {
            foreach (var condition in target.Visibility?.Conditions ?? [])
            {
                if (condition?.FieldId is not null)
                    GetList(dependents, condition.FieldId).Add(target.ID);
            }
        }

        foreach (var target in elements.Values.Where(e => e.Visibility?.Conditions is not null))
        {
            var removed = target.Visibility!.Conditions.RemoveAll(c => c?.FieldId is not null && Reaches(dependents, target.ID, c.FieldId));
            if (removed == 0)
                continue;

            warnings.Add([target], ConversionWarning.CycleRemoved);
            if (target.Visibility.Conditions.Count == 0)
                target.Visibility = null;
        }
    }

    // True if "to" depends on "from" or is the same field.
    private static bool Reaches(Dictionary<string, List<string>> dependents, string from, string to)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>([from]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (string.Equals(current, to, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!visited.Add(current))
                continue;
            foreach (var next in dependents.GetValueOrDefault(current) ?? [])
                queue.Enqueue(next);
        }

        return false;
    }

    private static List<FieldCondition> Distinct(IEnumerable<FieldCondition> conditions) =>
        conditions.DistinctBy(c => (c.FieldId.ToUpperInvariant(), c.Value)).ToList();

    private static List<TValue> GetList<TKey, TValue>(Dictionary<TKey, List<TValue>> map, TKey key) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = [];
            map[key] = list;
        }

        return list;
    }

    private sealed class WarningCollector
    {
        private readonly List<ConversionWarning> _warnings = [];
        private readonly HashSet<(string, string)> _seen = [];

        public void Add(IEnumerable<Element> targets, string code)
        {
            foreach (var target in targets)
            {
                if (_seen.Add((target.ID, code)))
                    _warnings.Add(new ConversionWarning { TargetId = target.ID, Code = code });
            }
        }

        public List<ConversionWarning>? ToList() => _warnings.Count > 0 ? _warnings : null;
    }
}
