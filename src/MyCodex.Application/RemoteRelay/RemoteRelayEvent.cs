using System.Collections.Generic;

namespace MyCodex.Application.RemoteRelay
{
    public sealed class RemoteRelayEvent
    {
        public RemoteRelayEvent()
        {
            SchemaVersion = 1;
            PayloadType = RemoteRelayPayloadTypes.Event;
            Payload = new Dictionary<string, object>();
        }

        public int SchemaVersion { get; set; }

        public string PayloadType { get; set; }

        public string EventType { get; set; }

        public string RequestId { get; set; }

        public string OperationId { get; set; }

        public Dictionary<string, object> Payload { get; set; }

        // The Cloud task reminder (push notification) only: the conversation title and the text
        // to show, such as the final reply. Controllers never receive these two fields, because
        // RemoteRelayPayloadJsonSerializer.SerializeEvent lists the fields it sends.
        public string NoticeTitle { get; set; }

        public string NoticeText { get; set; }
    }
}
