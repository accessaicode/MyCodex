namespace MyCodex.Application.Capabilities
{
    public static class BrowserUseToolInstructionComposer
    {
        public static string Compose(string existingInstructions)
        {
            const string instructions = "The MyCodex cua_repl MCP server (mcp__cua_repl__js) supports external web pages in Edge and Chrome. Windows desktop interfaces, browser chrome and browser-internal pages are outside this tool's capabilities.";
            if (!string.IsNullOrEmpty(existingInstructions) && existingInstructions.Contains(instructions)) return existingInstructions;
            return string.IsNullOrEmpty(existingInstructions) ? instructions : existingInstructions + "\n\n" + instructions;
        }
    }
}
