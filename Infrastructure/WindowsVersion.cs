using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// What Windows calls itself, built the way Windows builds it.
///
/// The registry's ProductName is not the answer: on Windows 11 that value still reads
/// "Windows 10 Pro", and this app printed it as it found it, which is how a Windows 11 machine was
/// reported as Windows 10. Environment.OSVersion is not the answer either - it goes through the
/// compatibility shim, and only answers with the real build when the executable's manifest declares
/// the Windows versions it supports.
///
/// So the build number comes from RtlGetVersion, which the shim never touches; the family comes from
/// that build number (7, 8, 8.1, 10 and 11 each own a range, and a build above the newest one
/// Microsoft has shipped is left unnamed); the edition and the release name come from the
/// values Windows itself records, read in the 64-bit registry view so a 32-bit build of this app is
/// not redirected to a stale copy. When a name cannot be established it is left out rather than
/// filled in with something plausible.
/// </summary>
public sealed record WindowsVersionInfo(
    int Major,
    int Minor,
    int Build,
    int UpdateBuildRevision,
    string Family,
    string? Edition,
    string? Release,
    string DisplayName,
    string? ProductName,
    bool IsServer)
{
    /// <summary>22000 is Windows 11 21H2, the first release of Windows 11.</summary>
    public const int FirstWindows11Build = 22000;

    private const int FirstWindows10Build = 10240;

    /// <summary>
    /// 28000 is Windows 11, version 26H1 - the newest client build Microsoft has shipped. Nothing above
    /// it is named: see <see cref="FamilyFor"/>.
    /// </summary>
    private const int HighestKnownWindows11Build = 28000;

    public static readonly WindowsVersionInfo Unknown = new(0, 0, 0, 0, "Windows", null, null, "Windows", null, false);

    /// <summary>"22631.4317": the build Windows reports, and the revision of the last update on it.</summary>
    public string BuildText => UpdateBuildRevision > 0
        ? Build.ToString(CultureInfo.InvariantCulture) + "." + UpdateBuildRevision.ToString(CultureInfo.InvariantCulture)
        : Build.ToString(CultureInfo.InvariantCulture);

    public bool IsWindows11 => Build >= FirstWindows11Build;

    /// <summary>The one line the log, the device report and the self-test all print.</summary>
    public string LogLine => DisplayName
        + (string.IsNullOrEmpty(Release) ? string.Empty : " " + Release)
        + " (Build " + BuildText + ")";

    /// <summary>
    /// True when the process is being told an older build than the kernel reports. That is the
    /// compatibility shim at work: the manifest's supportedOS entry is missing or was stripped, and
    /// every version API inside the process answers 6.2 while the machine runs something else.
    /// </summary>
    public bool ProcessSeesOlderBuild
    {
        get
        {
            var reported = Environment.OSVersion.Version.Build;
            return Build > 0 && reported > 0 && reported < Build;
        }
    }

    /// <summary>What this machine is, read from the kernel and from the values Windows itself records.</summary>
    public static WindowsVersionInfo Read(IRegistryStore registry)
    {
        const string versionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        try
        {
            string? productName = null, editionId = null, displayVersion = null, releaseId = null, revisionText = null;
            // The 64-bit view first, then the 32-bit one: a 32-bit build of this app is redirected to
            // Wow6432Node for this key, where these values are missing or frozen at the version the
            // key was created.
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                productName ??= registry.ReadString(RegistryHive.LocalMachine, view, versionKey, "ProductName");
                editionId ??= registry.ReadString(RegistryHive.LocalMachine, view, versionKey, "EditionID");
                displayVersion ??= registry.ReadString(RegistryHive.LocalMachine, view, versionKey, "DisplayVersion");
                releaseId ??= registry.ReadString(RegistryHive.LocalMachine, view, versionKey, "ReleaseId");
                revisionText ??= registry.ReadString(RegistryHive.LocalMachine, view, versionKey, "UBR");
            }

            var kernel = ReadFromKernel();
            var revision = int.TryParse(revisionText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ubr) ? ubr : 0;
            return Describe(kernel.Major, kernel.Minor, kernel.Build, revision,
                productName, editionId, displayVersion, releaseId, kernel.ProductType);
        }
        catch
        {
            return Unknown;
        }
    }

    /// <summary>
    /// The whole naming rule, as a pure function of the facts Windows records, so the self-test can
    /// run it against machines this one is not.
    /// </summary>
    public static WindowsVersionInfo Describe(
        int major,
        int minor,
        int build,
        int updateBuildRevision,
        string? productName,
        string? editionId,
        string? displayVersion,
        string? releaseId,
        int productType)
    {
        var name = string.IsNullOrWhiteSpace(productName) ? null : productName.Trim();
        var release = ReleaseFor(build, displayVersion, releaseId);

        // A server calls itself "Windows Server 2025 Datacenter", not "Windows 11 Datacenter", and
        // there is no family-plus-edition name for it. Its own name is the truthful one; when even that
        // cannot be read, the build number names the release, and failing that "Windows Server" is a
        // family and not a version claim, so it is safe to say.
        if (productType != NativeMethods.WorkstationProductType)
        {
            // No release name on top of that: the server name already carries its release, and the
            // annual-channel servers carry the version in the name itself ("Windows Server, version
            // 23H2"). Adding the client release ("24H2") to "Windows Server 2025" would be a label
            // Windows does not use anywhere.
            var serverName = name ?? ServerBuilds.GetValueOrDefault(build) ?? "Windows Server";
            return new WindowsVersionInfo(major, minor, build, updateBuildRevision, serverName, null, null, serverName, name, true);
        }

        var family = FamilyFor(build);

        // A build this code has no name for. Windows' own string is used when it can be read; when it
        // cannot, the name stays "Windows" and the report prints the build number, rather than a name
        // that would be a guess.
        if (family is null)
        {
            var unnamed = name ?? "Windows";
            return new WindowsVersionInfo(major, minor, build, updateBuildRevision, unnamed, null, release, unnamed, name, false);
        }

        // Windows 7, 8, 8.1 and Vista name themselves, and the edition word differs between them
        // ("Windows 7 Professional" is not "Windows 7 Pro"), so Windows' own string is kept whole.
        if (build < FirstWindows10Build)
        {
            var older = name ?? family;
            return new WindowsVersionInfo(major, minor, build, updateBuildRevision, family, null, release, older, name, false);
        }

        var edition = EditionFor(editionId, name);
        var display = string.IsNullOrEmpty(edition) ? family : family + " " + edition;
        return new WindowsVersionInfo(major, minor, build, updateBuildRevision, family, edition, release, display, name, false);
    }

    private static (int Major, int Minor, int Build, byte ProductType) ReadFromKernel()
    {
        try
        {
            var info = new NativeMethods.OsVersionInfoEx
            {
                Size = Marshal.SizeOf<NativeMethods.OsVersionInfoEx>(),
                ServicePack = string.Empty
            };
            if (NativeMethods.RtlGetVersion(ref info) == 0 && info.Build > 0)
                return (info.Major, info.Minor, info.Build, info.ProductType);
        }
        catch { }

        // RtlGetVersion is exported by every supported Windows. If it somehow is not there, the
        // shimmed answer is still better than nothing, and the manifest check in the self-test is
        // what catches a process that is being lied to.
        var reported = Environment.OSVersion.Version;
        return (reported.Major, reported.Minor, reported.Build, NativeMethods.WorkstationProductType);
    }

    /// <summary>
    /// The family a build belongs to, or null when this code has no name for it.
    ///
    /// The ranges are Microsoft's: every client build from 10240 to 21999 is Windows 10, and every
    /// build from 22000 to the newest one Microsoft has shipped (28000, Windows 11 26H1) is Windows 11.
    /// A build above the newest known one is deliberately left unnamed. The day Microsoft ships the
    /// next Windows it will carry a build number up there, and calling it Windows 11 because it is
    /// "22000 and up" would be the same class of mistake this class exists to stop.
    /// </summary>
    private static string? FamilyFor(int build) => build switch
    {
        >= FirstWindows11Build and <= HighestKnownWindows11Build => "Windows 11",
        >= FirstWindows10Build and < FirstWindows11Build => "Windows 10",
        7600 or 7601 => "Windows 7",
        9200 => "Windows 8",
        9600 => "Windows 8.1",
        >= 6000 and <= 6003 => "Windows Vista",
        _ => null
    };

    private static string? EditionFor(string? editionId, string? productName)
    {
        if (!string.IsNullOrWhiteSpace(editionId) && Editions.TryGetValue(editionId.Trim(), out var known)) return known;

        // Windows' own name with its "Windows 10 " prefix taken off. On Windows 11 that prefix is the
        // part that is wrong; the edition after it is still right.
        return StripProductPrefix(productName);
    }

    private static string? StripProductPrefix(string? productName)
    {
        if (string.IsNullOrWhiteSpace(productName)) return null;
        var text = productName.Trim();
        if (!text.StartsWith("Windows ", StringComparison.OrdinalIgnoreCase)) return text;
        text = text["Windows ".Length..].Trim();
        foreach (var version in new[] { "11 ", "10 ", "8.1 ", "8 ", "7 ", "Vista " })
        {
            if (!text.StartsWith(version, StringComparison.OrdinalIgnoreCase)) continue;
            text = text[version.Length..].Trim();
            break;
        }
        return text.Length == 0 ? null : text;
    }

    /// <summary>The release name Windows settings shows, or null when the build is not one of these.</summary>
    private static string? ReleaseFor(int build, string? displayVersion, string? releaseId)
    {
        var named = AsRelease(displayVersion) ?? AsRelease(releaseId);
        if (named is not null) return named;
        foreach (var known in KnownReleases)
            if (known.Build == build) return known.Release;
        return null;
    }

    /// <summary>"23H2", or null. Deliberately narrow: a release name is never inferred from a number.</summary>
    private static string? AsRelease(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = text.Trim();
        if (value.Length is < 4 or > 5) return null;
        if (!char.IsAsciiDigit(value[0]) || !char.IsAsciiDigit(value[1])) return null;
        if (value[2] is not ('H' or 'h')) return null;
        if (!char.IsAsciiDigit(value[3])) return null;
        if (value.Length == 5 && !char.IsAsciiDigit(value[4])) return null;
        return value.ToUpperInvariant();
    }

    /// <summary>
    /// The build each release shipped at, for the case where Windows records no DisplayVersion.
    /// Taken from Microsoft's release information pages for Windows 10 and Windows 11.
    /// </summary>
    private static readonly (int Build, string Release)[] KnownReleases =
    {
        (10240, "1507"), (10586, "1511"), (14393, "1607"), (15063, "1703"), (16299, "1709"),
        (17134, "1803"), (17763, "1809"), (18362, "1903"), (18363, "1909"), (19041, "2004"),
        (19042, "20H2"), (19043, "21H1"), (19044, "21H2"), (19045, "22H2"),
        (22000, "21H2"), (22621, "22H2"), (22631, "23H2"), (26100, "24H2"), (26200, "25H2"),
        (26300, "26H2"), (28000, "26H1")
    };

    /// <summary>
    /// Server builds, used only when Windows' own ProductName cannot be read. A server keeps its own
    /// name - "Windows Server 2022", never "Windows 10 21H2" - because it is a different product that
    /// happens to share a build number with a client release. The annual-channel releases carry their
    /// version in the name because they have no year: Windows Server 2019 and Windows Server, version
    /// 1809 are both build 17763, and the LTSC name is the one Windows itself writes.
    /// </summary>
    private static readonly Dictionary<int, string> ServerBuilds = new()
    {
        [3790] = "Windows Server 2003",
        [6000] = "Windows Server 2008",
        [6001] = "Windows Server 2008",
        [6002] = "Windows Server 2008",
        [6003] = "Windows Server 2008",
        [7600] = "Windows Server 2008 R2",
        [7601] = "Windows Server 2008 R2",
        [9200] = "Windows Server 2012",
        [9600] = "Windows Server 2012 R2",
        [14393] = "Windows Server 2016",
        [16299] = "Windows Server, version 1709",
        [17134] = "Windows Server, version 1803",
        [17763] = "Windows Server 2019",
        [18362] = "Windows Server, version 1903",
        [18363] = "Windows Server, version 1909",
        [19041] = "Windows Server, version 2004",
        [19042] = "Windows Server, version 20H2",
        [20348] = "Windows Server 2022",
        [25398] = "Windows Server, version 23H2",
        [26100] = "Windows Server 2025"
    };

    /// <summary>
    /// EditionID, which Windows records independently of ProductName, against the name Windows shows.
    /// An identifier missing from this table falls back to the edition named in ProductName, so a new
    /// edition prints as Windows writes it instead of as an empty string.
    /// </summary>
    private static readonly Dictionary<string, string> Editions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Core"] = "Home",
        ["CoreN"] = "Home N",
        ["CoreSingleLanguage"] = "Home Single Language",
        ["CoreCountrySpecific"] = "Home China",
        ["Cloud"] = "Home",
        ["CloudN"] = "Home N",
        ["Professional"] = "Pro",
        ["ProfessionalN"] = "Pro N",
        ["ProfessionalEducation"] = "Pro Education",
        ["ProfessionalEducationN"] = "Pro Education N",
        ["ProfessionalWorkstation"] = "Pro for Workstations",
        ["ProfessionalWorkstationN"] = "Pro for Workstations N",
        ["Enterprise"] = "Enterprise",
        ["EnterpriseN"] = "Enterprise N",
        ["EnterpriseS"] = "Enterprise LTSC",
        ["EnterpriseSN"] = "Enterprise LTSC N",
        ["Education"] = "Education",
        ["EducationN"] = "Education N",
        ["IoTEnterprise"] = "IoT Enterprise",
        ["IoTEnterpriseS"] = "IoT Enterprise LTSC",
        ["Starter"] = "Starter"
    };
}
