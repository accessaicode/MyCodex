using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using MyCodex.Application.RemoteRelay;

namespace MyCodex.Infrastructure.RemoteRelay
{
    internal static class VaultCrypto
    {
        private static readonly CngSecureRemoteCrypto Crypto = new CngSecureRemoteCrypto();
        internal static string Encode(byte[] value) => SecureRemoteBase64Url.Encode(value);
        internal static byte[] Decode(string value) => SecureRemoteBase64Url.Decode(value);
        internal static string Number(long n) => n.ToString(CultureInfo.InvariantCulture);
        internal static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
        internal static byte[] Random(int n) { var result = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(result); return result; }
        internal static void Clear(byte[] b) { if (b != null) Array.Clear(b, 0, b.Length); }
        internal static string Context(params string[] parts)
        {
            if (parts.Any(p => string.IsNullOrEmpty(p) || p.Contains("\n") || p.Contains("\r"))) throw new FormatException("Invalid vault context.");
            return "mycodex-vault-v1\n" + string.Join("\n", parts);
        }
        internal static byte[] Seal(byte[] key, byte[] plain, string context)
        {
            var nonce = Random(12);
            var data = Crypto.EncryptAesGcm(key, nonce, plain, Bytes(context), out var tag);
            return nonce.Concat(data).Concat(tag).ToArray();
        }
        internal static byte[] Open(byte[] key, byte[] blob, string context)
        {
            if (blob.Length < 28) throw new CryptographicException("Invalid vault envelope.");
            return Crypto.DecryptAesGcm(key, blob.Take(12).ToArray(), blob.Skip(12).Take(blob.Length - 28).ToArray(),
                blob.Skip(blob.Length - 16).ToArray(), Bytes(context));
        }
        private static byte[] EnvelopeKey(byte[] shared, string context) => Crypto.HkdfSha256(shared, Array.Empty<byte>(), Bytes(context), 32);
        internal static string Wrap(byte[] entryKey, string agreementKey, string context)
        {
            using (var ephemeral = Crypto.CreateEphemeralAgreementKey())
            {
                var pub = CngSecureRemoteCrypto.ExportSec1PublicKey(ephemeral);
                var shared = Crypto.DeriveAgreement(ephemeral, Decode(agreementKey));
                var key = EnvelopeKey(shared, context);
                try { return Encode(pub.Concat(Seal(key, entryKey, context)).ToArray()); }
                finally { Clear(shared); Clear(key); }
            }
        }
        internal static byte[] Unwrap(CngRemoteIdentityStore identity, string wrapped, string context)
        {
            var blob = Decode(wrapped);
            if (blob.Length != 125) throw new CryptographicException("Invalid device envelope.");
            var shared = identity.DeriveAgreement(blob.Take(65).ToArray());
            var key = EnvelopeKey(shared, context);
            try { return Open(key, blob.Skip(65).ToArray(), context); }
            finally { Clear(key); Clear(shared); }
        }
    }
}
