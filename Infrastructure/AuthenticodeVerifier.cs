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

    /// <summary>
    /// The last answer, with the file's size and write time. WinVerifyTrust walks the signature
    /// chain and hashes the whole file, which takes a second or two and is repeated every time a
    /// capture is started; the answer can only change when the file itself does.
    /// </summary>
    private static readonly object cacheGate = new();
    private static string? cachedPath;
    private static long cachedSize;
    private static DateTime cachedWrite;
    private static bool cachedTrusted;
    private static string cachedStatus = string.Empty;

    public static bool IsTrusted(string filePath, out string status)
    {
        status = string.Empty;
        if (!File.Exists(filePath))
        {
            status = "missing";
            return false;
        }

        long size = 0;
        var write = DateTime.MinValue;
        try
        {
            var info = new FileInfo(filePath);
            size = info.Length;
            write = info.LastWriteTimeUtc;
        }
        catch { }

        lock (cacheGate)
        {
            if (cachedPath is not null
                && string.Equals(cachedPath, filePath, StringComparison.OrdinalIgnoreCase)
                && cachedSize == size
                && cachedWrite == write)
            {
                status = cachedStatus;
                return cachedTrusted;
            }
        }

        var trusted = Verify(filePath, out var detail);
        lock (cacheGate)
        {
            cachedPath = filePath;
            cachedSize = size;
            cachedWrite = write;
            cachedTrusted = trusted;
            cachedStatus = detail;
        }
        status = detail;
        return trusted;
    }

    private static bool Verify(string filePath, out string status)
    {
        status = string.Empty;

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
