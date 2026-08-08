namespace CurveAlign.Compute.Node.Services;

public sealed class NodeProtocolException(
    int statusCode,
    string code,
    string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}
