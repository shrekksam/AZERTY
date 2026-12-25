using System.Text.Json;
using OkScript.Infrastructure;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class McpRunRecordTests
{
    [Fact]
    public void FromToolResult_ParsesJsonTextContentReturnedByOkScript()
    {
        var result = new McpToolCallResult
        {
            Content = [JsonSerializer.SerializeToElement(new
            {
                type = "text",
                text = """{"run_id":"a1b2","state":"queued","phase":"loading","log_path":"C:/logs/run.log"}"""
            })]
        };

        var record = McpRunRecord.FromToolResult(result);

        Assert.Equal("a1b2", record.RunId);
        Assert.Equal("queued", record.State);
        Assert.Equal("loading", record.Phase);
        Assert.False(record.IsTerminal);
    }

    [Fact]
    public void FromToolResult_ParsesStructuredContentAndTerminalState()
    {
        using var document = JsonDocument.Parse("""{"run_id":"c3d4","state":"failed","phase":"running","error":"AssertionError"}""");
        var result = new McpToolCallResult { StructuredContent = document.RootElement.Clone() };

        var record = McpRunRecord.FromToolResult(result);

        Assert.True(record.IsTerminal);
        Assert.Equal("failed", record.State);
        Assert.Equal("AssertionError", record.Error);
    }

    [Fact]
    public void FromToolResult_RejectsMissingRunId()
    {
        var result = new McpToolCallResult
        {
            Content = [JsonSerializer.SerializeToElement(new { type = "text", text = """{"state":"queued"}""" })]
        };
        Assert.Throws<McpProtocolException>(() => McpRunRecord.FromToolResult(result));
    }
}
