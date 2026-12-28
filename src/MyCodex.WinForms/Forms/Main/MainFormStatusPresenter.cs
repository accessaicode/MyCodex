using MyCodex.Application.DTOs;
using MyCodex.WinForms.Theming;

namespace MyCodex.WinForms.Forms
{
    internal static class MainFormStatusPresenter
    {
        internal static string GetEventStatusText(AppServerEventRoute route, AppServerEventArgs status)
        {
            return route == AppServerEventRoute.CommandCompleted
                ? ActivityCommandTextFormatter.CompactCompletionText(status.Content, status.CommandText, status.WorkingDirectory)
                : status.Content;
        }

        internal static UiTheme.StatusType DetermineStatusType(string statusText)
        {
            var lowerText = statusText.ToLowerInvariant();

            // Error indicators
            if (lowerText.Contains("error") || lowerText.Contains("failed") || lowerText.Contains("失败"))
            {
                return UiTheme.StatusType.Error;
            }

            // Processing indicators
            if (lowerText.Contains("processing") || lowerText.Contains("loading") ||
                lowerText.Contains("waiting") || lowerText.Contains("正在") ||
                lowerText.Contains("处理中"))
            {
                return UiTheme.StatusType.Processing;
            }

            // Default to Ready
            return UiTheme.StatusType.Ready;
        }
    }
}
