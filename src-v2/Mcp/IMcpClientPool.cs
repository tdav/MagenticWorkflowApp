using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Mcp;

/// <summary>
/// Local seam over <c>ModelContextProtocol.Client.McpClient</c>: lets unit tests substitute a
/// stub for the real MCP connection. In production, wraps <see cref="ModelContextProtocol.Client.McpClient"/>.
/// </summary>
public interface IMcpClient : IAsyncDisposable
{
    Task<IReadOnlyList<AITool>> ListToolsAsync(CancellationToken cancellationToken = default);
}

public interface IMcpClientPool : IAsyncDisposable
{
    Task RegisterServersAsync(IReadOnlyList<McpServerConfiguration> servers, CancellationToken ct = default);
    Task<IReadOnlyList<AITool>> GetToolsAsync(IReadOnlyList<string> serverNames, CancellationToken ct = default);
}
