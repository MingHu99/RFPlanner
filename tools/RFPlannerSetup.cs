using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("RFPlanner Offline Setup")]
[assembly: AssemblyProduct("RFPlanner")]
[assembly: AssemblyCompany("冥狐")]
[assembly: AssemblyCopyright("Copyright © 2026 冥狐 (GNU GPL v3.0)")]
[assembly: AssemblyDescription("RFPlanner RF Link Budget & System Planning Workbench — Offline Installer / Uninstaller")]

namespace RFPlanner.Setup
{
    internal static partial class Program
    {
        internal const string AppName = "RFPlanner";
        internal const string Publisher = "冥狐";
        internal const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\RFPlanner";
        internal const string PayloadResourceName = "RFPlannerPayload.zip";
        internal const string ManifestFileName = "install_manifest.txt";

        internal static bool IsChinese = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        internal static string L(string zh, string en)
        {
            return IsChinese ? zh : en;
        }

        internal static string UiFontName
        {
            get { return IsChinese ? "Microsoft YaHei UI" : "Segoe UI"; }
        }

        internal static string AppDisplayName
        {
            get { return L("RFPlanner 射频链路规划工作台", "RFPlanner RF Link Planning Workbench"); }
        }

        internal static string AppVersion
        {
            get
            {
                var infoAttr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute));
                if (infoAttr != null && !string.IsNullOrWhiteSpace(infoAttr.InformationalVersion))
                    return infoAttr.InformationalVersion.Trim();
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v != null ? string.Format("{0}.{1}.{2}", v.Major, v.Minor, v.Build) : "1.0.0";
            }
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        [STAThread]
        internal static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool uninstallMode = false;
#if UNINSTALLER_ONLY
            uninstallMode = true;
#endif
            bool silent = false;
            bool writeRegistry = true;
            bool removeUserData = false;
            string customDir = null;
#if !UNINSTALLER_ONLY
            bool createDesktop = true;
            bool createStartMenu = true;
            bool registerAssoc = true;
#endif

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) || a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase))
                    uninstallMode = true;
                else if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase))
                    silent = true;
                else if (a.Equals("--no-reg", StringComparison.OrdinalIgnoreCase))
                    writeRegistry = false;
                else if (a.Equals("--remove-data", StringComparison.OrdinalIgnoreCase))
                    removeUserData = true;
#if !UNINSTALLER_ONLY
                else if (a.Equals("--no-desktop", StringComparison.OrdinalIgnoreCase))
                    createDesktop = false;
                else if (a.Equals("--no-startmenu", StringComparison.OrdinalIgnoreCase))
                    createStartMenu = false;
                else if (a.Equals("--no-assoc", StringComparison.OrdinalIgnoreCase))
                    registerAssoc = false;
#endif
                else if ((a.Equals("--dir", StringComparison.OrdinalIgnoreCase) || a.Equals("/D", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                    customDir = args[++i];
                else if ((a.Equals("--lang", StringComparison.OrdinalIgnoreCase) || a.Equals("/lang", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
                {
                    string langArg = (args[++i] ?? "").Trim().ToLowerInvariant();
                    if (langArg.StartsWith("en", StringComparison.Ordinal)) IsChinese = false;
                    else if (langArg.StartsWith("zh", StringComparison.Ordinal)) IsChinese = true;
                }
            }

            if (uninstallMode)
            {
                if (silent)
                {
                    try
                    {
                        string targetDir = ResolveUninstallDir(customDir);
                        bool selfInside = IsSelfInsideDir(targetDir);
                        RunUninstall(targetDir, writeRegistry, removeUserData, selfInside, null);
                        return 0;
                    }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(ex.ToString());
                        return 1;
                    }
                }
                Application.Run(new UninstallForm(ResolveUninstallDir(customDir)));
                return 0;
            }

#if !UNINSTALLER_ONLY
            if (silent)
            {
                try
                {
                    string defaultDir = !string.IsNullOrWhiteSpace(customDir)
                        ? CleanPathInput(customDir)
                        : ResolveDefaultInstallDir();
                    RunInstall(defaultDir, createDesktop, createStartMenu, registerAssoc, writeRegistry, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.ToString());
                    return 1;
                }
            }

            string guiDefaultDir = !string.IsNullOrWhiteSpace(customDir)
                ? CleanPathInput(customDir)
                : ResolveDefaultInstallDir();
            Application.Run(new InstallForm(guiDefaultDir));
            return 0;
#else
            return 0;
#endif
        }

        internal static string CleanPathInput(string raw)
        {
            return (raw ?? "").Trim().Trim('"').Trim();
        }

        internal static string ResolveDefaultInstallDir()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegPath))
                {
                    string loc = key != null ? key.GetValue("InstallLocation") as string : null;
                    if (!string.IsNullOrWhiteSpace(loc))
                        return Path.GetFullPath(CleanPathInput(loc));
                }
            }
            catch { }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);
        }

        internal static string ResolveUninstallDir(string customDir)
        {
            if (!string.IsNullOrWhiteSpace(customDir))
                return Path.GetFullPath(CleanPathInput(customDir));

            // Never redirect to another copy in registry when running directly from a local installation folder
            // (even if its installed.mode is corrupted — IsSafeUninstallTarget will safely abort instead of uninstalling another copy!)
            string ownDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
            if (File.Exists(Path.Combine(ownDir, "installed.mode")) || File.Exists(Path.Combine(ownDir, "RFPlanner.exe")))
                return ownDir;

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegPath))
                {
                    string loc = key != null ? key.GetValue("InstallLocation") as string : null;
                    if (!string.IsNullOrWhiteSpace(loc))
                    {
                        string regDir = Path.GetFullPath(CleanPathInput(loc));
                        if (Directory.Exists(regDir) && IsVerifiedInstalledModeFile(Path.Combine(regDir, "installed.mode")))
                            return regDir;
                    }
                }
            }
            catch { }

            return ownDir;
        }

        internal static bool IsSelfInsideDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                return IsExactOwnedExecutable(selfPath, dir);
            }
            catch { return false; }
        }

        internal static bool IsForbiddenSystemOrUserDir(string fullPath, string actionLabel, out string reason)
        {
            reason = null;
            string full = Path.GetFullPath(fullPath).TrimEnd('\\', '/');
            string root = Path.GetPathRoot(full).TrimEnd('\\', '/');
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                reason = L("拒绝" + actionLabel + "：目标路径是磁盘根目录。", "Blocked " + actionLabel + ": target path is a drive root.");
                return true;
            }

            var forbidden = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            };
            foreach (string f in forbidden)
            {
                if (!string.IsNullOrWhiteSpace(f)
                    && string.Equals(full, Path.GetFullPath(f).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    reason = L(
                        "拒绝" + actionLabel + "：目标路径为系统或个人关键目录（" + full + "）。",
                        "Blocked " + actionLabel + ": target path is a protected system or user directory (" + full + ").");
                    return true;
                }
            }
            return false;
        }

        internal static bool IsSafeUninstallTarget(string installDir, out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(installDir))
            {
                reason = L("未指定有效的安装目录。", "No valid installation directory was specified.");
                return false;
            }
            string full = Path.GetFullPath(installDir).TrimEnd('\\', '/');
            if (IsForbiddenSystemOrUserDir(full, L("卸载", "uninstall"), out reason))
                return false;

            bool hasInstalledMarker = IsVerifiedInstalledModeFile(Path.Combine(full, "installed.mode"));
            bool hasAppOrManifest = File.Exists(Path.Combine(full, "RFPlanner.exe"))
                || File.Exists(Path.Combine(full, ManifestFileName));
            if (!hasInstalledMarker || !hasAppOrManifest)
            {
                reason = L(
                    "目标目录不包含有效的 RFPlanner 安装标识（installed.mode），已中止卸载以保护文件安全。",
                    "Target folder does not contain a valid RFPlanner installation marker (installed.mode). Uninstall aborted to protect files.");
                return false;
            }
            return true;
        }

        internal static bool IsAppRunningFrom(string installDir)
        {
            string fullDir = Path.GetFullPath(installDir).TrimEnd('\\', '/') + "\\";
            var procs = Process.GetProcessesByName("RFPlanner");
            bool running = false;
            foreach (var p in procs)
            {
                try
                {
                    if (!running)
                    {
                        string exe = p.MainModule != null ? p.MainModule.FileName : null;
                        if (!string.IsNullOrEmpty(exe) && exe.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                            running = true;
                    }
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
            return running;
        }

        internal static bool EnsureWritableDirectory(string dir, out string error)
        {
            error = null;
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".rfp_write_probe_" + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

#if !UNINSTALLER_ONLY
        private static void CopyDirectoryNonDestructive(string srcDir, string dstDir)
        {
            if (!Directory.Exists(srcDir)) return;
            Directory.CreateDirectory(dstDir);
            foreach (string file in Directory.GetFiles(srcDir, "*", SearchOption.AllDirectories))
            {
                string rel = file.Substring(srcDir.TrimEnd('\\', '/').Length).TrimStart('\\', '/');
                string dst = Path.Combine(dstDir, rel);
                string parent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                if (!File.Exists(dst))
                    File.Copy(file, dst, overwrite: false);
            }
        }

        private static void MigratePortableUserDataIfPresent(string installDir)
        {
            string portMarker = Path.Combine(installDir, "portable.mode");
            if (!File.Exists(portMarker)) return;

            string localDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            string roamingDataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);
            foreach (string sub in new[] { "projects", "library", "exports", "samples" })
                CopyDirectoryNonDestructive(Path.Combine(installDir, sub), Path.Combine(localDataRoot, sub));

            string cfgDir = Path.Combine(installDir, "config");
            string portUserSettings = Path.Combine(cfgDir, "user_settings.json");
            if (File.Exists(portUserSettings))
            {
                Directory.CreateDirectory(roamingDataRoot);
                string dst = Path.Combine(roamingDataRoot, "user_settings.json");
                if (!File.Exists(dst)) File.Copy(portUserSettings, dst, overwrite: false);
            }
            string portUiPrefs = Path.Combine(cfgDir, "ui_prefs.json");
            if (File.Exists(portUiPrefs))
            {
                Directory.CreateDirectory(localDataRoot);
                string dst = Path.Combine(localDataRoot, "ui_prefs.json");
                if (!File.Exists(dst)) File.Copy(portUiPrefs, dst, overwrite: false);
            }
        }

        internal static void RunInstall(
            string installDir,
            bool createDesktopShortcut,
            bool createStartMenuShortcut,
            bool registerFileAssoc,
            bool writeRegistry,
            Action<int, string> onProgress)
        {
            installDir = Path.GetFullPath(CleanPathInput(installDir));
            string dirGuardReason;
            if (IsForbiddenSystemOrUserDir(installDir, L("安装", "installation"), out dirGuardReason))
                throw new InvalidOperationException(dirGuardReason);
            if (IsAppRunningFrom(installDir))
                throw new InvalidOperationException(L(
                    "检测到目标目录中的 RFPlanner 正在运行，请先关闭软件后再继续安装。",
                    "RFPlanner is currently running from the target directory. Please close it before continuing."));

            // Guard against overwriting an unrelated application's install_manifest.txt BEFORE writing anything to installDir
            var previousManifestFiles = new List<string>();
            string prevMarkerPath = Path.Combine(installDir, "installed.mode");
            string prevManifestPath = Path.Combine(installDir, ManifestFileName);
            if (File.Exists(prevManifestPath))
            {
                bool verifiedPriorRf = false;
                try
                {
                    if (IsVerifiedInstalledModeFile(prevMarkerPath))
                    {
                        string[] prevLines = File.ReadAllLines(prevManifestPath, Encoding.UTF8);
                        if (IsVerifiedRfPlannerManifest(prevLines))
                        {
                            verifiedPriorRf = true;
                            previousManifestFiles.AddRange(prevLines);
                        }
                    }
                }
                catch { verifiedPriorRf = false; }

                if (!verifiedPriorRf)
                    throw new InvalidOperationException(L(
                        "目标目录包含其他软件的 install_manifest.txt，已中止安装以防覆盖无关文件。请选择空目录或专用 RFPlanner 子目录。",
                        "Target folder contains an install_manifest.txt from another application. Installation aborted to avoid overwriting unrelated files. Please choose an empty folder or a dedicated RFPlanner subfolder."));
            }

            string writeErr;
            if (!EnsureWritableDirectory(installDir, out writeErr))
                throw new UnauthorizedAccessException(L(
                    "无法写入安装目录（" + writeErr + "）。建议选择当前用户可写目录，或以管理员身份运行安装程序。",
                    "Cannot write to the target directory (" + writeErr + "). Choose a user-writable folder or run the installer as administrator."));

            // Preserve portable user data safely before converting a portable folder into an installed copy.
            MigratePortableUserDataIfPresent(installDir);

            var manifestFiles = new List<string>();
            var asm = Assembly.GetExecutingAssembly();
            using (var resStream = asm.GetManifestResourceStream(PayloadResourceName))
            {
                if (resStream == null)
                    throw new InvalidOperationException(L(
                        "安装包载荷缺失，请重新获取完整离线安装包。",
                        "Installer payload is missing. Please download the complete offline installer package again."));

                using (var archive = new ZipArchive(resStream, ZipArchiveMode.Read, leaveOpen: false))
                {
                    int total = archive.Entries.Count;
                    int done = 0;
                    long totalBytes = 0;
                    string rootPrefix = installDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    string stageDir = Path.Combine(installDir, ".rfp_stage_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    string backupDir = Path.Combine(installDir, ".rfp_backup_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    var stagedFiles = new List<KeyValuePair<string, string>>();
                    var stagedDirs = new List<string>();
                    var movedBackups = new List<KeyValuePair<string, string>>();
                    var newlyCreatedFiles = new List<string>();

                    try
                    {
                        Directory.CreateDirectory(stageDir);
                        string stagePrefix = stageDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

                        // Phase 1: Extract entire payload to staging directory first (prevents half-overwritten installs on I/O failure).
                        foreach (var entry in archive.Entries)
                        {
                            done++;
                            string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                            if (string.IsNullOrWhiteSpace(rel)) continue;

                            string destFull = Path.GetFullPath(Path.Combine(installDir, rel));
                            if (!destFull.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException(L("检测到非法压缩路径: ", "Invalid archive path detected: ") + entry.FullName);

                            if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                            {
                                stagedDirs.Add(destFull);
                            }
                            else
                            {
                                string stageFull = Path.GetFullPath(Path.Combine(stageDir, rel));
                                if (!stageFull.StartsWith(stagePrefix, StringComparison.OrdinalIgnoreCase))
                                    throw new InvalidDataException(L("检测到非法暂存路径: ", "Invalid staging path detected: ") + entry.FullName);
                                string parent = Path.GetDirectoryName(stageFull);
                                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                                using (var inStream = entry.Open())
                                using (var outStream = new FileStream(stageFull, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    inStream.CopyTo(outStream);
                                }
                                stagedFiles.Add(new KeyValuePair<string, string>(stageFull, destFull));
                                manifestFiles.Add(rel);
                                totalBytes += entry.Length;
                            }

                            if (onProgress != null && (done == total || done % 4 == 0))
                            {
                                int pct = Math.Min(80, Math.Max(5, (int)(done * 75.0 / Math.Max(total, 1))));
                                onProgress(pct, string.Format(L("正在校验并暂存组件 ({0}/{1})：{2}", "Staging files ({0}/{1}): {2}"), done, total, Path.GetFileName(destFull)));
                            }
                        }

                        // Phase 2: Promote staged files into installDir with per-file backup & rollback on failure.
                        if (onProgress != null) onProgress(84, L("正在原子替换应用文件...", "Applying staged application files..."));
                        foreach (string dirPath in stagedDirs)
                            Directory.CreateDirectory(dirPath);

                        for (int i = 0; i < stagedFiles.Count; i++)
                        {
                            string src = stagedFiles[i].Key;
                            string dst = stagedFiles[i].Value;
                            string parent = Path.GetDirectoryName(dst);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                            if (File.Exists(dst))
                            {
                                Directory.CreateDirectory(backupDir);
                                string bak = Path.Combine(backupDir, "bak_" + i.ToString(CultureInfo.InvariantCulture) + ".bin");
                                File.Move(dst, bak);
                                movedBackups.Add(new KeyValuePair<string, string>(bak, dst));
                            }
                            else
                            {
                                newlyCreatedFiles.Add(dst);
                            }
                            File.Move(src, dst);
                        }

                        if (onProgress != null) onProgress(90, L("正在写入安装清单与元数据...", "Writing installation manifest..."));
                    }
                    catch
                    {
                        foreach (string created in newlyCreatedFiles)
                            TryDeleteFile(created);
                        for (int i = movedBackups.Count - 1; i >= 0; i--)
                        {
                            try
                            {
                                string bak = movedBackups[i].Key;
                                string dst = movedBackups[i].Value;
                                if (File.Exists(bak))
                                {
                                    if (File.Exists(dst)) File.Delete(dst);
                                    File.Move(bak, dst);
                                }
                            }
                            catch { }
                        }
                        throw;
                    }
                    finally
                    {
                        try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
                        try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
                    }

                    // Write installed.mode & explicit file manifest so uninstall ONLY removes installer-owned files!
                    File.WriteAllText(
                        Path.Combine(installDir, "installed.mode"),
                        "installed=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + Environment.NewLine + "version=" + AppVersion + Environment.NewLine,
                        new UTF8Encoding(false));
                    manifestFiles.Add("installed.mode");
                    manifestFiles.Add(ManifestFileName);

                    // Clean up obsolete installer-owned files from a verified prior RFPlanner manifest (NEVER delete user data extensions!)
                    if (previousManifestFiles.Count > 0)
                    {
                        var currentSet = new HashSet<string>(manifestFiles, StringComparer.OrdinalIgnoreCase);
                        string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                        foreach (string rawOld in previousManifestFiles)
                        {
                            string oldRel = (rawOld ?? "").Trim().Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                            if (string.IsNullOrWhiteSpace(oldRel) || currentSet.Contains(oldRel)) continue;
                            if (!IsSafeObsoleteUpgradeCleanupPath(oldRel)) continue;
                            string oldAbs = Path.GetFullPath(Path.Combine(installDir, oldRel));
                            if (!oldAbs.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                            if (string.Equals(oldAbs, selfPath, StringComparison.OrdinalIgnoreCase)) continue;
                            TryDeleteFile(oldAbs);
                        }
                        RemoveEmptySubdirsBottomUp(installDir);
                    }

                    File.WriteAllLines(Path.Combine(installDir, ManifestFileName), manifestFiles.ToArray(), new UTF8Encoding(false));

                    string portMarker = Path.Combine(installDir, "portable.mode");
                    if (File.Exists(portMarker)) File.Delete(portMarker);

                    string exePath = Path.Combine(installDir, "RFPlanner.exe");
                    string uninstPath = Path.Combine(installDir, "RFPlanner_Uninstall.exe");

                    if (onProgress != null) onProgress(94, L("正在创建快捷方式与系统注册信息...", "Creating shortcuts and system registration..."));

                    string shortcutDesc = L("RFPlanner 射频链路预算与系统规划工作台", "RFPlanner RF Link Budget & System Planning Workbench");
                    if (createDesktopShortcut)
                    {
                        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                        CreateShortcut(Path.Combine(desktop, AppName + ".lnk"), exePath, installDir, shortcutDesc);
                    }

                    if (createStartMenuShortcut)
                    {
                        string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName);
                        Directory.CreateDirectory(smDir);
                        CreateShortcut(Path.Combine(smDir, AppName + ".lnk"), exePath, installDir, shortcutDesc);
                        if (File.Exists(uninstPath))
                        {
                            string uninstName = L("卸载 RFPlanner", "Uninstall RFPlanner");
                            CreateShortcut(Path.Combine(smDir, uninstName + ".lnk"), uninstPath, Environment.GetFolderPath(Environment.SpecialFolder.Windows), uninstName);
                        }
                    }

                    if (writeRegistry)
                    {
                        if (registerFileAssoc)
                            RegisterRfpFileAssociation(exePath);

                        int sizeKb = (int)Math.Max(1, totalBytes / 1024);
                        using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
                        {
                            if (key != null)
                            {
                                key.SetValue("DisplayName", AppDisplayName);
                                key.SetValue("DisplayVersion", AppVersion);
                                key.SetValue("Publisher", Publisher);
                                key.SetValue("InstallLocation", installDir);
                                key.SetValue("DisplayIcon", "\"" + exePath + "\",0");
                                key.SetValue("UninstallString", "\"" + uninstPath + "\"");
                                key.SetValue("QuietUninstallString", "\"" + uninstPath + "\" --silent");
                                key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
                                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                            }
                        }
                    }

                    if (onProgress != null) onProgress(100, L("安装完成！", "Installation complete!"));
                }
            }
        }
#endif

        internal static void ScheduleSelfDelete(string installDir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir)) return;
                string fullInstall = Path.GetFullPath(installDir);
                string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                bool selfInInstallDir = IsSelfInsideDir(fullInstall);
                string cmd = selfInInstallDir
                    ? "/c ping 127.0.0.1 -n 3 >nul & del /f /q \"%RFP_SELF%\" & rd \"%RFP_DIR%\""
                    : "/c ping 127.0.0.1 -n 3 >nul & rd \"%RFP_DIR%\"";
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = cmd,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                psi.EnvironmentVariables["RFP_SELF"] = selfPath;
                psi.EnvironmentVariables["RFP_DIR"] = fullInstall;
                Process.Start(psi);
            }
            catch { }
        }

        static partial void PopulateCompiledOwnedRelativePaths(HashSet<string> set);

        private static readonly HashSet<string> LegacyOwnedRelativePaths = BuildLegacyOwnedRelativePaths();

        private static HashSet<string> BuildLegacyOwnedRelativePaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "RFPlanner.exe",
                "RFPlanner_Uninstall.exe",
                "RFPlanner.dll",
                "RFPlanner.deps.json",
                "RFPlanner.runtimeconfig.json",
                "RFPlanner.pdb",
                "RFPlanner.Core.dll",
                "RFPlanner.Core.pdb",
                "installed.mode",
                ManifestFileName,
                "使用说明.txt",
                "README.txt",
                "LICENSE",
                "THIRD_PARTY_NOTICES.md",
                "e_sqlite3.dll",
                "SQLitePCLRaw.batteries_v2.dll",
                "SQLitePCLRaw.core.dll",
                "SQLitePCLRaw.nativelibrary.dll",
                "SQLitePCLRaw.provider.e_sqlite3.dll",
                "Microsoft.Data.Sqlite.dll",
                "Microsoft.CSharp.dll",
                "Microsoft.DiaSymReader.Native.amd64.dll",
                "Microsoft.VisualBasic.Core.dll",
                "Microsoft.VisualBasic.dll",
                "Microsoft.Win32.Primitives.dll",
                "Microsoft.Win32.Registry.AccessControl.dll",
                "Microsoft.Win32.Registry.dll",
                "Microsoft.Win32.SystemEvents.dll",
                "Accessibility.dll",
                "clretwrc.dll",
                "clrgc.dll",
                "clrgcexp.dll",
                "clrjit.dll",
                "coreclr.dll",
                "createdump.exe",
                "D3DCompiler_47_cor3.dll",
                "DirectWriteForwarder.dll",
                "hostfxr.dll",
                "hostpolicy.dll",
                "mscordaccore.dll",
                "mscordbi.dll",
                "mscorlib.dll",
                "mscorrc.dll",
                "msquic.dll",
                "netstandard.dll",
                "PenImc_cor3.dll",
                "PresentationCore.dll",
                "PresentationFramework.Aero.dll",
                "PresentationFramework.Aero2.dll",
                "PresentationFramework.AeroLite.dll",
                "PresentationFramework.Classic.dll",
                "PresentationFramework.dll",
                "PresentationFramework.Fluent.dll",
                "PresentationFramework.Luna.dll",
                "PresentationFramework.Royale.dll",
                "PresentationFramework-SystemCore.dll",
                "PresentationFramework-SystemData.dll",
                "PresentationFramework-SystemDrawing.dll",
                "PresentationFramework-SystemXml.dll",
                "PresentationFramework-SystemXmlLinq.dll",
                "PresentationNative_cor3.dll",
                "PresentationUI.dll",
                "ReachFramework.dll",
                "UIAutomationClient.dll",
                "UIAutomationClientSideProviders.dll",
                "UIAutomationProvider.dll",
                "UIAutomationTypes.dll",
                "vcruntime140_cor3.dll",
                "WindowsBase.dll",
                "wpfgfx_cor3.dll",
                @"zh-Hans\RFPlanner.resources.dll",
                @"zh-Hans\PresentationCore.resources.dll",
                @"zh-Hans\PresentationFramework.resources.dll",
                @"zh-Hans\PresentationUI.resources.dll",
                @"zh-Hans\ReachFramework.resources.dll",
                @"zh-Hans\System.Windows.Controls.Ribbon.resources.dll",
                @"zh-Hans\System.Windows.Input.Manipulations.resources.dll",
                @"zh-Hans\System.Xaml.resources.dll",
                @"zh-Hans\UIAutomationClient.resources.dll",
                @"zh-Hans\UIAutomationClientSideProviders.resources.dll",
                @"zh-Hans\UIAutomationProvider.resources.dll",
                @"zh-Hans\UIAutomationTypes.resources.dll",
                @"zh-Hans\WindowsBase.resources.dll",
                @"samples\BPF_6_12GHz_sample.s2p",
                @"samples\LNA_2_18GHz_sample.s2p"
            };
            PopulateCompiledOwnedRelativePaths(set);
            return set;
        }

        internal static bool IsSafeObsoleteUpgradeCleanupPath(string relPath)
        {
            if (string.IsNullOrWhiteSpace(relPath)) return false;
            string norm = relPath.Trim().Replace('/', '\\').TrimStart('\\');
            // Strictly restrict cleanup to exact known installer-owned relative paths (zero extension wildcards!)
            return LegacyOwnedRelativePaths.Contains(norm);
        }

        private static bool IsVerifiedInstalledModeFile(string markerPath)
        {
            if (string.IsNullOrWhiteSpace(markerPath) || !File.Exists(markerPath)) return false;
            try
            {
                string[] lines = File.ReadAllLines(markerPath, Encoding.UTF8);
                bool hasValidInstalledTs = false;
                bool hasValidVersion = false;
                foreach (string raw in lines)
                {
                    string line = (raw ?? "").Trim();
                    if (string.IsNullOrEmpty(line)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) return false;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (string.Equals(key, "installed", StringComparison.Ordinal))
                    {
                        DateTime parsed;
                        if (!DateTime.TryParseExact(val, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
                            && !DateTime.TryParseExact(val, "yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture, DateTimeStyles.None, out parsed))
                            return false;
                        hasValidInstalledTs = true;
                    }
                    else if (string.Equals(key, "version", StringComparison.Ordinal))
                    {
                        if (string.IsNullOrWhiteSpace(val)) return false;
                        hasValidVersion = true;
                    }
                    else
                    {
                        return false;
                    }
                }
                return hasValidInstalledTs && hasValidVersion;
            }
            catch { return false; }
        }

        private static bool IsVerifiedRfPlannerManifest(string[] lines)
        {
            if (lines == null || lines.Length == 0) return false;
            bool listsApp = false;
            bool listsDll = false;
            bool listsMarker = false;
            foreach (string raw in lines)
            {
                string t = (raw ?? "").Trim();
                if (string.Equals(t, "RFPlanner.exe", StringComparison.OrdinalIgnoreCase)) listsApp = true;
                if (string.Equals(t, "RFPlanner.dll", StringComparison.OrdinalIgnoreCase)) listsDll = true;
                if (string.Equals(t, "installed.mode", StringComparison.OrdinalIgnoreCase)) listsMarker = true;
            }
            return listsApp && listsDll && listsMarker;
        }

        internal static bool IsLegacyOwnedInstallRelativePath(string relPath)
        {
            if (string.IsNullOrWhiteSpace(relPath)) return false;
            string norm = relPath.Trim().Replace('/', '\\');
            return LegacyOwnedRelativePaths.Contains(norm);
        }

        internal static bool IsLegacyOwnedInstallFile(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            if (fileName.IndexOf('\\') >= 0 || fileName.IndexOf('/') >= 0) return false;
            return LegacyOwnedRelativePaths.Contains(fileName.Trim());
        }

        private static void RemoveEmptySubdirsBottomUp(string rootDir)
        {
            if (!Directory.Exists(rootDir)) return;
            var dirs = new List<string>(Directory.GetDirectories(rootDir, "*", SearchOption.AllDirectories));
            dirs.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string d in dirs)
            {
                try
                {
                    if (Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0)
                        Directory.Delete(d, false);
                }
                catch { }
            }
        }

        internal static void RunUninstall(string installDir, bool cleanRegistry, bool removeUserData, bool scheduleSelfDelete, Action<int, string> onProgress)
        {
            installDir = Path.GetFullPath(CleanPathInput(installDir));
            string safetyReason;
            if (!IsSafeUninstallTarget(installDir, out safetyReason))
                throw new InvalidOperationException(safetyReason);

            if (IsAppRunningFrom(installDir))
                throw new InvalidOperationException(L(
                    "检测到 RFPlanner 正在运行，请先关闭软件后再执行卸载。",
                    "RFPlanner is currently running. Please close it before uninstalling."));

            if (onProgress != null) onProgress(15, L("正在移除快捷方式与文件关联...", "Removing shortcuts and file associations..."));

            if (cleanRegistry)
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
                if (IsShortcutOwnedByInstallDir(desktopLnk, installDir))
                    TryDeleteFile(desktopLnk);

                string smDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName);
                if (Directory.Exists(smDir))
                {
                    try
                    {
                        foreach (string lnk in Directory.GetFiles(smDir, "*.lnk", SearchOption.TopDirectoryOnly))
                        {
                            if (IsShortcutOwnedByInstallDir(lnk, installDir))
                                TryDeleteFile(lnk);
                        }
                        if (Directory.GetFileSystemEntries(smDir).Length == 0)
                            Directory.Delete(smDir, false);
                    }
                    catch { }
                }

                UnregisterRfpFileAssociation(installDir);
                try
                {
                    bool removeUninstallReg = false;
                    using (var key = Registry.CurrentUser.OpenSubKey(UninstallRegPath))
                    {
                        if (key != null)
                        {
                            string regLoc = key.GetValue("InstallLocation") as string;
                            string uninstCmd = key.GetValue("UninstallString") as string;
                            object quietRaw = key.GetValue("QuietUninstallString");
                            if (!string.IsNullOrWhiteSpace(regLoc) && !string.IsNullOrWhiteSpace(uninstCmd))
                            {
                                string normReg = Path.GetFullPath(CleanPathInput(regLoc)).TrimEnd('\\', '/');
                                string normCur = Path.GetFullPath(installDir).TrimEnd('\\', '/');
                                bool locMatches = string.Equals(normReg, normCur, StringComparison.OrdinalIgnoreCase);
                                bool uninstMatches = IsExactOwnedUninstallCommand(uninstCmd, installDir);
                                string quietCmd = quietRaw as string;
                                bool quietMatches = quietRaw == null
                                    || (!string.IsNullOrWhiteSpace(quietCmd) && IsExactOwnedUninstallCommand(quietCmd, installDir));
                                removeUninstallReg = locMatches && uninstMatches && quietMatches;
                            }
                        }
                    }
                    if (removeUninstallReg)
                        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false);
                }
                catch { }
            }

            if (onProgress != null) onProgress(45, L("正在按安装清单清理程序组件...", "Removing installed program files from manifest..."));

            string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            string rootPrefix = installDir.TrimEnd('\\', '/') + "\\";
            string manifestPath = Path.Combine(installDir, ManifestFileName);

            bool usedVerifiedManifest = false;
            if (File.Exists(manifestPath))
            {
                string[] listed = File.ReadAllLines(manifestPath, Encoding.UTF8);
                if (IsVerifiedRfPlannerManifest(listed))
                {
                    usedVerifiedManifest = true;
                    foreach (string rawRel in listed)
                    {
                        string rel = (rawRel ?? "").Trim().Replace('/', '\\').TrimStart('\\');
                        if (string.IsNullOrWhiteSpace(rel) || !IsSafeObsoleteUpgradeCleanupPath(rel)) continue;
                        string abs = Path.GetFullPath(Path.Combine(installDir, rel));
                        if (!abs.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.Equals(abs, selfPath, StringComparison.OrdinalIgnoreCase)) continue;
                        TryDeleteFile(abs);
                    }
                }
            }
            if (!usedVerifiedManifest)
            {
                // Safe pre-manifest or foreign-manifest fallback: NEVER delete unrecognized user files or a foreign install_manifest.txt!
                foreach (string rel in LegacyOwnedRelativePaths)
                {
                    string normRel = (rel ?? "").Trim().Replace('/', '\\').TrimStart('\\');
                    if (string.IsNullOrWhiteSpace(normRel)) continue;
                    if (string.Equals(normRel, ManifestFileName, StringComparison.OrdinalIgnoreCase)) continue;
                    string abs = Path.GetFullPath(Path.Combine(installDir, normRel));
                    if (!abs.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(abs, selfPath, StringComparison.OrdinalIgnoreCase)) continue;
                    TryDeleteFile(abs);
                }
            }

            RemoveEmptySubdirsBottomUp(installDir);

            if (removeUserData)
            {
                if (onProgress != null) onProgress(80, L("正在移除本地用户数据...", "Removing local user data..."));
                TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName));
                TryDeleteDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName));
            }

            if (onProgress != null) onProgress(95, L("正在收尾...", "Finalizing..."));

            if (scheduleSelfDelete)
            {
                ScheduleSelfDelete(installDir);
            }
            else if (Directory.Exists(installDir) && !IsSelfInsideDir(installDir))
            {
                // Non-recursive: only delete installDir when empty so any extra user files are preserved!
                try
                {
                    if (Directory.GetFileSystemEntries(installDir).Length == 0)
                        Directory.Delete(installDir, false);
                }
                catch { }
            }

            if (onProgress != null) onProgress(100, L("卸载完成！", "Uninstallation complete!"));
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = null;
            try
            {
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private static void RegisterRfpFileAssociation(string exePath)
        {
            // Single-dot .rfp extension (Windows Shell ignores double-dot .rfp.json!)
            using (var ext = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.rfp"))
                if (ext != null) ext.SetValue("", "RFPlanner.Project");

            using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\RFPlanner.Project"))
                if (prog != null) prog.SetValue("", L("RFPlanner 射频链路工程", "RFPlanner RF Link Project"));

            using (var ico = Registry.CurrentUser.CreateSubKey(@"Software\Classes\RFPlanner.Project\DefaultIcon"))
                if (ico != null) ico.SetValue("", "\"" + exePath + "\",0");

            using (var cmd = Registry.CurrentUser.CreateSubKey(@"Software\Classes\RFPlanner.Project\shell\open\command"))
                if (cmd != null) cmd.SetValue("", "\"" + exePath + "\" \"%1\"");

            // Non-invasive Explorer context-menu verb for .rfp.json without hijacking default .json editor!
            using (var verb = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\.json\shell\OpenWithRFPlanner"))
            {
                if (verb != null)
                {
                    verb.SetValue("", L("用 RFPlanner 打开射频工程", "Open with RFPlanner"));
                    verb.SetValue("Icon", "\"" + exePath + "\",0");
                }
            }
            using (var verbCmd = Registry.CurrentUser.CreateSubKey(@"Software\Classes\SystemFileAssociations\.json\shell\OpenWithRFPlanner\command"))
                if (verbCmd != null) verbCmd.SetValue("", "\"" + exePath + "\" \"%1\"");

            try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        private static string ReadShortcutTarget(string lnkPath)
        {
            if (string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath)) return null;
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = null;
            try
            {
                shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                return scType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            }
            catch { return null; }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        private static bool IsExactOwnedExecutable(string targetPath, string installDir)
        {
            if (string.IsNullOrWhiteSpace(targetPath)) return false;
            try
            {
                string fullTarget = Path.GetFullPath(CleanPathInput(targetPath));
                string appExe = Path.GetFullPath(Path.Combine(installDir, "RFPlanner.exe"));
                string uninstExe = Path.GetFullPath(Path.Combine(installDir, "RFPlanner_Uninstall.exe"));
                return string.Equals(fullTarget, appExe, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullTarget, uninstExe, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool IsShortcutOwnedByInstallDir(string lnkPath, string installDir)
        {
            if (!File.Exists(lnkPath)) return false;
            string target = ReadShortcutTarget(lnkPath);
            return IsExactOwnedExecutable(target, installDir);
        }

        private static List<string> SplitCommandLineTokens(string commandLine)
        {
            var tokens = new List<string>();
            if (string.IsNullOrWhiteSpace(commandLine)) return tokens;
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < commandLine.Length; i++)
            {
                char c = commandLine[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (char.IsWhiteSpace(c) && !inQuotes)
                {
                    if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Length = 0; }
                }
                else
                {
                    sb.Append(c);
                }
            }
            if (inQuotes) return new List<string>(); // malformed unclosed quote
            if (sb.Length > 0) tokens.Add(sb.ToString());
            return tokens;
        }

        private static bool IsExactOwnedUninstallCommand(string commandLine, string installDir)
        {
            var tokens = SplitCommandLineTokens(commandLine);
            if (tokens.Count == 0) return false;
            try
            {
                string exeFull = Path.GetFullPath(CleanPathInput(tokens[0]));
                string expectedUninst = Path.GetFullPath(Path.Combine(installDir, "RFPlanner_Uninstall.exe"));
                if (!string.Equals(exeFull, expectedUninst, StringComparison.OrdinalIgnoreCase))
                    return false;
                string normCur = Path.GetFullPath(installDir).TrimEnd('\\', '/');
                for (int i = 1; i < tokens.Count; i++)
                {
                    string tok = tokens[i];
                    if (string.Equals(tok, "--dir", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tok, "/D", StringComparison.OrdinalIgnoreCase))
                    {
                        if (i + 1 >= tokens.Count) return false;
                        string argDir = Path.GetFullPath(CleanPathInput(tokens[++i])).TrimEnd('\\', '/');
                        if (!string.Equals(argDir, normCur, StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                    else if (tok.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)
                             || tok.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
                    {
                        string rawArg = tok.Substring(tok.IndexOf('=') + 1);
                        string argDir = Path.GetFullPath(CleanPathInput(rawArg)).TrimEnd('\\', '/');
                        if (!string.Equals(argDir, normCur, StringComparison.OrdinalIgnoreCase))
                            return false;
                    }
                }
                return true;
            }
            catch { return false; }
        }

        private static string ExtractExePathFromCommand(string commandLine)
        {
            if (string.IsNullOrWhiteSpace(commandLine)) return null;
            string s = commandLine.Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int sp = s.IndexOf(' ');
            return sp > 0 ? s.Substring(0, sp) : s;
        }

        private static void UnregisterRfpFileAssociation(string installDir)
        {
            bool ownsProgId = false;
            try
            {
                using (var cmdKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\RFPlanner.Project\shell\open\command"))
                {
                    string cmdVal = cmdKey != null ? cmdKey.GetValue("") as string : null;
                    string exe = ExtractExePathFromCommand(cmdVal);
                    ownsProgId = IsExactOwnedExecutable(exe, installDir);
                }
            }
            catch { }

            if (ownsProgId)
            {
                try
                {
                    using (var extKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes\.rfp"))
                    {
                        string curProgId = extKey != null ? extKey.GetValue("") as string : null;
                        if (string.Equals(curProgId, "RFPlanner.Project", StringComparison.OrdinalIgnoreCase))
                            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\.rfp", false);
                    }
                }
                catch { }
                try
                {
                    using (var ext2Key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\.rfp.json"))
                    {
                        string curProgId = ext2Key != null ? ext2Key.GetValue("") as string : null;
                        if (string.Equals(curProgId, "RFPlanner.Project", StringComparison.OrdinalIgnoreCase))
                            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\.rfp.json", false);
                    }
                }
                catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\RFPlanner.Project", false); } catch { }
            }

            bool ownsJsonVerb = false;
            try
            {
                using (var verbCmd = Registry.CurrentUser.OpenSubKey(@"Software\Classes\SystemFileAssociations\.json\shell\OpenWithRFPlanner\command"))
                {
                    string cmdVal = verbCmd != null ? verbCmd.GetValue("") as string : null;
                    string exe = ExtractExePathFromCommand(cmdVal);
                    ownsJsonVerb = IsExactOwnedExecutable(exe, installDir);
                }
            }
            catch { }
            if (ownsJsonVerb)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\SystemFileAssociations\.json\shell\OpenWithRFPlanner", false); } catch { }
            }
            if (ownsProgId || ownsJsonVerb)
            {
                try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }
            }
        }

        private static void TryDeleteFile(string path)
        {
            try { if (File.Exists(path)) { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); } } catch { }
        }

        private static void TryDeleteDir(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }

        internal static Icon ExtractSelfIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); }
            catch { return SystemIcons.Application; }
        }

        internal static float GetDpiScale(Control c)
        {
            try
            {
                using (var g = c.CreateGraphics())
                    return Math.Max(1.0f, g.DpiX / 96.0f);
            }
            catch { return 1.0f; }
        }

        internal static int S(int px96, float scale) { return (int)Math.Round(px96 * scale); }
    }

    internal sealed class HeaderBannerPanel : Panel
    {
        private string _title;
        private string _subtitle;
        private readonly Icon _icon;
        private readonly float _scale;

        public HeaderBannerPanel(string title, string subtitle, Icon icon, float scale)
        {
            _title = title;
            _subtitle = subtitle;
            _icon = icon;
            _scale = scale;
            Height = Program.S(84, scale);
            Dock = DockStyle.Top;
            DoubleBuffered = true;
        }

        public void SetText(string title, string subtitle)
        {
            _title = title;
            _subtitle = subtitle;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var grad = new LinearGradientBrush(ClientRectangle, Color.FromArgb(46, 16, 101), Color.FromArgb(109, 40, 217), 18f))
                g.FillRectangle(grad, ClientRectangle);

            int iconSize = Program.S(48, _scale);
            int iconX = Program.S(22, _scale);
            int iconY = (Height - iconSize) / 2;
            if (_icon != null)
                g.DrawIcon(_icon, new Rectangle(iconX, iconY, iconSize, iconSize));

            int textX = Program.S(84, _scale);
            int textW = Math.Max(Program.S(200, _scale), Width - textX - Program.S(92, _scale));
            string fontName = Program.UiFontName;
            using (var tf = new Font(fontName, 14.0f, FontStyle.Bold))
            using (var sf = new Font(fontName, 8.8f, FontStyle.Regular))
            using (var white = new SolidBrush(Color.White))
            using (var sub = new SolidBrush(Color.FromArgb(221, 214, 254)))
            using (var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                g.DrawString(_title, tf, white, new RectangleF(textX, Program.S(16, _scale), textW, Program.S(28, _scale)), fmt);
                g.DrawString(_subtitle, sf, sub, new RectangleF(textX + 1, Program.S(48, _scale), textW, Program.S(22, _scale)), fmt);
            }
        }
    }

#if !UNINSTALLER_ONLY
    internal sealed class InstallForm : Form
    {
        private readonly HeaderBannerPanel _banner;
        private readonly Button _langBtn;
        private readonly Label _dirLabel;
        private readonly TextBox _dirBox;
        private readonly Button _browseBtn;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkAssoc;
        private readonly Label _noteLabel;
        private readonly CheckBox _chkLaunch;
        private readonly ProgressBar _progress;
        private readonly Label _statusLabel;
        private readonly Button _installBtn;
        private readonly Button _cancelBtn;
        private string _installedDir = "";
        private bool _installing;
        private bool _completed;
        private bool _hasError;

        public InstallForm(string defaultDir)
        {
            float s = Program.GetDpiScale(this);
            Icon appIcon = Program.ExtractSelfIcon();
            Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Program.S(576, s), Program.S(420, s));
            Font = new Font(Program.UiFontName, 9.0f);
            BackColor = Color.FromArgb(248, 250, 252);

            _banner = new HeaderBannerPanel("RFPlanner " + Program.AppVersion, "", appIcon, s);
            _langBtn = new Button
            {
                Size = new Size(Program.S(68, s), Program.S(26, s)),
                Location = new Point(Program.S(576 - 84, s), Program.S(14, s)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 29, 149),
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            _langBtn.FlatAppearance.BorderColor = Color.FromArgb(196, 181, 253);
            _langBtn.FlatAppearance.BorderSize = 1;
            _langBtn.Click += (senderObj, eArgs) =>
            {
                if (_installing) return;
                Program.IsChinese = !Program.IsChinese;
                ApplyLanguage();
            };
            _banner.Controls.Add(_langBtn);
            Controls.Add(_banner);

            _dirLabel = new Label
            {
                Location = new Point(Program.S(22, s), Program.S(100, s)),
                Size = new Size(Program.S(532, s), Program.S(22, s)),
                ForeColor = Color.FromArgb(30, 41, 59)
            };
            Controls.Add(_dirLabel);

            _dirBox = new TextBox
            {
                Text = defaultDir,
                Location = new Point(Program.S(22, s), Program.S(126, s)),
                Size = new Size(Program.S(438, s), Program.S(26, s)),
                Font = new Font("Segoe UI", 9.2f)
            };
            Controls.Add(_dirBox);

            _browseBtn = new Button
            {
                Location = new Point(Program.S(468, s), Program.S(125, s)),
                Size = new Size(Program.S(86, s), Program.S(28, s)),
                FlatStyle = FlatStyle.System
            };
            _browseBtn.Click += Browse_Click;
            Controls.Add(_browseBtn);

            _chkDesktop = new CheckBox
            {
                Checked = true,
                Location = new Point(Program.S(24, s), Program.S(166, s)),
                AutoSize = true
            };
            _chkStartMenu = new CheckBox
            {
                Checked = true,
                Location = new Point(Program.S(24, s), Program.S(194, s)),
                AutoSize = true
            };
            _chkAssoc = new CheckBox
            {
                Checked = true,
                Location = new Point(Program.S(24, s), Program.S(222, s)),
                AutoSize = true
            };
            Controls.Add(_chkDesktop);
            Controls.Add(_chkStartMenu);
            Controls.Add(_chkAssoc);

            _noteLabel = new Label
            {
                Location = new Point(Program.S(22, s), Program.S(254, s)),
                Size = new Size(Program.S(532, s), Program.S(30, s)),
                ForeColor = Color.FromArgb(100, 116, 139),
                Font = new Font(Program.UiFontName, 8.3f)
            };
            Controls.Add(_noteLabel);

            _progress = new ProgressBar
            {
                Location = new Point(Program.S(22, s), Program.S(292, s)),
                Size = new Size(Program.S(532, s), Program.S(20, s)),
                Minimum = 0,
                Maximum = 100
            };
            Controls.Add(_progress);

            _statusLabel = new Label
            {
                Location = new Point(Program.S(22, s), Program.S(320, s)),
                Size = new Size(Program.S(532, s), Program.S(26, s)),
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font(Program.UiFontName, 8.6f)
            };
            Controls.Add(_statusLabel);

            _chkLaunch = new CheckBox
            {
                Checked = true,
                Visible = false,
                Location = new Point(Program.S(24, s), Program.S(366, s)),
                AutoSize = true
            };
            Controls.Add(_chkLaunch);

            _cancelBtn = new Button
            {
                Location = new Point(Program.S(362, s), Program.S(362, s)),
                Size = new Size(Program.S(88, s), Program.S(34, s)),
                FlatStyle = FlatStyle.System
            };
            _cancelBtn.Click += (senderObj, eArgs) => { if (!_installing) Close(); };
            Controls.Add(_cancelBtn);

            _installBtn = new Button
            {
                Location = new Point(Program.S(458, s), Program.S(362, s)),
                Size = new Size(Program.S(96, s), Program.S(34, s)),
                BackColor = Color.FromArgb(109, 40, 217),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += InstallBtn_Click;
            Controls.Add(_installBtn);
            AcceptButton = _installBtn;

            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            Text = Program.AppName + " " + Program.AppVersion + " " + Program.L("离线安装向导", "Offline Setup");
            _banner.SetText(
                "RFPlanner " + Program.AppVersion,
                Program.L("射频链路预算、杂散规划与 S 参数系统仿真工作台（离线版）", "RF Link Budget, Spur Planning & S-Parameter Workbench (Offline)"));
            _langBtn.Text = Program.IsChinese ? "English" : "中文";
            _dirLabel.Text = Program.L(
                "安装目录（内置完整 .NET 10 运行库，无需联网或单独装环境）：",
                "Install folder (includes self-contained .NET 10 runtime, fully offline):");
            _browseBtn.Text = Program.L("浏览...", "Browse...");
            _chkDesktop.Text = Program.L("创建桌面快捷方式", "Create Desktop shortcut");
            _chkStartMenu.Text = Program.L("创建开始菜单快捷方式与卸载入口", "Create Start Menu shortcut and uninstaller entry");
            _chkAssoc.Text = Program.L("关联 .rfp 工程文件并添加 .rfp.json 右键打开菜单", "Associate .rfp project files and add .rfp.json Explorer menu");
            _noteLabel.Text = Program.L(
                "用户工程与器件库保存在 %LOCALAPPDATA%\\RFPlanner（升级/卸载默认保留） · GNU GPL v3.0 开源协议",
                "User data stays in %LOCALAPPDATA%\\RFPlanner (preserved on upgrade/uninstall) · GNU GPL v3.0");
            _chkLaunch.Text = Program.L("安装完成后立即启动 RFPlanner", "Launch RFPlanner after installation");
            _cancelBtn.Text = Program.L("取消", "Cancel");
            _installBtn.Text = _completed ? Program.L("完成", "Finish") : Program.L("立即安装", "Install");
            if (_completed)
                _statusLabel.Text = Program.L("安装成功！随时可在开始菜单或“应用和功能”中管理与卸载。", "Installation succeeded! Manage or uninstall anytime from Start Menu or Installed Apps.");
            else if (!_installing && !_hasError)
                _statusLabel.Text = Program.L("准备就绪，点击“立即安装”开始离线部署。", "Ready to install. Click \"Install\" to begin offline deployment.");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_installing)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void Browse_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = Program.L("选择 RFPlanner 安装目录", "Select RFPlanner Installation Folder");
                string cur = Program.CleanPathInput(_dirBox.Text);
                dlg.SelectedPath = Directory.Exists(cur) ? cur : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    string picked = dlg.SelectedPath;
                    if (!picked.EndsWith(Program.AppName, StringComparison.OrdinalIgnoreCase))
                        picked = Path.Combine(picked, Program.AppName);
                    _dirBox.Text = picked;
                }
            }
        }

        private void InstallBtn_Click(object sender, EventArgs e)
        {
            if (_completed)
            {
                if (_chkLaunch.Checked)
                {
                    string launchDir = string.IsNullOrWhiteSpace(_installedDir) ? Program.CleanPathInput(_dirBox.Text) : _installedDir;
                    string exe = Path.Combine(launchDir, "RFPlanner.exe");
                    if (File.Exists(exe))
                    {
                        try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = launchDir, UseShellExecute = true }); }
                        catch { }
                    }
                }
                Close();
                return;
            }

            string targetDir = Program.CleanPathInput(_dirBox.Text);
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                MessageBox.Show(this, Program.L("请选择有效的安装目录。", "Please choose a valid installation folder."), Program.L("提示", "Notice"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _dirBox.Text = targetDir;

            _installing = true;
            _hasError = false;
            _langBtn.Enabled = false;
            _dirBox.Enabled = false;
            _browseBtn.Enabled = false;
            _chkDesktop.Enabled = false;
            _chkStartMenu.Enabled = false;
            _chkAssoc.Enabled = false;
            _installBtn.Enabled = false;
            _cancelBtn.Enabled = false;
            _statusLabel.ForeColor = Color.FromArgb(71, 85, 105);
            _statusLabel.Text = Program.L("正在初始化离线安装...", "Initializing offline installation...");

            bool desk = _chkDesktop.Checked;
            bool sm = _chkStartMenu.Checked;
            bool assoc = _chkAssoc.Checked;

            var t = new Thread(() =>
            {
                try
                {
                    Program.RunInstall(targetDir, desk, sm, assoc, true, (pct, msg) =>
                    {
                        if (!IsDisposed)
                        {
                            BeginInvoke((Action)(() =>
                            {
                                _progress.Value = Math.Min(100, Math.Max(0, pct));
                                _statusLabel.Text = msg;
                            }));
                        }
                    });
                    _installedDir = Path.GetFullPath(targetDir);
                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _installing = false;
                            _completed = true;
                            _langBtn.Enabled = true;
                            _progress.Value = 100;
                            _statusLabel.ForeColor = Color.FromArgb(5, 150, 105);
                            _statusLabel.Text = Program.L("安装成功！随时可在开始菜单或“应用和功能”中管理与卸载。", "Installation succeeded! Manage or uninstall anytime from Start Menu or Installed Apps.");
                            _chkLaunch.Visible = true;
                            _cancelBtn.Visible = false;
                            _installBtn.Enabled = true;
                            _installBtn.Text = Program.L("完成", "Finish");
                        }));
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _installing = false;
                            _hasError = true;
                            _langBtn.Enabled = true;
                            _dirBox.Enabled = true;
                            _browseBtn.Enabled = true;
                            _chkDesktop.Enabled = true;
                            _chkStartMenu.Enabled = true;
                            _chkAssoc.Enabled = true;
                            _installBtn.Enabled = true;
                            _cancelBtn.Enabled = true;
                            _statusLabel.ForeColor = Color.FromArgb(220, 38, 38);
                            _statusLabel.Text = Program.L("安装失败：", "Installation failed: ") + ex.Message;
                            MessageBox.Show(this, ex.Message, Program.L("安装未完成", "Installation Failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                }
            }) { IsBackground = true };
            t.Start();
        }
    }
#endif

    internal sealed class UninstallForm : Form
    {
        private readonly string _installDir;
        private readonly HeaderBannerPanel _banner;
        private readonly Button _langBtn;
        private readonly Label _locLabel;
        private readonly CheckBox _chkRemoveData;
        private readonly ProgressBar _progress;
        private readonly Label _statusLabel;
        private readonly Button _uninstBtn;
        private readonly Button _cancelBtn;
        private bool _running;
        private bool _done;
        private bool _hasError;

        public UninstallForm(string installDir)
        {
            _installDir = installDir;
            float s = Program.GetDpiScale(this);
            Icon appIcon = Program.ExtractSelfIcon();
            Icon = appIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Program.S(526, s), Program.S(318, s));
            Font = new Font(Program.UiFontName, 9.0f);
            BackColor = Color.FromArgb(248, 250, 252);

            _banner = new HeaderBannerPanel("", "", appIcon, s);
            _langBtn = new Button
            {
                Size = new Size(Program.S(68, s), Program.S(26, s)),
                Location = new Point(Program.S(526 - 84, s), Program.S(14, s)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(76, 29, 149),
                ForeColor = Color.White,
                Cursor = Cursors.Hand,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            _langBtn.FlatAppearance.BorderColor = Color.FromArgb(196, 181, 253);
            _langBtn.FlatAppearance.BorderSize = 1;
            _langBtn.Click += (senderObj, eArgs) =>
            {
                if (_running) return;
                Program.IsChinese = !Program.IsChinese;
                ApplyLanguage();
            };
            _banner.Controls.Add(_langBtn);
            Controls.Add(_banner);

            _locLabel = new Label
            {
                Location = new Point(Program.S(22, s), Program.S(102, s)),
                Size = new Size(Program.S(482, s), Program.S(24, s)),
                ForeColor = Color.FromArgb(30, 41, 59)
            };
            Controls.Add(_locLabel);

            _chkRemoveData = new CheckBox
            {
                Checked = false,
                Location = new Point(Program.S(24, s), Program.S(136, s)),
                AutoSize = true
            };
            Controls.Add(_chkRemoveData);

            _progress = new ProgressBar
            {
                Location = new Point(Program.S(22, s), Program.S(176, s)),
                Size = new Size(Program.S(482, s), Program.S(20, s)),
                Minimum = 0,
                Maximum = 100
            };
            Controls.Add(_progress);

            _statusLabel = new Label
            {
                Location = new Point(Program.S(22, s), Program.S(206, s)),
                Size = new Size(Program.S(482, s), Program.S(26, s)),
                ForeColor = Color.FromArgb(71, 85, 105),
                Font = new Font(Program.UiFontName, 8.6f)
            };
            Controls.Add(_statusLabel);

            _cancelBtn = new Button
            {
                Location = new Point(Program.S(312, s), Program.S(258, s)),
                Size = new Size(Program.S(88, s), Program.S(34, s)),
                FlatStyle = FlatStyle.System
            };
            _cancelBtn.Click += (senderObj, eArgs) => { if (!_running) Close(); };
            Controls.Add(_cancelBtn);

            _uninstBtn = new Button
            {
                Location = new Point(Program.S(408, s), Program.S(258, s)),
                Size = new Size(Program.S(96, s), Program.S(34, s)),
                BackColor = Color.FromArgb(220, 38, 38),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _uninstBtn.FlatAppearance.BorderSize = 0;
            _uninstBtn.Click += UninstBtn_Click;
            Controls.Add(_uninstBtn);

            ApplyLanguage();
        }

        private void ApplyLanguage()
        {
            Text = Program.L("卸载 ", "Uninstall ") + Program.AppName;
            _banner.SetText(
                Program.L("卸载 RFPlanner", "Uninstall RFPlanner"),
                Program.L("按安装清单安全移除程序组件、快捷方式与文件关联", "Safely remove app files, shortcuts, and file associations"));
            _langBtn.Text = Program.IsChinese ? "English" : "中文";
            _locLabel.Text = Program.L("安装位置：", "Install folder: ") + _installDir;
            _chkRemoveData.Text = Program.L(
                "同时删除个人工程与器件库（%LOCALAPPDATA%\\RFPlanner）",
                "Also delete user projects and library (%LOCALAPPDATA%\\RFPlanner)");
            _cancelBtn.Text = Program.L("取消", "Cancel");
            _uninstBtn.Text = _done ? Program.L("关闭", "Close") : Program.L("确认卸载", "Uninstall");
            if (_done)
                _statusLabel.Text = Program.L("RFPlanner 已卸载完成。", "RFPlanner has been uninstalled.");
            else if (!_running && !_hasError)
                _statusLabel.Text = Program.L("确认卸载后将仅移除安装清单内的程序文件（默认保留个人工程）。", "Only manifest-tracked program files will be removed (user projects kept by default).");
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running)
            {
                e.Cancel = true;
                return;
            }
            base.OnFormClosing(e);
        }

        private void UninstBtn_Click(object sender, EventArgs e)
        {
            if (_done) { Close(); return; }
            _running = true;
            _hasError = false;
            _langBtn.Enabled = false;
            _chkRemoveData.Enabled = false;
            _uninstBtn.Enabled = false;
            _cancelBtn.Enabled = false;

            bool rmData = _chkRemoveData.Checked;
            var t = new Thread(() =>
            {
                try
                {
                    Program.RunUninstall(_installDir, true, rmData, false, (pct, msg) =>
                    {
                        if (!IsDisposed)
                        {
                            BeginInvoke((Action)(() =>
                            {
                                _progress.Value = Math.Min(100, Math.Max(0, pct));
                                _statusLabel.Text = msg;
                            }));
                        }
                    });
                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _running = false;
                            _done = true;
                            _langBtn.Enabled = true;
                            _progress.Value = 100;
                            _statusLabel.ForeColor = Color.FromArgb(5, 150, 105);
                            _statusLabel.Text = Program.L("RFPlanner 已卸载完成。", "RFPlanner has been uninstalled.");
                            _cancelBtn.Visible = false;
                            _uninstBtn.Enabled = true;
                            _uninstBtn.BackColor = Color.FromArgb(109, 40, 217);
                            _uninstBtn.Text = Program.L("关闭", "Close");
                        }));
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _running = false;
                            _hasError = true;
                            _langBtn.Enabled = true;
                            _chkRemoveData.Enabled = true;
                            _uninstBtn.Enabled = true;
                            _cancelBtn.Enabled = true;
                            _statusLabel.ForeColor = Color.FromArgb(220, 38, 38);
                            _statusLabel.Text = Program.L("卸载失败：", "Uninstall failed: ") + ex.Message;
                            MessageBox.Show(this, ex.Message, Program.L("卸载未完成", "Uninstall Failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                }
            }) { IsBackground = true };
            t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (_done)
                Program.ScheduleSelfDelete(_installDir);
        }
    }
}
