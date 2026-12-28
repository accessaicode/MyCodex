namespace MyCodex.Application.DTOs
{
    /// <summary>Who owns an MCP server definition, and therefore where it can be changed.</summary>
    public enum McpServerOwnership
    {
        Runtime,
        AuthenticationCenter,
        UserConfig,
        ProjectConfig,
        Policy,
        Plugin
    }
}
