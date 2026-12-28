using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MyCodex.Infrastructure.Updates
{
    // The installer tools also compile this file with Windows PowerShell 5.1.
    public static class WindowsReleaseSignature
    {
        public const string Publisher = "Customized Little Blind (Hangzhou) Technology Co., Ltd";

        // SHA-256 over the DER certificate. Ship the next pin before replacing the signing certificate.
        private static readonly string[] TrustedSigners =
        {
            "42AE47FE55E54997B6FAACAAAA6DC3A077F942B497B89F2A4F1622B80119BE2C"
        };

        public static bool IsInstaller(string path, string version)
        {
            if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                return false;

            using (File.OpenRead(path))
            {
                if (!IsSigned(path)) return false;
                var info = FileVersionInfo.GetVersionInfo(path);
                return !string.IsNullOrEmpty(version) && (info.ProductName ?? "").Trim() == "MyCodex" &&
                    (info.FileDescription ?? "").Trim() == "MyCodex Setup" &&
                    (info.CompanyName ?? "").Trim() == Publisher && (info.ProductVersion ?? "").Trim() == version;
            }
        }

        public static bool IsSigned(string path)
        {
            var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var data = new TrustData
            {
                Size = Marshal.SizeOf(typeof(TrustData)),
                UiChoice = 2, // WTD_UI_NONE
                RevocationChecks = 1, // WTD_REVOKE_WHOLECHAIN
                UnionChoice = 1, // WTD_CHOICE_FILE
                StateAction = 1, // WTD_STATEACTION_VERIFY
                ProviderFlags = 0x80 // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
            };
            var file = new TrustFile { Size = Marshal.SizeOf(typeof(TrustFile)) };
            data.File = Marshal.AllocHGlobal(file.Size);
            try
            {
                file.Path = Marshal.StringToCoTaskMemUni(Path.GetFullPath(path));
                Marshal.StructureToPtr(file, data.File, false);
                if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0 || data.State == IntPtr.Zero)
                    return false;

                // Use the signer Windows actually verified, including its timestamp.
                var provider = WTHelperProvDataFromStateData(data.State);
                if (provider == IntPtr.Zero) return false;
                var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
                var timestamp = WTHelperGetProvSignerFromChain(provider, 0, true, 0);
                if (signer == IntPtr.Zero || timestamp == IntPtr.Zero ||
                    WTHelperGetProvCertFromChain(timestamp, 0) == IntPtr.Zero) return false;
                var certificate = WTHelperGetProvCertFromChain(signer, 0);
                if (certificate == IntPtr.Zero) return false;
                var header = (ProviderCertificate)Marshal.PtrToStructure(certificate, typeof(ProviderCertificate));
                using (var leaf = new X509Certificate2(header.Context))
                using (var hash = SHA256.Create())
                {
                    var fingerprint = BitConverter.ToString(hash.ComputeHash(leaf.RawData)).Replace("-", "");
                    return Array.IndexOf(TrustedSigners, fingerprint) >= 0;
                }
            }
            finally
            {
                if (data.State != IntPtr.Zero)
                {
                    data.StateAction = 2; // WTD_STATEACTION_CLOSE
                    WinVerifyTrust(new IntPtr(-1), ref action, ref data);
                }
                Marshal.FreeCoTaskMem(file.Path);
                Marshal.FreeHGlobal(data.File);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustFile
        {
            public int Size;
            public IntPtr Path, Handle, KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public int Size;
            public IntPtr PolicyCallbackData, SipClientData;
            public int UiChoice, RevocationChecks, UnionChoice;
            public IntPtr File;
            public int StateAction;
            public IntPtr State, Url;
            public int ProviderFlags, UiContext;
            public IntPtr SignatureSettings;
        }

        // Only the first two fields of CRYPT_PROVIDER_CERT are needed.
        [StructLayout(LayoutKind.Sequential)]
        private struct ProviderCertificate
        {
            public int Size;
            public IntPtr Context;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

        [DllImport("wintrust.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);

        [DllImport("wintrust.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, int index, bool counterSigner, int counterIndex);

        [DllImport("wintrust.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, int index);
    }
}
