namespace OkScript.Application.Conditions;

public sealed class ConditionEvaluationException : Exception
{
    public ConditionEvaluationException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}
