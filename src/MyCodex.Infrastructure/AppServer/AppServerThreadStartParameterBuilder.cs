using System;
using System.Collections.Generic;
using System.Linq;
using MyCodex.Application.Services;
using MyCodex.Domain.Enums;

namespace MyCodex.Infrastructure.AppServer
{
    public static class AppServerThreadStartParameterBuilder
    {
        public static IDictionary<string, object> Build(
            string serverWorkspacePath,
            ApprovalMode? approvalMode,
            string modelId,
            string reasoningEffort)
        {
            var parameters = new Dictionary<string, object>
            {
                { "cwd", serverWorkspacePath },
                { "experimentalRawEvents", false },
                { "persistExtendedHistory", false }
            };

            if (approvalMode.HasValue)
            {
                parameters["approvalPolicy"] = MapApprovalPolicy(approvalMode.Value);
                parameters["approvalsReviewer"] = MapApprovalsReviewer(approvalMode.Value);
                parameters["sandbox"] = MapSandboxMode(approvalMode.Value);
            }

            AppServerJsonValue.AddOptionalString(parameters, "model", modelId);
            AppServerJsonValue.AddOptionalString(parameters, "effort", reasoningEffort);

            return parameters;
        }

        internal static string[] ApplyRoots(IDictionary<string, object> parameters, string[] additionalDirectories,
            Func<string, string, string> mapPath)
        {
            var primary = (string)parameters["cwd"];
            if (additionalDirectories == null) return new[] { primary };

            var roots = new List<string> { primary };
            foreach (var path in additionalDirectories)
            {
                WorkspaceService.ValidateDirectory(path);
                var mapped = mapPath(path, "additional directory");
                WorkspaceService.ValidateDirectory(mapped, WorkspacePathUtilities.LooksLikeUnixAbsolutePath(primary));
                if (!roots.Any(root => WorkspaceService.SameDirectory(root, mapped)))
                    roots.Add(mapped);
            }

            // An explicit primary-only list clears roots retained by a previously loaded thread.
            var result = roots.ToArray();
            parameters["runtimeWorkspaceRoots"] = result;
            return result;
        }

        internal static IDictionary<string, object> BuildSandboxPolicy(ApprovalMode approvalMode, string[] roots)
        {
            switch (approvalMode)
            {
                case ApprovalMode.ReadOnly:
                case ApprovalMode.Custom:
                    return new Dictionary<string, object>
                    {
                        { "type", "readOnly" },
                        { "access", new Dictionary<string, object> { { "type", "fullAccess" } } },
                        { "networkAccess", false }
                    };
                case ApprovalMode.FullAccess:
                case ApprovalMode.FullAccessAutoApprove:
                    return new Dictionary<string, object> { { "type", "dangerFullAccess" } };
                default:
                    return new Dictionary<string, object>
                    {
                        { "type", "workspaceWrite" },
                        { "writableRoots", roots },
                        { "readOnlyAccess", new Dictionary<string, object> { { "type", "fullAccess" } } },
                        { "networkAccess", false },
                        { "excludeTmpdirEnvVar", false },
                        { "excludeSlashTmp", false }
                    };
            }
        }

        internal static string MapApprovalsReviewer(ApprovalMode approvalMode)
        {
            return "user";
        }

        private static string MapApprovalPolicy(ApprovalMode approvalMode)
        {
            return "on-request";
        }

        private static string MapSandboxMode(ApprovalMode approvalMode)
        {
            switch (approvalMode)
            {
                case ApprovalMode.ReadOnly:
                case ApprovalMode.Custom:
                    return "read-only";
                case ApprovalMode.FullAccess:
                case ApprovalMode.FullAccessAutoApprove:
                    return "danger-full-access";
                default:
                    return "workspace-write";
            }
        }
    }
}
