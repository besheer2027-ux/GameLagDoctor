using System.Runtime.InteropServices;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// Authenticode verification for a bundled executable before it is ever started.
/// WinVerifyTrust checks the signature chain and the file hash, so a replaced or
/// tampered PresentMon.exe is refused instead of run.
/// </summary>
public static class AuthenticodeVerifier
{
    private static readonly Guid WinTrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeNone = 0;
    private const uint WtdChoiceFile = 1;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdSaveMem = 2;

    private static readonly IntPtr InvalidHandleValue = new(-1);

    public static bool IsTrusted(string filePath, out string status)
    {
        status = string.Empty;
        if (!File.Exists(filePath))
        {
            status = "missing";
            return false;
        }

        var fileInfo = new WinTrustFileInfo
        {
            StructSize = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            FilePath = filePath,
            FileHandle = IntPtr.Zero,
            KnownSubject = IntPtr.Zero
        };

        var fileInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        var dataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustData>());
        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPointer, false);
            var trustData = new WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<WinTrustData>(),
                PolicyCallbackData = IntPtr.Zero,
                SipClientData = IntPtr.Zero,
                UiChoice = WtdUiNone,
                RevocationChecks = WtdRevokeNone,
                UnionChoice = WtdChoiceFile,
                File = fileInfoPointer,
                StateAction = WtdStateActionVerify,
                StateData = IntPtr.Zero,
                UrlReference = IntPtr.Zero,
                ProvFlags = 0,
                UiContext = 0,
                SignatureSettings = IntPtr.Zero
            };
            Marshal.StructureToPtr(trustData, dataPointer, false);

            var action = WinTrustActionGenericVerifyV2;
            var result = WinVerifyTrust(InvalidHandleValue, ref action, dataPointer);

            trustData.StateAction = WtdStateActionClose;
            Marshal.StructureToPtr(trustData, dataPointer, false);
            WinVerifyTrust(InvalidHandleValue, ref action, dataPointer);

            status = result == 0 ? "trusted" : "0x" + result.ToString("X8");
            return result == 0;
        }
        catch (Exception ex)
        {
            status = ex.Message;
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(fileInfoPointer);
            Marshal.FreeHGlobal(dataPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint StructSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    /// <summary>
    /// WINTRUST_DATA exactly as documented: cbStruct must match the structure the API expects,
    /// and a padded or invented field makes WinVerifyTrust reject the call outright - which would
    /// have read as "the bundled PresentMon is untrusted" and stopped capture from starting.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProvFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, IntPtr trustData);
}
