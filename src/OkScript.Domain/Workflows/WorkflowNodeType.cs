namespace OkScript.Domain.Workflows;

/// <summary>
/// Canonical node type names. WorkflowNode.Type remains a string so existing v1.6
/// worker names ("ldplayer-adb", "okscript-task", "vision-analyze") stay compatible.
/// </summary>
public static class WorkflowNodeType
{
    public const string Start = "start";
    public const string End = "end";
    public const string AdbAction = "ldplayer-adb";
    public const string OkScriptTask = "okscript-task";
    public const string VisionAnalyze = "vision-analyze";
    public const string If = "if";
    public const string Loop = "loop";
    public const string Wait = "wait";
    public const string Verify = "verify";

    public static readonly IReadOnlyList<string> All =
    [
        Start, End, AdbAction, OkScriptTask, VisionAnalyze, If, Loop, Wait, Verify
    ];

    public static bool IsKnown(string? type) =>
        !string.IsNullOrWhiteSpace(type) &&
        All.Contains(type.Trim(), StringComparer.OrdinalIgnoreCase);
}

/// <summary>Conventional port names for control-flow nodes.</summary>
public static class WorkflowPort
{
    public const string In = "in";
    public const string Out = "out";
    public const string True = "true";
    public const string False = "false";
    public const string Body = "body";
    public const string Done = "done";
    public const string Error = "error";
}
