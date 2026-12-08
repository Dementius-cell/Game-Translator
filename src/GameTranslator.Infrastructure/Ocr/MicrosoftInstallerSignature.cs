using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace GameTranslator.Infrastructure.Ocr;

internal static class MicrosoftInstallerSignature
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    public static bool IsValid(string path)
    {
        var pathPointer = Marshal.StringToCoTaskMemUni(path);
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        try
        {
            Marshal.StructureToPtr(new TrustFile { Size = Marshal.SizeOf<TrustFile>(), Path = pathPointer }, filePointer, false);
            var request = new TrustData
            {
                Size = Marshal.SizeOf<TrustData>(),
                UiChoice = 2,
                RevocationChecks = 1,
                UnionChoice = 1,
                File = filePointer,
                StateAction = 1,
            };
            var action = GenericVerifyV2;
            var noInteractiveWindow = new IntPtr(-1);
            try
            {
                return WinVerifyTrust(noInteractiveWindow, ref action, ref request) == 0
                    && IsMicrosoftPublisher(request.StateData);
            }
            finally
            {
                request.StateAction = 2;
                WinVerifyTrust(noInteractiveWindow, ref action, ref request);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(filePointer);
            Marshal.FreeCoTaskMem(pathPointer);
        }
    }

    private static bool IsMicrosoftPublisher(IntPtr state)
    {
        if (state == IntPtr.Zero)
            return false;
        var provider = WTHelperProvDataFromStateData(state);
        if (provider == IntPtr.Zero)
            return false;
        var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
        if (signer == IntPtr.Zero)
            return false;
        var certificate = WTHelperGetProvCertFromChain(signer, 0);
        if (certificate == IntPtr.Zero)
            return false;

        var context = Marshal.PtrToStructure<ProviderCertificate>(certificate).Context;
        if (context == IntPtr.Zero)
            return false;
        var encoded = Marshal.PtrToStructure<CertificateContext>(context);
        if (encoded.Bytes == IntPtr.Zero || encoded.Size is <= 0 or > 1_000_000)
            return false;
        var bytes = new byte[encoded.Size];
        Marshal.Copy(encoded.Bytes, bytes, 0, bytes.Length);
        try
        {
            using var publisher = X509CertificateLoader.LoadCertificate(bytes);
            return publisher.GetNameInfo(X509NameType.SimpleName, forIssuer: false) == "Microsoft Corporation"
                && publisher.SubjectName.Name?.Contains("O=Microsoft Corporation", StringComparison.Ordinal) == true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertificate
    {
        public int Size;
        public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CertificateContext
    {
        public int Encoding;
        public IntPtr Bytes;
        public int Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile
    {
        public int Size;
        public IntPtr Path;
        public IntPtr Handle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public IntPtr PolicyCallback;
        public IntPtr SipClientData;
        public int UiChoice;
        public int RevocationChecks;
        public int UnionChoice;
        public IntPtr File;
        public int StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public int ProviderFlags;
        public int UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr provider, uint signer,
        [MarshalAs(UnmanagedType.Bool)] bool counterSigner, uint counterSignerIndex);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certificate);
}
