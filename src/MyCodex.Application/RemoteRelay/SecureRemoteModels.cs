using System.Runtime.Serialization;

namespace MyCodex.Application.RemoteRelay
{
    public enum RemoteBindingState
    {
        Pending,
        Active,
        Revoked
    }

    [DataContract]
    public sealed class RemoteDeviceBinding
    {
        [DataMember(Name = "claimId")]
        public string ClaimId { get; set; }

        [DataMember(Name = "tenantId")]
        public string TenantId { get; set; }

        [DataMember(Name = "hostId")]
        public string HostId { get; set; }

        [DataMember(Name = "deviceId")]
        public string DeviceId { get; set; }

        [DataMember(Name = "deviceName")]
        public string DeviceName { get; set; }

        [DataMember(Name = "platform")]
        public string Platform { get; set; }

        [DataMember(Name = "deviceSigningPublicKey")]
        public string DeviceSigningPublicKey { get; set; }

        [DataMember(Name = "deviceAgreementPublicKey")]
        public string DeviceAgreementPublicKey { get; set; }

        [DataMember(Name = "deviceKeyVersion")]
        public int DeviceKeyVersion { get; set; }

        [DataMember(Name = "bindingVersion")]
        public int BindingVersion { get; set; }

        [DataMember(Name = "state")]
        public RemoteBindingState State { get; set; }

        [DataMember(Name = "approvalHeader")]
        public string ApprovalHeader { get; set; }

        [DataMember(Name = "approvalNonce")]
        public string ApprovalNonce { get; set; }

        [DataMember(Name = "approvalCiphertext")]
        public string ApprovalCiphertext { get; set; }
    }

    public sealed class RemoteEndpointIdentity
    {
        public string IdentityId { get; set; }

        public int KeyVersion { get; set; }

        public string SigningPublicKey { get; set; }

        public string AgreementPublicKey { get; set; }
    }

    [DataContract]
    public sealed class AuthChallenge
    {
        [DataMember(Name = "protocolVersion")]
        public long ProtocolVersion { get; set; }

        [DataMember(Name = "relayFingerprint")]
        public string RelaySigningKeyFingerprint { get; set; }

        [DataMember(Name = "challengeId")]
        public string ChallengeId { get; set; }

        [DataMember(Name = "challenge")]
        public string Challenge { get; set; }

        [DataMember(Name = "subjectType")]
        public string SubjectType { get; set; }

        [DataMember(Name = "subjectId")]
        public string SubjectId { get; set; }

        [DataMember(Name = "tenantId")]
        public string TenantId { get; set; }

        [DataMember(Name = "hostId")]
        public string HostId { get; set; }

        [DataMember(Name = "deviceId")]
        public string DeviceId { get; set; }

        [DataMember(Name = "purpose")]
        public string Purpose { get; set; }

        [DataMember(Name = "issuedAt")]
        public long IssuedAt { get; set; }

        [DataMember(Name = "expiresAt")]
        public long ExpiresAt { get; set; }

        [DataMember(Name = "relaySignature")]
        public string RelaySignature { get; set; }
    }

    [DataContract]
    public sealed class SessionHello
    {
        [DataMember(Name = "protocolVersion")]
        public long ProtocolVersion { get; set; }

        [DataMember(Name = "frameType")]
        public string FrameType { get; set; }

        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; }

        [DataMember(Name = "tenantId")]
        public string TenantId { get; set; }

        [DataMember(Name = "hostId")]
        public string HostId { get; set; }

        [DataMember(Name = "deviceId")]
        public string DeviceId { get; set; }

        [DataMember(Name = "direction")]
        public string Direction { get; set; }

        [DataMember(Name = "bindingVersion")]
        public long BindingVersion { get; set; }

        [DataMember(Name = "keyVersion")]
        public long KeyVersion { get; set; }

        [DataMember(Name = "ephemeralPublicKey")]
        public string EphemeralPublicKey { get; set; }

        [DataMember(Name = "nonce")]
        public string Nonce { get; set; }

        [DataMember(Name = "createdAt")]
        public long CreatedAt { get; set; }

        [DataMember(Name = "signature")]
        public string Signature { get; set; }
    }

    [DataContract]
    public sealed class SecureRelayEnvelope
    {
        [DataMember(Name = "protocolVersion")]
        public long ProtocolVersion { get; set; }

        [DataMember(Name = "frameType")]
        public string FrameType { get; set; }

        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; }

        [DataMember(Name = "tenantId")]
        public string TenantId { get; set; }

        [DataMember(Name = "hostId")]
        public string HostId { get; set; }

        [DataMember(Name = "deviceId")]
        public string DeviceId { get; set; }

        [DataMember(Name = "direction")]
        public string Direction { get; set; }

        [DataMember(Name = "kind")]
        public string Kind { get; set; }

        [DataMember(Name = "messageId")]
        public string MessageId { get; set; }

        [DataMember(Name = "sequence")]
        public ulong Sequence { get; set; }

        [DataMember(Name = "createdAt")]
        public long CreatedAt { get; set; }

        [DataMember(Name = "payloadEncoding")]
        public string PayloadEncoding { get; set; }

        [DataMember(Name = "nonce")]
        public string Nonce { get; set; }

        [DataMember(Name = "ciphertext")]
        public string Ciphertext { get; set; }
    }

    [DataContract]
    public sealed class SessionConfirmationFrame
    {
        [DataMember(Name = "protocolVersion")]
        public long ProtocolVersion { get; set; }

        [DataMember(Name = "frameType")]
        public string FrameType { get; set; }

        [DataMember(Name = "sessionId")]
        public string SessionId { get; set; }

        [DataMember(Name = "tenantId")]
        public string TenantId { get; set; }

        [DataMember(Name = "hostId")]
        public string HostId { get; set; }

        [DataMember(Name = "deviceId")]
        public string DeviceId { get; set; }

        [DataMember(Name = "direction")]
        public string Direction { get; set; }

        [DataMember(Name = "senderRole")]
        public string SenderRole { get; set; }

        [DataMember(Name = "confirmation")]
        public string Confirmation { get; set; }
    }
}
