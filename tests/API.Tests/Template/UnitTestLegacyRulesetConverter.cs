using System.Text.Json;
using API.Controllers;
using API.Filters;
using HVO.Domain;
using HVO.Domain.Conditions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace API.Tests.Template;

public class UnitTestLegacyRulesetConverter
{
    private static Element Field(string id, string type = "Text") => new() { ID = id, Name = id, Type = type };

    private static Ruleset Rule(string trigger, string value, string action, params string[] targets) => new()
    {
        ID = $"rule-{trigger}-{action}",
        TriggerFieldId = trigger,
        Condition = new RuleCondition { Operator = "equals", Value = value },
        Actions = [new RuleAction { Type = action, TargetFieldIds = [.. targets] }],
    };

    // Category 1 contains "cb", "yn", "a" to "c" and all rules, category 2 contains "d".
    private static TemplateModel Template(params Ruleset[] rules) => new()
    {
        Name = "T",
        Schema =
        [
            new Schema
            {
                Name = "Eins",
                Elements = [Field("cb", "Checkbox"), Field("yn", "YesNo"), Field("a"), Field("b"), Field("c")],
                Ruleset = [.. rules],
            },
            new Schema { Name = "Zwei", Elements = [Field("d"), Field("cb2", "Checkbox")] },
        ],
    };

    private static Element Get(TemplateModel template, string id) => template.Schema.SelectMany(s => s.Elements).Single(e => e.ID == id);

    private static void AssertCondition(FieldCondition condition, string fieldId, string value)
    {
        Assert.Equal(fieldId, condition.FieldId);
        Assert.Equal(ConditionKeys.OperatorEquals, condition.Operator);
        Assert.Equal(value, condition.Value);
    }

    private static IEnumerable<(string TargetId, string Code)> Warnings(TemplateModel template) => Warnings(template.ConversionWarnings);

    private static IEnumerable<(string TargetId, string Code)> Warnings(List<ConversionWarning>? warnings) =>
        (warnings ?? []).Select(w => (w.TargetId, w.Code));

    [Fact]
    public void Normalize_WithoutRules_OnlySetsTheFormat()
    {
        var template = Template();
        template.Schema[0].Ruleset = null;

        LegacyRulesetConverter.Normalize(template);

        Assert.Equal(ConditionKeys.CurrentFormat, template.ConditionFormat);
        Assert.Null(template.ConversionWarnings);
        Assert.All(template.Schema.SelectMany(s => s.Elements), e => Assert.Null(e.Visibility));
    }

    [Fact]
    public void Normalize_EmptyRuleset_IsRemoved()
    {
        var template = Template();

        LegacyRulesetConverter.Normalize(template);

        Assert.All(template.Schema, s => Assert.Null(s.Ruleset));
        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void HideField_BecomesHideIf_OnEveryTarget()
    {
        var template = Template(Rule("cb", "true", "hideField", "a", "d"));

        LegacyRulesetConverter.Normalize(template);

        foreach (var id in new[] { "a", "d" }) // "d" is in another category
        {
            var visibility = Get(template, id).Visibility;
            Assert.NotNull(visibility);
            Assert.Equal(ConditionKeys.HideIf, visibility.Mode);
            Assert.Equal(ConditionKeys.MatchAny, visibility.Match);
            AssertCondition(Assert.Single(visibility.Conditions), "cb", "true");
        }

        Assert.Null(template.Schema[0].Ruleset);
        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void ShowField_BecomesShowIf()
    {
        var template = Template(Rule("cb", "false", "showField", "a"));

        LegacyRulesetConverter.Normalize(template);

        var visibility = Get(template, "a").Visibility!;
        Assert.Equal(ConditionKeys.ShowIf, visibility.Mode);
        AssertCondition(Assert.Single(visibility.Conditions), "cb", "false");
        Assert.Null(template.ConversionWarnings); // "false" also matches an empty checkbox, like before
    }

    [Fact]
    public void DeactivateMandatory_BecomesMandatoryOffIf()
    {
        var template = Template(Rule("yn", "true", "deactivateMandatory", "a"));

        LegacyRulesetConverter.Normalize(template);

        var target = Get(template, "a");
        Assert.Null(target.Visibility);
        Assert.Equal(ConditionKeys.MatchAny, target.MandatoryOffIf!.Match);
        AssertCondition(Assert.Single(target.MandatoryOffIf.Conditions), "yn", "true");
    }

    [Fact]
    public void ValuesAndOperators_AreNormalized()
    {
        var template = Template(new Ruleset
        {
            TriggerFieldId = "CB",
            Condition = new RuleCondition { Operator = "Equals", Value = " TRUE " },
            Actions = [new RuleAction { Type = "hideField", TargetFieldIds = ["A"] }],
        });

        LegacyRulesetConverter.Normalize(template);

        AssertCondition(Assert.Single(Get(template, "a").Visibility!.Conditions), "cb", "true");
    }

    [Fact]
    public void SeveralRulesSameMode_AreCombinedWithAny_WithoutDuplicates()
    {
        var template = Template(
            Rule("cb", "true", "hideField", "a"),
            Rule("yn", "true", "hideField", "a"),
            Rule("cb", "true", "hideField", "a", "b"));

        LegacyRulesetConverter.Normalize(template);

        var visibility = Get(template, "a").Visibility!;
        Assert.Equal(ConditionKeys.MatchAny, visibility.Match);
        Assert.Equal(new[] { "cb", "yn" }, visibility.Conditions.Select(c => c.FieldId));
    }

    [Fact]
    public void ShowAndHideOnSameTarget_LastRuleWins_AndIsReported()
    {
        var template = Template(
            Rule("cb", "true", "showField", "a"),
            Rule("yn", "true", "hideField", "a"));

        LegacyRulesetConverter.Normalize(template);

        var visibility = Get(template, "a").Visibility!;
        Assert.Equal(ConditionKeys.HideIf, visibility.Mode);
        AssertCondition(Assert.Single(visibility.Conditions), "yn", "true");
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(template));
    }

    [Fact]
    public void VisibilityAndMandatoryOnSameTarget_AreIndependent()
    {
        var template = Template(
            Rule("cb", "true", "showField", "a"),
            Rule("yn", "true", "deactivateMandatory", "a"));

        LegacyRulesetConverter.Normalize(template);

        var target = Get(template, "a");
        Assert.Equal(ConditionKeys.ShowIf, target.Visibility!.Mode);
        AssertCondition(Assert.Single(target.MandatoryOffIf!.Conditions), "yn", "true");
        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void YesNoEqualsNo_IsConverted_ButReported()
    {
        var template = Template(Rule("yn", "false", "hideField", "a"), Rule("yn", "true", "hideField", "b"));

        LegacyRulesetConverter.Normalize(template);

        AssertCondition(Assert.Single(Get(template, "a").Visibility!.Conditions), "yn", "false");
        Assert.Equal(new[] { ("a", ConversionWarning.YesNoUnansweredChanged) }, Warnings(template));
    }

    [Fact]
    public void MissingTrigger_DropsTheRule_AndIsReported()
    {
        var template = Template(Rule("deleted-field", "true", "deactivateMandatory", "a", "deleted-target"));

        LegacyRulesetConverter.Normalize(template);

        Assert.Null(Get(template, "a").MandatoryOffIf);
        Assert.Equal(new[] { ("a", ConversionWarning.TriggerMissing) }, Warnings(template));
    }

    [Fact]
    public void MissingTarget_IsIgnored()
    {
        var template = Template(Rule("cb", "true", "hideField", "deleted-target"));

        LegacyRulesetConverter.Normalize(template);

        Assert.All(template.Schema.SelectMany(s => s.Elements), e => Assert.Null(e.Visibility));
        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void BrokenLegacyData_IsSkipped_InsteadOfFailingTheResponse()
    {
        // One broken template must not stop the whole list.
        var broken = Rule("cb", "true", "hideField", "a");
        broken.Actions!.Add(null!);
        broken.Actions.Add(new RuleAction { Type = "hideField", TargetFieldIds = [null!, "b"] });
        var template = Template(null!, broken, new Ruleset { ID = "empty", TriggerFieldId = null! });
        Get(template, "c").Visibility = new VisibilityRule { Conditions = [null!, new FieldCondition { FieldId = null! }] };

        LegacyRulesetConverter.Normalize(template);

        AssertCondition(Assert.Single(Get(template, "a").Visibility!.Conditions), "cb", "true");
        AssertCondition(Assert.Single(Get(template, "b").Visibility!.Conditions), "cb", "true");
        Assert.Equal(2, Get(template, "c").Visibility!.Conditions.Count);
    }

    [Theory]
    [InlineData("cb", "contains", "true", "hideField")] // Operator
    [InlineData("cb", "equals", "ja", "hideField")]     // Value
    [InlineData("a", "equals", "true", "hideField")]    // Text fields can't start a rule
    [InlineData("cb", "equals", "true", "disableField")] // Action
    public void UnsupportedRule_IsDropped_AndReported(string trigger, string op, string value, string action)
    {
        var template = Template(new Ruleset
        {
            TriggerFieldId = trigger,
            Condition = new RuleCondition { Operator = op, Value = value },
            Actions = [new RuleAction { Type = action, TargetFieldIds = ["b"] }],
        });

        LegacyRulesetConverter.Normalize(template);

        Assert.Null(Get(template, "b").Visibility);
        Assert.Equal(new[] { ("b", ConversionWarning.UnsupportedRule) }, Warnings(template));
    }

    [Fact]
    public void Cycle_RemovesOnlyTheConditionsInTheCycle()
    {
        // "cb" and "cb2" hide each other, so these conditions are removed. The condition with "yn" stays.
        var template = Template(
            Rule("cb", "true", "hideField", "cb2"),
            Rule("cb2", "true", "hideField", "cb"),
            Rule("yn", "true", "hideField", "cb2"));

        LegacyRulesetConverter.Normalize(template);

        Assert.Null(Get(template, "cb").Visibility);
        AssertCondition(Assert.Single(Get(template, "cb2").Visibility!.Conditions), "yn", "true");
        Assert.Equal(
            new[] { ("cb", ConversionWarning.CycleRemoved), ("cb2", ConversionWarning.CycleRemoved) },
            Warnings(template).OrderBy(w => w.TargetId, StringComparer.Ordinal));
    }

    [Fact]
    public void FieldHidingItself_IsACycle()
    {
        var template = Template(Rule("cb", "true", "hideField", "cb"));

        LegacyRulesetConverter.Normalize(template);

        Assert.Null(Get(template, "cb").Visibility);
        Assert.Equal(new[] { ("cb", ConversionWarning.CycleRemoved) }, Warnings(template));
    }

    [Fact]
    public void Chain_IsNotACycle()
    {
        var template = Template(Rule("cb", "true", "showField", "yn"), Rule("yn", "true", "showField", "a"));

        LegacyRulesetConverter.Normalize(template);

        Assert.NotNull(Get(template, "yn").Visibility);
        Assert.NotNull(Get(template, "a").Visibility);
        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void TargetAlreadyInNewFormat_KeepsItsConditions()
    {
        var template = Template(Rule("cb", "true", "hideField", "a"));
        var own = new VisibilityRule { Mode = ConditionKeys.ShowIf, Conditions = [new FieldCondition { FieldId = "yn" }] };
        Get(template, "a").Visibility = own;

        LegacyRulesetConverter.Normalize(template);

        Assert.Same(own, Get(template, "a").Visibility);
    }

    [Fact]
    public void Normalize_IsIdempotent()
    {
        var template = Template(Rule("cb", "true", "showField", "a"), Rule("yn", "true", "hideField", "a"));
        LegacyRulesetConverter.Normalize(template);
        var first = JsonSerializer.Serialize(template);

        LegacyRulesetConverter.Normalize(template);

        Assert.Equal(first, JsonSerializer.Serialize(template));
    }

    [Fact]
    public void PrepareForStorage_ConvertsAndReturnsTheWarnings_WithoutSettingThem()
    {
        var template = Template(Rule("cb", "true", "showField", "a"), Rule("yn", "true", "hideField", "a"));

        var warnings = LegacyRulesetConverter.PrepareForStorage(template);

        Assert.NotNull(Get(template, "a").Visibility);
        Assert.Null(template.ConversionWarnings);
        Assert.Equal(ConditionKeys.CurrentFormat, template.ConditionFormat);
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(warnings));
    }

    [Fact]
    public void PrepareForStorage_IgnoresWarningsSentByTheClient()
    {
        var template = Template();
        template.ConversionWarnings = [Warning("a", ConversionWarning.MixedShowHide)];

        var warnings = LegacyRulesetConverter.PrepareForStorage(template);

        Assert.Null(warnings);
        Assert.Null(template.ConversionWarnings);
    }

    private static ConversionWarning Warning(string targetId, string code) => new() { TargetId = targetId, Code = code };

    // "a" has the warning mixedShowHide, "b" has yesNoUnansweredChanged.
    private static TemplateModel StoredTemplate()
    {
        var template = Template(
            Rule("cb", "true", "showField", "a"), Rule("yn", "true", "hideField", "a"),
            Rule("yn", "false", "showField", "b"));
        template.ConversionWarnings = LegacyRulesetConverter.PrepareForStorage(template);
        return template;
    }

    // In the order of the converter
    private static readonly (string TargetId, string Code)[] StoredWarnings =
        [("b", ConversionWarning.YesNoUnansweredChanged), ("a", ConversionWarning.MixedShowHide)];

    [Fact]
    public void Normalize_WithoutRules_KeepsTheStoredWarnings()
    {
        var template = StoredTemplate();

        LegacyRulesetConverter.Normalize(template);

        Assert.Equal(StoredWarnings, Warnings(template));
    }

    [Fact]
    public void Normalize_WithoutRules_DropsStoredWarningsOfRemovedFields()
    {
        var template = StoredTemplate();
        template.Schema[0].Elements.RemoveAll(e => e.ID == "b");

        LegacyRulesetConverter.Normalize(template);

        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(template));

        template.Schema[0].Elements.RemoveAll(e => e.ID == "a");
        LegacyRulesetConverter.Normalize(template);

        Assert.Null(template.ConversionWarnings);
    }

    [Fact]
    public void UpdateWarnings_WithoutList_KeepsThePreviousWarnings()
    {
        var template = StoredTemplate();

        var result = LegacyRulesetConverter.UpdateWarnings(template, template.ConversionWarnings, open: null, fromRequest: null);

        Assert.Equal(StoredWarnings, Warnings(result));
    }

    [Fact]
    public void UpdateWarnings_FullList_KeepsAll()
    {
        var template = StoredTemplate();
        var open = template.ConversionWarnings!.Select(w => Warning(w.TargetId, w.Code)).ToList();

        var result = LegacyRulesetConverter.UpdateWarnings(template, template.ConversionWarnings, open, fromRequest: null);

        Assert.Equal(StoredWarnings, Warnings(result));
    }

    [Fact]
    public void UpdateWarnings_PartialList_KeepsOnlyThose_ComparingTheFieldIdCaseInsensitive()
    {
        var template = StoredTemplate();

        var result = LegacyRulesetConverter.UpdateWarnings(template, template.ConversionWarnings,
            [Warning("B", ConversionWarning.YesNoUnansweredChanged)], fromRequest: null);

        Assert.Equal(new[] { ("b", ConversionWarning.YesNoUnansweredChanged) }, Warnings(result));
    }

    [Fact]
    public void UpdateWarnings_EmptyList_RemovesAll()
    {
        var template = StoredTemplate();

        Assert.Empty(LegacyRulesetConverter.UpdateWarnings(template, template.ConversionWarnings, [], fromRequest: null));
    }

    [Fact]
    public void UpdateWarnings_CannotAddOrReviveWarnings()
    {
        var template = StoredTemplate();
        List<ConversionWarning> open =
        [
            Warning("a", ConversionWarning.MixedShowHide),
            Warning("a", ConversionWarning.CycleRemoved), // Wrong code
            Warning("c", ConversionWarning.MixedShowHide), // Field without a warning
            null!, // Broken client
        ];

        var result = LegacyRulesetConverter.UpdateWarnings(template, template.ConversionWarnings, open, fromRequest: null);
        Assert.Equal(new[] { ("a", ConversionWarning.MixedShowHide) }, Warnings(result));

        // A warning that was marked as done does not come back.
        Assert.Empty(LegacyRulesetConverter.UpdateWarnings(template, previous: null, open, fromRequest: null));
    }

    [Fact]
    public void UpdateWarnings_DropsWarningsOfRemovedFields()
    {
        var template = StoredTemplate();
        var previous = template.ConversionWarnings;
        template.Schema[0].Elements.RemoveAll(e => e.ID == "a");

        var result = LegacyRulesetConverter.UpdateWarnings(template, previous, open: null, fromRequest: null);

        Assert.Equal(new[] { ("b", ConversionWarning.YesNoUnansweredChanged) }, Warnings(result));
    }

    [Fact]
    public void UpdateWarnings_AddsTheWarningsOfRulesInTheRequest_WithoutDuplicates()
    {
        var template = StoredTemplate();
        var previous = template.ConversionWarnings;

        // Older apps send the old rules, but no list of warnings.
        var request = Template(Rule("yn", "false", "showField", "b"), Rule("cb", "true", "hideField", "c"), Rule("yn", "false", "hideField", "c"));
        var fromRequest = LegacyRulesetConverter.PrepareForStorage(request);

        var result = LegacyRulesetConverter.UpdateWarnings(request, previous, open: null, fromRequest);

        Assert.Equal(StoredWarnings.Append(("c", ConversionWarning.YesNoUnansweredChanged)), Warnings(result));
    }

    [Fact]
    public void Json_HasNewFormat_AndNoRuleset()
    {
        var template = Template(Rule("cb", "true", "hideField", "a"));
        LegacyRulesetConverter.Normalize(template);

        var json = JsonSerializer.Serialize(template);

        Assert.DoesNotContain("\"Ruleset\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"ConversionWarnings\"", json, StringComparison.Ordinal);
        Assert.Contains("\"ConditionFormat\":2", json, StringComparison.Ordinal);
        Assert.Contains("\"Visibility\":{\"Mode\":\"hideIf\",\"Match\":\"any\",\"Conditions\":[{\"FieldId\":\"cb\",\"Operator\":\"equals\",\"Value\":\"true\"}]}", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyJson_FromStorage_IsConverted()
    {
        // Old template, as stored in MinIO
        const string stored = """
            {"Name":"Alt","Schema":[{"Name":"K","Elements":[
              {"Name":"Trigger","ID":"t","Type":"YesNo"},{"Name":"Ziel","ID":"z","Type":"Text","Mandatory":true}],
              "Ruleset":[{"ID":"r1","TriggerFieldId":"t","Condition":{"Operator":"equals","Value":"true"},
                          "Actions":[{"Type":"showField","TargetFieldIds":["z"]},{"Type":"deactivateMandatory","TargetFieldIds":["z"]}]}]}]}
            """;
        var template = JsonSerializer.Deserialize<TemplateModel>(stored)!;

        LegacyRulesetConverter.Normalize(template);

        var target = Get(template, "z");
        Assert.Equal(ConditionKeys.ShowIf, target.Visibility!.Mode);
        AssertCondition(Assert.Single(target.MandatoryOffIf!.Conditions), "t", "true");
        Assert.Null(template.Schema[0].Ruleset);
    }

    private static void RunFilter(object value)
    {
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var context = new ResultExecutingContext(actionContext, [], new OkObjectResult(value), controller: new object());
        new NormalizeTemplateConditionsAttribute().OnResultExecuting(context);
    }

    [Fact]
    public void Filter_NormalizesEveryTemplateShapeInTheResponse()
    {
        var owners = new List<TemplateOwner>
        {
            new() { Id = "1", templateModel = Template(Rule("cb", "true", "hideField", "a")) },
            new() { Id = "2", templateModel = Template(Rule("yn", "true", "showField", "b")) },
        };
        var withGroups = new TemplateController.TemplateOwnerWithGroups { templateModel = Template(Rule("cb", "true", "hideField", "c")) };
        var predefined = new PredefinedTemplate { Id = "p", TemplateModel = Template(Rule("cb", "true", "hideField", "d")) };

        RunFilter(owners);
        RunFilter(new[] { withGroups });
        RunFilter(predefined);

        Assert.All(owners, o => Assert.Equal(ConditionKeys.CurrentFormat, o.templateModel.ConditionFormat));
        Assert.NotNull(Get(owners[0].templateModel, "a").Visibility);
        Assert.NotNull(Get(owners[1].templateModel, "b").Visibility);
        Assert.NotNull(Get(withGroups.templateModel, "c").Visibility);
        Assert.NotNull(Get(predefined.TemplateModel, "d").Visibility);
        Assert.All(owners.SelectMany(o => o.templateModel.Schema), s => Assert.Null(s.Ruleset));
    }

    [Fact]
    public void Filter_IgnoresOtherResults()
    {
        RunFilter("plain text");
        RunFilter(new { Id = "x" });
    }
}
