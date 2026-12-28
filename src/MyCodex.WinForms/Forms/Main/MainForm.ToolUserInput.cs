using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using MyCodex.Application.DTOs;
using MyCodex.WinForms.Controls;
using MyCodex.WinForms.Localization;

namespace MyCodex.WinForms.Forms
{
    public partial class MainForm
    {
        private async void ShowToolUserInputDialog(AppServerEventArgs request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.RequestId))
            {
                return;
            }

            try
            {
                var isMcpElicitation = string.Equals(request.EventType, "mcp_elicitation_requested", StringComparison.OrdinalIgnoreCase);
                if (request.ToolQuestions == null || request.ToolQuestions.Count == 0)
                {
                    if (isMcpElicitation && request.IsMcpElicitationConfirmation)
                    {
                        await ShowMcpElicitationConfirmationDialogAsync(request);
                    }
                    else
                    {
                        await _appServerClient.CancelToolUserInputRequestAsync(request.RequestId);
                        if (isMcpElicitation)
                        {
                            SetHighPriorityStatus(UiLocalization.Text(
                                "MainForm.Status.UnsupportedMcpInputCanceled",
                                "Unsupported MCP input request canceled"));
                        }
                    }

                    return;
                }

                if (!await WaitToPresentTargetInteractionAsync(request.RequestId)) return;
                string title = null;
                if (isMcpElicitation)
                {
                    title = request.IsMcpElicitationConfirmation
                        ? UiLocalization.Text("MainForm.McpElicitation.ConfirmationPrompt.Title", "MCP Confirmation")
                        : UiLocalization.Text("ToolUserInputForm.Title.McpElicitation", "MCP Request");
                }

                using (var form = new ToolUserInputForm(request.ToolQuestions, title,
                    isMcpElicitation ? request.Content : null, GetSubAgentRequesterName(request.ThreadId)))
                {
                    var registration = _remoteInteractionDialogs.Register(request.RequestId, delegate
                    {
                        if (!form.IsDisposed)
                        {
                            form.CloseAsExternallyResolved();
                        }
                    });
                    DialogResult result;
                    try
                    {
                        result = form.ShowDialog(this);
                    }
                    finally
                    {
                        registration.Dispose();
                    }

                    if (form.WasExternallyResolved)
                    {
                        return;
                    }

                    if (!await EnsureAppServerAvailableForActionAsync(UiLocalization.Text("MainForm.Action.SubmitToolInput", "Submit tool input")))
                    {
                        return;
                    }

                    if (result == DialogResult.OK)
                    {
                        await _appServerClient.ResolveToolUserInputRequestAsync(request.RequestId, form.Answers);
                    }
                    else
                    {
                        await _appServerClient.CancelToolUserInputRequestAsync(request.RequestId);
                    }
                }
            }
            catch (Exception ex)
            {
                AddChatHistoryItem(GetErrorSenderText(), ex.Message, ChatHistoryCategory.Error);
                SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.ToolInputResponseFailed", "Tool input response failed"));
            }
        }

        private async Task ShowMcpElicitationConfirmationDialogAsync(AppServerEventArgs request)
        {
            if (!await WaitToPresentTargetInteractionAsync(request.RequestId)) return;
            var serverName = string.IsNullOrWhiteSpace(request.McpServerName)
                ? UiLocalization.Text("MainForm.McpElicitation.UnknownServer", "MCP server")
                : request.McpServerName;
            var prompt = string.IsNullOrWhiteSpace(request.Details)
                ? UiLocalization.Text(
                    "MainForm.McpElicitation.ConfirmationPrompt.NoMessage",
                    "This MCP server is requesting permission to continue.")
                : request.Details.Trim();
            var message = string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                UiLocalization.Text(
                    "MainForm.McpElicitation.ConfirmationPrompt.Template",
                    "{0} requests confirmation:\r\n\r\n{1}\r\n\r\nAllow it to continue?"),
                serverName,
                prompt);
            await McpElicitationFlow.RunConfirmationAsync(
                () => MessageBox.Show(
                    this,
                    SubAgentDisplayPlanner.WithRequester(GetSubAgentRequesterName(request.ThreadId), message),
                    UiLocalization.Text("MainForm.McpElicitation.ConfirmationPrompt.Title", "MCP Confirmation"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes,
                () => EnsureAppServerAvailableForActionAsync(UiLocalization.Text("MainForm.Action.SubmitToolInput", "Submit tool input")),
                () => _appServerClient.ResolveToolUserInputRequestAsync(request.RequestId, new Dictionary<string, string[]>(StringComparer.Ordinal)),
                () => _appServerClient.CancelToolUserInputRequestAsync(request.RequestId));
        }

        private async void ShowMcpElicitationUrlDialog(AppServerEventArgs request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.RequestId))
            {
                return;
            }

            try
            {
                if (!await WaitToPresentTargetInteractionAsync(request.RequestId)) return;
                var serverName = string.IsNullOrWhiteSpace(request.McpServerName)
                    ? UiLocalization.Text("MainForm.McpElicitation.UnknownServer", "MCP server")
                    : request.McpServerName;
                await McpElicitationFlow.RunUrlAsync(
                    request.Url,
                    allowedUrl => MessageBox.Show(
                        this,
                        SubAgentDisplayPlanner.WithRequester(GetSubAgentRequesterName(request.ThreadId), string.Format(
                            System.Globalization.CultureInfo.CurrentCulture,
                            UiLocalization.Text("MainForm.McpElicitation.UrlPrompt.Template", "{0} wants to open this URL:\r\n\r\n{1}\r\n\r\nOpen it and continue?"),
                            serverName,
                            allowedUrl)),
                        UiLocalization.Text("MainForm.McpElicitation.UrlPrompt.Title", "MCP Request"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) == DialogResult.Yes,
                    () => EnsureAppServerAvailableForActionAsync(UiLocalization.Text("MainForm.Action.SubmitToolInput", "Submit tool input")),
                    ExternalUrlLauncher.Open,
                    () => _appServerClient.ResolveToolUserInputRequestAsync(request.RequestId, new Dictionary<string, string[]>(StringComparer.Ordinal)),
                    () => _appServerClient.CancelToolUserInputRequestAsync(request.RequestId));
            }
            catch (Exception ex)
            {
                AddChatHistoryItem(GetErrorSenderText(), ex.Message, ChatHistoryCategory.Error);
                SetHighPriorityStatus(UiLocalization.Text("MainForm.Status.ToolInputResponseFailed", "Tool input response failed"));
            }
        }
    }
}
