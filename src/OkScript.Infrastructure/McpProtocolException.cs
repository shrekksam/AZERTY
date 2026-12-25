namespace OkScript.Infrastructure;

public sealed class McpProtocolException : Exception
{
    public int? ErrorCode { get; }
    public string? ErrorData { get; }

    public McpProtocolException(string message, int? errorCode = null, string? errorData = null)
        : base(message)
    {
        ErrorCode = errorCode;
        ErrorData = errorData;
    }
}
