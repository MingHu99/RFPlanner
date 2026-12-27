namespace RFPlanner.Core.Storage;

/// <summary>
/// Resolves all RFPlanner workspace folders robustly inside the active workspace root
/// regardless of working directory or Visual Studio / dotnet bin output path.
/// </summary>
public static class WorkspacePaths
{
    public const string PortableModeMarkerFile = "portable.mode";
    public const string InstalledModeMarkerFile = "installed.mode";

    public static bool IsPortableMode(string? baseDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(baseDir) ? AppContext.BaseDirectory : baseDir;
        return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, PortableModeMarkerFile));
    }

    public static bool IsInstalledMode(string? baseDir = null)
    {
        string dir = string.IsNullOrWhiteSpace(baseDir) ? AppContext.BaseDirectory : baseDir;
        return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, InstalledModeMarkerFile));
    }

    public static string ResolveWorkspaceRootFor(string baseDir, string currentDir, string localAppDataDir)
    {
        static string TrimRoot(string d)
        {
            string full = Path.GetFullPath(d);
            return full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
        }

        // 1. Portable edition: keep 100% of projects, component library, exports and settings inside the portable folder.
        if (IsPortableMode(baseDir))
            return TrimRoot(baseDir);

        // 2. Installed edition: store user projects/library/exports under %LOCALAPPDATA%\RFPlanner so Program Files stays read-only safe.
        if (IsInstalledMode(baseDir))
            return Path.Combine(localAppDataDir, "RFPlanner");

        static bool IsRoot(string dir) =>
            Directory.Exists(Path.Combine(dir, "library"))
            || Directory.Exists(Path.Combine(dir, "projects"))
            || Directory.Exists(Path.Combine(dir, "csharp"));

        static string? WalkUp(string start)
        {
            if (string.IsNullOrWhiteSpace(start)) return null;
            var cur = new DirectoryInfo(start);
            while (cur != null)
            {
                if (IsRoot(cur.FullName)) return cur.FullName;
                cur = cur.Parent;
            }
            return null;
        }

        return WalkUp(currentDir)
            ?? WalkUp(baseDir)
            ?? (string.IsNullOrWhiteSpace(localAppDataDir) ? currentDir : Path.Combine(localAppDataDir, "RFPlanner"));
    }

    public static string WorkspaceRootDir() => ResolveWorkspaceRootFor(
        AppContext.BaseDirectory,
        Environment.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static string ProjectsDir()
    {
        string dir = Path.Combine(WorkspaceRootDir(), "projects");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string ExportsDir()
    {
        string dir = Path.Combine(WorkspaceRootDir(), "exports");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string UpdatesDir()
    {
        string dir = Path.Combine(WorkspaceRootDir(), "updates");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string LibraryDir()
    {
        string dir = Path.Combine(WorkspaceRootDir(), "library");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string LibraryPath() => Path.Combine(LibraryDir(), "components.json");

    public static string LibraryDbPath() => Path.Combine(LibraryDir(), "rfplanner_library.db");

    public static string LibraryAssetsDir()
    {
        string dir = Path.Combine(LibraryDir(), "assets");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string LibraryAssetSubDir(string subFolder)
    {
        string dir = Path.Combine(LibraryAssetsDir(), subFolder);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string LibraryPackagesDir()
    {
        string dir = Path.Combine(LibraryDir(), "packages");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Safely resolves a relative path strictly inside <paramref name="rootDir"/>.
    /// Rejects rooted paths, drive specifiers, root-self resolution, and '..' traversal,
    /// while handling filesystem root directories (e.g. "C:\") without double-separator bugs.
    /// </summary>
    public static string? ResolvePathUnderRoot(string rootDir, string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(relativePath))
            return null;

        string trimmed = relativePath.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || trimmed.Contains(':') || Path.IsPathRooted(trimmed))
            return null;

        string normalizedRel = trimmed.Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalizedRel))
            return null;

        string rootFull = Path.GetFullPath(rootDir);
        string rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(rootFull, normalizedRel));
        }
        catch
        {
            return null;
        }

        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
            || full.Length <= rootPrefix.Length)
            return null;

        return full;
    }

    /// <summary>Safely resolves a library-relative asset path under LibraryDir, blocking path traversal.</summary>
    public static string? ResolveLibraryAssetPath(string? relativePath) =>
        ResolvePathUnderRoot(LibraryDir(), relativePath);

    public static string EnsureSampleS2pFiles()
    {
        string dir = Path.Combine(WorkspaceRootDir(), "samples");
        Directory.CreateDirectory(dir);

        string lnaPath = Path.Combine(dir, "LNA_2_18GHz_sample.s2p");
        if (!File.Exists(lnaPath))
        {
            File.WriteAllText(lnaPath, """
! RFPlanner Sample 2-18 GHz Broadband LNA Touchstone File
# GHz S DB R 50
2.0   -14.0   35.0   20.8   -40.0   -42.0   15.0   -15.5   25.0
4.0   -15.5   10.0   20.4   -85.0   -41.0   10.0   -16.0   -5.0
6.0   -16.2  -20.0   19.9  -130.0   -40.0    5.0   -15.2  -35.0
8.0   -15.0  -55.0   19.5  -175.0   -39.0   -5.0   -14.5  -65.0
10.0  -14.2  -90.0   19.1  -220.0   -38.0  -15.0   -14.0  -95.0
12.0  -13.5 -125.0   18.7  -265.0   -37.0  -25.0   -13.2 -125.0
14.0  -12.8 -160.0   18.3  -310.0   -36.0  -35.0   -12.5 -155.0
16.0  -11.8  165.0   17.8  -355.0   -35.0  -45.0   -11.8  175.0
18.0  -10.8  130.0   17.2   -40.0   -34.0  -55.0   -10.9  145.0
""");
        }

        string bpfPath = Path.Combine(dir, "BPF_6_12GHz_sample.s2p");
        if (!File.Exists(bpfPath))
        {
            File.WriteAllText(bpfPath, """
! RFPlanner Sample 6-12 GHz Preselector BPF Touchstone File
# GHz S DB R 50
2.0    -0.5   120.0  -45.0   -30.0  -45.0   -30.0   -0.5   115.0
4.0    -0.8    75.0  -32.0   -90.0  -32.0   -90.0   -0.8    70.0
5.5    -3.5    25.0   -8.0  -165.0   -8.0  -165.0   -3.5    20.0
6.0   -14.0   -10.0   -2.4  -210.0   -2.4  -210.0  -14.0   -15.0
8.0   -17.5   -80.0   -1.9  -310.0   -1.9  -310.0  -17.5   -85.0
10.0  -16.8  -150.0   -2.1  -410.0   -2.1  -410.0  -16.8  -155.0
12.0  -13.5   140.0   -2.6  -510.0   -2.6  -510.0  -13.5   135.0
12.8   -3.2    80.0  -10.5  -560.0  -10.5  -560.0   -3.2    75.0
15.0   -0.7    20.0  -38.0  -640.0  -38.0  -640.0   -0.7    15.0
18.0   -0.4   -40.0  -52.0  -720.0  -52.0  -720.0   -0.4   -45.0
""");
        }
        return dir;
    }

    private static readonly HashSet<string> WindowsReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = (name ?? "").Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        // Strip trailing dots and spaces together so "CON ." cannot expose a trailing space after stripping '.'
        string cleaned = new string(chars).Trim().TrimEnd('.', ' ');
        if (string.IsNullOrEmpty(cleaned) || cleaned == "." || cleaned == "..")
            return "rf_chain";

        // Windows Win32 treats ANY file whose prefix before the FIRST dot (trimmed of trailing spaces) matches a DOS device name as that device
        static string GuardReservedDeviceName(string candidate)
        {
            int firstDot = candidate.IndexOf('.');
            string firstSeg = (firstDot >= 0 ? candidate[..firstDot] : candidate).TrimEnd(' ');
            if (WindowsReservedDeviceNames.Contains(candidate) || WindowsReservedDeviceNames.Contains(firstSeg))
                return "_" + candidate;
            return candidate;
        }

        cleaned = GuardReservedDeviceName(cleaned);

        if (cleaned.Length > 100)
        {
            string ext = Path.GetExtension(cleaned);
            if (ext.Length > 16) ext = "";
            string basePart = cleaned[..Math.Max(1, 100 - ext.Length)].TrimEnd('.', ' ');
            cleaned = string.IsNullOrEmpty(basePart) ? "rf_chain" + ext : basePart + ext;
            // Re-run reserved device check AFTER truncation + trim so "CON" + 95 spaces + "x.s2p" cannot collapse to "CON.s2p".
            string guarded = GuardReservedDeviceName(cleaned);
            if (guarded.Length > 100)
            {
                string trimmedBase = cleaned[..Math.Max(1, 99 - ext.Length)].TrimEnd('.', ' ');
                guarded = "_" + (string.IsNullOrEmpty(trimmedBase) ? "rf_chain" : trimmedBase) + ext;
            }
            cleaned = guarded;
        }
        return cleaned;
    }

    /// <summary>Atomically writes binary content via a sibling temp file and overwrite move.</summary>
    public static void WriteAllBytesAtomic(string path, byte[] bytes)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = $"{full}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary>Atomically writes text content via a sibling temp file and overwrite move.</summary>
    public static void WriteAllTextAtomic(string path, string content, System.Text.Encoding encoding)
    {
        string full = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = $"{full}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tmp, content, encoding);
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }
}
