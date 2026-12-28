using System.Collections.Generic;

namespace MyCodex.Application.DTOs
{
    public class AppServerThreadDetails : AppServerThreadSummary
    {
        public AppServerThreadDetails()
        {
            Messages = new List<AppServerThreadMessage>();
            TurnStatuses = new Dictionary<string, string>(System.StringComparer.Ordinal);
        }

        public List<AppServerEventArgs> Activities { get; } = new List<AppServerEventArgs>();

        /// <summary>Activity-list events rebuilt from the history, in turn and item order.</summary>
        public List<AppServerEventArgs> ActivityEvents { get; } = new List<AppServerEventArgs>();

        public int TurnCount { get; set; }

        public List<AppServerThreadMessage> Messages { get; }

        public Dictionary<string, string> TurnStatuses { get; }
    }
}
