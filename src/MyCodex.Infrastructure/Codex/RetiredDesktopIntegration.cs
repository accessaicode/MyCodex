using System;
using System.Collections.Generic;
using MyCodex.Infrastructure.AppServer;

namespace MyCodex.Infrastructure.Codex
{
    // Old plugins and thread overrides may outlive the removed host. Never edit the shared user config.
    internal static class RetiredDesktopIntegration
    {
        internal const string PluginId = "computer-use@mycodex-computer-use";
        internal const string LegacyPluginId = "computer-use@openai-bundled";

        internal static IDictionary<string, object> Suppress(IDictionary<string, object> config,
            IDictionary<string, object> overrides)
        {
            var result = Copy(overrides);
            var servers = Copy(AppServerJsonValueReader.GetDictionary(result, "mcp_servers"));
            var node = Copy(AppServerJsonValueReader.GetDictionary(AppServerJsonValueReader.GetDictionary(config, "mcp_servers"), "node_repl"));
            foreach (var pair in AppServerJsonValueReader.GetDictionary(servers, "node_repl")) node[pair.Key] = pair.Value;
            var env = AppServerJsonValueReader.GetDictionary(node, "env");
            var pipe = AppServerJsonValueReader.GetString(env, "SKY_CUA_NATIVE_PIPE_DIRECTORY");
            if (AppServerJsonValueReader.GetString(env, "SKY_CUA_NATIVE_PIPE") == "1" &&
                pipe != null && pipe.StartsWith(@"\\.\pipe\mycodex-cua-", StringComparison.Ordinal))
            {
                node["enabled"] = false;
                servers["node_repl"] = node;
                result["mcp_servers"] = servers;
            }
            var plugins = Copy(AppServerJsonValueReader.GetDictionary(result, "plugins"));
            foreach (var id in new[] { PluginId, LegacyPluginId })
            {
                var plugin = Copy(AppServerJsonValueReader.GetDictionary(AppServerJsonValueReader.GetDictionary(config, "plugins"), id));
                foreach (var pair in AppServerJsonValueReader.GetDictionary(plugins, id)) plugin[pair.Key] = pair.Value;
                if (!plugin.TryGetValue("enabled", out var enabled) || !Equals(enabled, true)) continue;
                plugin["enabled"] = false;
                plugins[id] = plugin;
                result["plugins"] = plugins;
            }
            var instructions = result.TryGetValue("developer_instructions", out var explicitValue)
                ? explicitValue : AppServerJsonValueReader.GetString(config, "developer_instructions");
            if (instructions is string text)
            {
                var cleaned = RemoveRoutingInstructions(text);
                if (cleaned != text) result["developer_instructions"] = cleaned;
            }
            return result.Count == 0 && overrides == null ? null : result;
        }

        internal static string RemoveRoutingInstructions(string text)
        {
            const string heading = "# MyCodex UI tool routing";
            const string introduction = "Use the capabilities configured for this conversation. Generic upstream tool descriptions can describe additional providers that this host has not enabled.";
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var removed = false;
            var kept = new List<string>();
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index] != heading || index + 1 >= lines.Length || lines[index + 1] != introduction)
                { kept.Add(lines[index]); continue; }
                removed = true;
                index++;
                while (index + 1 < lines.Length && IsOwnedRoutingLine(lines[index + 1])) index++;
            }
            return removed ? string.Join(text.Contains("\r\n") ? "\r\n" : "\n", kept).TrimEnd('\r', '\n') : text;
        }

        private static bool IsOwnedRoutingLine(string line)
        {
            return line == "For Windows desktop interfaces, including Settings, system dialogs and browser-internal pages, use the node_repl MCP server (mcp__node_repl__js) with @oai/sky, following the installed computer-use skill. That server owns the authorized desktop connection." ||
                line == "For Windows desktop interfaces, including system dialogs and browser-internal pages, use the node_repl MCP server (mcp__node_repl__js) with @oai/sky, following the installed computer-use skill. That server owns the authorized desktop connection. Some packaged system apps, such as Windows Settings, expose no window that Computer Use can target; if launch_app reports that, tell the user instead of relaunching or switching to other UI automation." ||
                line == "Native desktop control is unavailable in this conversation. Do not claim to inspect Windows interfaces through a browser tool." ||
                line == "The cua_repl MCP server (mcp__cua_repl__js) is configured for external browser pages only. Its sky RPC service is intentionally absent. Use it for Edge/Chrome web pages; native window APIs and nodeRepl.rpc('sky', ...) belong to node_repl instead." ||
                line == "The cua_repl MCP server (mcp__cua_repl__js) is configured for external browser pages only. Use it for Edge/Chrome web pages." ||
                line == "If cua_repl reports 'Trusted RPC service is not configured: sky', this is the wrong tool for native inspection, not evidence that the desktop connection is broken. Continue the pending read-only inspection through node_repl while preserving the user's requested target and observation limits. Do not repeat an input action or use shell-based UI automation as a fallback.";
        }

        private static Dictionary<string, object> Copy(IDictionary<string, object> values)
        {
            return values == null ? new Dictionary<string, object>(StringComparer.Ordinal)
                : new Dictionary<string, object>(values, StringComparer.Ordinal);
        }
    }
}
