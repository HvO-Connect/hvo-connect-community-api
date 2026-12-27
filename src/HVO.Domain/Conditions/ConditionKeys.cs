namespace HVO.Domain.Conditions;

public static class ConditionKeys
{
    // Format of the conditions in every returned template. The app deletes local copies without it.
    public const int CurrentFormat = 2;

    // Hidden until the conditions are met
    public const string ShowIf = "showIf";

    // Visible until the conditions are met
    public const string HideIf = "hideIf";

    public const string MatchAll = "all";
    public const string MatchAny = "any";

    public const string OperatorEquals = "equals";
    public const string ValueTrue = "true";
    public const string ValueFalse = "false";
}
