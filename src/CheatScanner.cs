using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace NeurasSS
{
    internal enum Severity
    {
        Info = 0,
        Suspicious = 1,
        Critical = 2
    }

    internal sealed class Finding
    {
        public Severity Level;
        public string Category;
        public string Title;
        public string Details;
        public string TargetPath;
    }

    internal sealed class LoadedDllEntry
    {
        public uint Pid;
        public string Name;
        public string Path;
        public bool Signed;
        public string Status;
        public Severity Level;
    }

    internal sealed class ModEntry
    {
        public string SourceDir;
        public string FileName;
        public string ModId;
        public string Match, Evidence;
        public string Status;
        public Severity Level;
        public string FullPath;
    }

    internal sealed class DiskHitEntry
    {
        public string Type;       // EXE / ПАПКА / JAR / DLL / MUICache / Prefetch
        public string Name;
        public string MatchedKeyword;
        public string LastModified;
        public string Path;
        public Severity Level;
    }

    internal sealed class BrowserHitEntry
    {
        public string Browser;
        public string Keyword;
        public string Url;
    }

    internal sealed partial class ScanReport
    {
        public DateTime Timestamp = DateTime.Now;
        public DateTime SystemBootTime = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount & Int32.MaxValue);
        public DateTime? MinecraftStartTime;
        public DateTime? ExplorerStartTime;
        public double ScanDurationSec;
        public bool IsAdmin;
        public List<Finding> Findings = new List<Finding>();
        public List<LoadedDllEntry> LoadedDlls = new List<LoadedDllEntry>();
        public List<ModEntry> Mods = new List<ModEntry>();
        public List<DiskHitEntry> DiskHits = new List<DiskHitEntry>();
        public List<BrowserHitEntry> BrowserHits = new List<BrowserHitEntry>();
        public List<UsbEntry> UsbHistory = new List<UsbEntry>();
        public List<MacroEntry> Macros = new List<MacroEntry>();
        public List<AntiBypassEntry> AntiBypassChecks = new List<AntiBypassEntry>();
        public List<string> ProcessLog = new List<string>();
        public int MinecraftProcessesFound;
        public int ModsScanned;
        public int DllsScanned;
        public int FilesScanned;
        public int BrowsersScanned;

        public int CriticalCount { get { return Findings.Count(f => f.Level == Severity.Critical); } }
        public int SuspiciousCount { get { return Findings.Count(f => f.Level == Severity.Suspicious); } }

        public void Add(Severity level, string category, string title, string details, string targetPath = null)
        {
            Findings.Add(new Finding
            {
                Level = level,
                Category = category,
                Title = title,
                Details = details,
                TargetPath = targetPath
            });
        }

    }

    internal sealed partial class CheatScanner
    {
        public static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        internal static int JarWorkers(int cores) { return Math.Min(3,Math.Max(1,cores/2)); }

        private ScanReport RunFull(Action<int, string> progress, ReviewOptions options, CancellationToken stop)
        {
            var sw = Stopwatch.StartNew();
            var report = new ScanReport { IsAdmin = IsAdministrator(), Options=options };
            var discoveredGameDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            progress(3,"Проверка названия System DLC в активных запусках Python…");
            LivePython.Check(report,stop);
            stop.ThrowIfCancellationRequested();

            // Capture accurate Windows boot time via WMI if available
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
                foreach (ManagementObject o in s.Get())
                {
                    string raw = o["LastBootUpTime"] as string;
                    if (!string.IsNullOrEmpty(raw))
                        report.SystemBootTime = ManagementDateTimeConverter.ToDateTime(raw);
                }
            }
            catch { }

            if (!report.IsAdmin)
            {
                report.Add(Severity.Info, "Система",
                    "Запущено без прав Администратора",
                    "Некоторые источники могут быть недоступны.");
            }

            // Stage 1: Minecraft Java processes & JVM flags
            progress(10, "Поиск процессов Minecraft (javaw.exe) и JVM-аргументов...");
            var mcPids = ScanMinecraftProcesses(report, discoveredGameDirs);

            // Stage 2: Loaded DLLs & Manual-Map injection scan inside Minecraft processes
            progress(28, "Анализ загруженных DLL, цифровых подписей и скрытых инжектов...");
            if (mcPids.Count > 0)
            {
                foreach (uint pid in mcPids)
                {
                    stop.ThrowIfCancellationRequested();
                    ScanProcessDllsAndMemory(pid, report);
                }
            }
            else
            {
                ScanOfflineDllsOnDisk(report);
            }

            // Stage 3: Minecraft directories (mods, versions\*\mods, resourcepacks, logs)
            progress(48, "Глубокая проверка модов (.jar), версий, ресурспаков (X-Ray) и логов...");
            CollectDefaultGameDirs(discoveredGameDirs);
            var scannedModDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in discoveredGameDirs)
            {
                stop.ThrowIfCancellationRequested();
                ScanMinecraftDirectory(dir, report, scannedModDirs,stop);
            }

            progress(56,"Проверка скриптов Python в папках Minecraft...");
            PythonReview.CheckGameFiles(discoveredGameDirs.Concat(scannedModDirs),report,stop);

            // Stage 4: Running external cheats, autoclickers & injectors
            progress(60, "Проверка запущенных процессов (кликеры, инжекторы, чит-лоадеры)...");
            ScanExternalProcesses(report);

            // Stage 5: Deep EXE, Cheat Folders, Renamed Unsigned EXEs, MUICache + BAM + Win11 PCA + ShimCache
            progress(68, "Сканирование EXE, переименованных лоадеров, BAM, Win11 PCA и ShimCache...");
            ScanCheatExesAndFolders(report);
            ScanMuiCacheAndHistory(report);
            ScanPcaShimAndRenamedExes(report);

            // Stage 6: Browser history (strictly filtered for Minecraft cheat URLs/downloads)
            progress(80, "Проверка истории браузеров (Chrome, Edge, Opera, Yandex, Brave, Firefox)...");
            ScanBrowserHistory(report);

            // Stage 7: USB history, Mouse macros, Anti-Bypass services/EventLog & Prefetch
            progress(90, "Проверка USB-флешек, макросов мышек, служб, очистки логов и Prefetch...");
            ScanUsbMacrosAndAntiBypass(report);
            ScanTamperingAndPrefetch(report);

            stop.ThrowIfCancellationRequested();
            progress(96,"Проверка драйверов и журналов Windows…");
            report.Drivers.Run(report,stop);
            stop.ThrowIfCancellationRequested();
            report.ReleaseCatalog();
            report.Completed = true;
            sw.Stop();
            report.ScanDurationSec = sw.Elapsed.TotalSeconds;
            progress(100, string.Format("Проверка завершена за {0:0.00} сек!", report.ScanDurationSec));
            return report;
        }

        private List<uint> ScanMinecraftProcesses(ScanReport report, HashSet<string> gameDirs)
        {
            var mcPids = new List<uint>();
            var cmdMap = GetProcessCommandLines();

            foreach (Process proc in Process.GetProcesses())
            {
                try
                {
                    string pname = proc.ProcessName.ToLowerInvariant();
                    if (pname != "javaw" && pname != "java") continue;

                    string cmd = cmdMap.ContainsKey(proc.Id) ? cmdMap[proc.Id] : "";
                    bool looksLikeMc = cmd.IndexOf("minecraft", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("net.minecraft", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("fabric", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("forge", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("lunar", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("badlion", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("tlauncher", StringComparison.OrdinalIgnoreCase) >= 0
                        || cmd.IndexOf("lwjgl", StringComparison.OrdinalIgnoreCase) >= 0
                        || string.IsNullOrEmpty(cmd);

                    if (!looksLikeMc) continue;

                    mcPids.Add((uint)proc.Id);
                    report.MinecraftProcessesFound++;

                    DateTime started = DateTime.MinValue;
                    try { started = proc.StartTime; } catch { }
                    if (started != DateTime.MinValue && (!report.MinecraftStartTime.HasValue || started > report.MinecraftStartTime.Value))
                        report.MinecraftStartTime = started;
                    TimeSpan uptime = started != DateTime.MinValue ? (DateTime.Now - started) : TimeSpan.Zero;

                    string infoLine = string.Format("PID {0} ({1}.exe) | Запущен: {2} (аптайм {3:hh\\:mm\\:ss})",
                        proc.Id, proc.ProcessName,
                        started != DateTime.MinValue ? started.ToString("HH:mm:ss") : "?",
                        uptime);
                    report.ProcessLog.Add(infoLine);
                    report.Add(Severity.Info, "Minecraft", "Найден процесс Minecraft: PID " + proc.Id, infoLine);

                    if (started != DateTime.MinValue && uptime.TotalMinutes < 4.0)
                    {
                        report.Add(Severity.Info, "Анти-SS",
                            "Minecraft был перезапущен менее 4 минут назад!",
                            "Время запуска: " + started.ToString("HH:mm:ss") + ".");
                    }

                    if (!string.IsNullOrEmpty(cmd))
                    {
                        if (cmd.IndexOf("-javaagent:", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bool knownLauncherAgent = cmd.IndexOf("authlib-injector", StringComparison.OrdinalIgnoreCase) >= 0
                                || cmd.IndexOf("lunar", StringComparison.OrdinalIgnoreCase) >= 0
                                || cmd.IndexOf("elyby", StringComparison.OrdinalIgnoreCase) >= 0;

                            report.Add(knownLauncherAgent ? Severity.Info : Severity.Critical,
                                "JVM Инжект",
                                knownLauncherAgent ? "Обнаружен -javaagent (лаунчер/скины)" : "Подозрительно • агент JVM",
                                ExtractFlagContext(cmd, "-javaagent:"));
                        }
                        if (cmd.IndexOf("-agentpath:", StringComparison.OrdinalIgnoreCase) >= 0
                            || cmd.IndexOf("-agentlib:", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            report.Add(Severity.Critical, "JVM Инжект",
                                "Подозрительно • нативный агент JVM",
                                ExtractFlagContext(cmd, "-agent"));
                        }
                        if (cmd.IndexOf("-XX:+DisableAttachMechanism", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            bool isLunarOrBadlion = cmd.IndexOf("lunar", StringComparison.OrdinalIgnoreCase) >= 0
                                || cmd.IndexOf("badlion", StringComparison.OrdinalIgnoreCase) >= 0;
                            report.Add(isLunarOrBadlion ? Severity.Info : Severity.Suspicious, "JVM Защита",
                                isLunarOrBadlion
                                    ? "Флаг -XX:+DisableAttachMechanism (стандартный флаг Lunar/Badlion)"
                                    : "Флаг -XX:+DisableAttachMechanism (скрытие JVM-инспекции)",
                                isLunarOrBadlion
                                    ? "Используется клиентами Lunar/Badlion по умолчанию."
                                    : "Проверьте настройки лаунчера.");
                        }

                        string cheatArg = Signatures.MatchKeyword(cmd, Signatures.CheatKeywords);
                        if (cheatArg != null)
                        {
                            report.Add(Severity.Critical, "JVM Аргументы",
                                "Совпадение в параметрах запуска • " + cheatArg,
                                cmd.Length > 260 ? cmd.Substring(0, 260) + "..." : cmd);
                        }

                        Match m = Regex.Match(cmd, @"--gameDir\s+(?:""([^""]+)""|(\S+))", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            string gd = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
                            if (Directory.Exists(gd)) gameDirs.Add(gd);
                        }
                    }
                }
                catch { }
            }

            if (mcPids.Count == 0)
            {
                report.Add(Severity.Info, "Minecraft",
                    "Запущенный процесс Minecraft (javaw.exe) не найден!",
                    "Данных о запущенной игре нет. Локальные файлы проверены отдельно.");
            }

            return mcPids;
        }

        private void ScanProcessDllsAndMemory(uint pid, ScanReport report)
        {
            string modErr;
            var modules = Win32Native.GetProcessModules(pid, out modErr);
            if ((!string.IsNullOrEmpty(modErr) || modules.Count == 0))
            {
                // Fallback via .NET Process.Modules if Toolhelp32 failed
                try
                {
                    using (var p = Process.GetProcessById((int)pid))
                    {
                        foreach (ProcessModule pm in p.Modules)
                        {
                            modules.Add(new Win32Native.ModuleInfo
                            {
                                Name = pm.ModuleName,
                                Path = pm.FileName,
                                BaseAddress = (ulong)pm.BaseAddress.ToInt64(),
                                Size = (uint)pm.ModuleMemorySize
                            });
                        }
                        if (modules.Count > 0) modErr = null;
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(modErr) && modules.Count == 0)
            {
                report.Add(Severity.Suspicious, "DLL Инспектор", "Ошибка чтения DLL процесса PID " + pid, modErr);
                return;
            }

            foreach (var mod in modules)
            {
                report.DllsScanned++;
                string name = mod.Name ?? "";
                string path = mod.Path ?? "";
                bool isWinSys = Signatures.IsWindowsSystemDll(path);
                bool isTrustedDir = Signatures.IsTrustedDllPath(path);
                bool isMcNative = Signatures.IsKnownMinecraftNativeDll(name, path);
                bool isHighRiskDir = Signatures.IsHighRiskPath(path);
                string kwName = isWinSys ? null : Signatures.BinaryMatch(name);


                bool signed = (isTrustedDir && !isHighRiskDir && kwName == null)
                    ? true
                    : Win32Native.IsFileSigned(path);
                mod.IsSigned = signed;

                Severity lvl = Severity.Info;
                string status = "OK";

                if (kwName != null)
                {
                    lvl = Severity.Suspicious;
                    status = "Подозрительно";
                    report.Add(lvl, "DLL Инспектор",
                        "Совпадение имени в Minecraft (PID " + pid + "): " + name,
                        "Совпадение: '" + kwName + "' | Подпись: " + (signed ? "ДА" : "НЕТ") + " | Путь: " + path,
                        path);
                }
                else if (!signed && isHighRiskDir && !isMcNative)
                {
                    lvl = Severity.Critical;
                    status = "ИНЖЕКТ ИЗ TEMP/ЗАГРУЗОК";
                    report.Add(Severity.Critical, "Инжект DLL",
                        "Неподписанная DLL загружена из опасной папки: " + name,
                        "PID " + pid + " | Путь: " + path,
                        path);
                }
                else if (!signed && !isTrustedDir && !isMcNative && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    lvl = Severity.Suspicious;
                    status = "БЕЗ ПОДПИСИ";
                    report.Add(Severity.Suspicious, "DLL Инспектор",
                        "Неподписанная сторонняя DLL в Minecraft: " + name,
                        "PID " + pid + " | Путь: " + path,
                        path);
                }

                report.LoadedDlls.Add(new LoadedDllEntry
                {
                    Pid = pid,
                    Name = name,
                    Path = path,
                    Signed = signed,
                    Status = status,
                    Level = lvl
                });
            }

            int rwxCount;
            string memErr;
            var hiddenPes = Win32Native.ScanForManualMapPe(pid, out rwxCount, out memErr);
            if (!string.IsNullOrEmpty(memErr))
            {
                report.Add(Severity.Info, "Память JVM", "Сканирование памяти PID " + pid + " ограничено", memErr);
            }
            else
            {
                report.ProcessLog.Add(string.Format("PID {0} память: приватных RWX-регионов = {1}, скрытых PE-заголовков = {2}",
                    pid, rwxCount, hiddenPes.Count));
                foreach (var hit in hiddenPes)
                {
                    report.Add(Severity.Critical, "Manual-Map Инжект",
                        string.Format("Обнаружен скрытый PE/DLL-заголовок в приватной памяти Minecraft (PID {0})!", pid),
                        string.Format("Адрес: 0x{0:X} | Размер: {1} КБ | Права: {2} (признак скрытого DLL-инжекта)",
                            hit.Address, hit.RegionSize / 1024, hit.Protection));
                }
            }

            // Self-Destruct Memory String Scanner inside javaw.exe
            long memScannedBytes;
            var memStrings = Win32Native.ScanMemoryForStrings(pid, Signatures.MemoryCheatStrings, out memScannedBytes);
            report.ProcessLog.Add(string.Format("PID {0} String Scanner: просканировано {1:0.0} МБ, совпадений: {2}",
                pid, memScannedBytes / (1024.0 * 1024.0), memStrings.Count));
            foreach (var ms in memStrings)
            {
                report.Add(Severity.Critical, "Память MC (Self-Destruct)",
                    string.Format("В памяти Minecraft (PID {0}) найдено совпадение • '{1}'", pid, ms.Pattern),
                    string.Format("Адрес: 0x{0:X} | Контекст: {1}", ms.Address, ms.Context));
            }
        }

        private void ScanPcaShimAndRenamedExes(ScanReport report)
        {
            // 1. Windows 10/11 PCA + ShimCache
            var pcaHits = ForensicTools.ScanPcaAndShimCache();
            foreach (var p in pcaHits)
            {
                string fname = Path.GetFileName(p.Path);
                report.DiskHits.Add(new DiskHitEntry
                {
                    Type = p.Source,
                    Name = fname,
                    MatchedKeyword = p.MatchedKeyword,
                    LastModified = p.LastRun,
                    Path = p.Path,
                    Level = Severity.Critical
                });
                report.Add(Severity.Critical, "История запусков (" + p.Source + ")",
                    "История запуска • " + fname + (p.Deleted ? " (файл не найден)" : ""),
                    "Сигнатура: '" + p.MatchedKeyword + "' | " + p.LastRun + " | Путь: " + p.Path,
                    p.Path);
            }

            // 2. Renamed / spoofed unsigned EXEs in Downloads / Desktop / Temp
            var renamed = ForensicTools.InspectRenamedUnsignedExes();
            foreach (var r in renamed)
            {
                report.DiskHits.Add(new DiskHitEntry
                {
                    Type = "ПОДМЕНА EXE",
                    Name = r.FileName,
                    MatchedKeyword = string.IsNullOrEmpty(r.OriginalName) ? "переименован" : r.OriginalName,
                    LastModified = r.Modified,
                    Path = r.FullPath,
                    Level = Severity.Critical
                });
                report.Add(Severity.Critical, "Переименованный EXE",
                    "Подозрительная подмена EXE: " + r.FileName,
                    r.Reason + (!string.IsNullOrEmpty(r.OriginalName) ? " | OriginalFilename: " + r.OriginalName : "") + " | " + r.FullPath,
                    r.FullPath);
            }
        }

        private void ScanUsbMacrosAndAntiBypass(ScanReport report)
        {
            // 1. USB flash drives
            report.UsbHistory = ForensicTools.ReadUsbHistory();
            foreach (var u in report.UsbHistory.Where(x => x.Recent))
            {
                report.Add(Severity.Info, "USB / Флешка",
                    "Недавняя активность USB-флешки (<60 мин): " + u.DeviceName,
                    string.Format("Время: {0} | Источник: {1} | ID: {2}",
                        u.LastSeen == DateTime.MinValue ? "—" : u.LastSeen.ToString("HH:mm:ss"), u.Source, u.Serial));
            }

            // 2. Anti-Bypass services & EventLog tampering
            report.AntiBypassChecks = ForensicTools.CheckAntiBypassAndServices();
            foreach (var ab in report.AntiBypassChecks)
            {
                if (ab.Critical)
                    report.Add(Severity.Critical, "Анти-обход (" + ab.Category + ")", ab.Name + " — " + ab.Status, ab.Details);
                else if (ab.Suspicious)
                    report.Add(Severity.Suspicious, "Анти-обход (" + ab.Category + ")", ab.Name + " — " + ab.Status, ab.Details);
            }

            // 3. Mouse macros & gaming software
            report.Macros = ForensicTools.ScanMacrosAndMouseSoftware();
            foreach (var m in report.Macros)
            {
                bool isScript = m.Path.EndsWith(".ahk", StringComparison.OrdinalIgnoreCase)
                    || m.Path.EndsWith(".amc", StringComparison.OrdinalIgnoreCase)
                    || m.Path.EndsWith(".mgn", StringComparison.OrdinalIgnoreCase)
                    || m.Path.EndsWith(".krn", StringComparison.OrdinalIgnoreCase)
                    || m.Path.EndsWith(".bmk", StringComparison.OrdinalIgnoreCase);

                if (isScript || m.Recent || m.Vendor == "Keyran" || m.Vendor == "BotMek")
                {
                    report.Add(Severity.Info, "Макросы / Мышь",
                        "Обнаружен макрос / софт мыши: " + m.Name,
                        string.Format("Вендор: {0} | Изм.: {1} | Путь: {2}",
                            m.Vendor,
                            m.LastModified == DateTime.MinValue ? "—" : m.LastModified.ToString("yyyy-MM-dd HH:mm"),
                            m.Path),
                        File.Exists(m.Path) || Directory.Exists(m.Path) ? m.Path : null);
                }
            }
        }

        /// <summary>
        /// When Minecraft is not running, still inspect DLLs in Minecraft/launcher natives and high-risk folders
        /// (Temp, Downloads, Desktop) so the DLL tab is informative and catches dropped cheat DLLs.
        /// </summary>
        private void ScanOfflineDllsOnDisk(ScanReport report)
        {
            report.LoadedDlls.Add(new LoadedDllEntry
            {
                Pid = 0,
                Name = "Minecraft (javaw.exe) не запущен",
                Path = "Запустите игру для проверки инжектов в память. Ниже показаны DLL из папок MC / Загрузок / Рабочего стола / Temp.",
                Signed = true,
                Status = "ИНФО (MC ЗАКРЫТ)",
                Level = Severity.Info
            });

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] dirs =
            {
                Path.Combine(appData, ".minecraft", "bin"),
                Path.Combine(appData, ".minecraft", "natives"),
                Path.Combine(userProf, ".lunarclient", "offline", "multiver", "natives"),
                Path.Combine(userProf, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.GetTempPath()
            };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    var opt = d.Equals(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
                        ? SearchOption.TopDirectoryOnly
                        : SearchOption.AllDirectories;
                    foreach (string dll in Directory.GetFiles(d, "*.dll", opt))
                    {
                        if (!seen.Add(dll)) continue;
                        if (report.LoadedDlls.Count > 220) break;

                        string name = Path.GetFileName(dll);
                        bool isMcNative = Signatures.IsKnownMinecraftNativeDll(name, dll);
                        string kwName = Signatures.BinaryMatch(name);


                        // Fast signature check only for non-known-native DLLs
                        bool signed = isMcNative ? true : Win32Native.IsFileSigned(dll);
                        report.DllsScanned++;

                        Severity lvl = Severity.Info;
                        string status = isMcNative ? "MC NATIVE (ДИСК)" : "OK (ДИСК)";
                        if (kwName != null)
                        {
                            lvl = Severity.Suspicious;
                            status = "Подозрительно";
                        }
                        else if (!signed && !isMcNative)
                        {
                            lvl = Severity.Suspicious;
                            status = "БЕЗ ПОДПИСИ (ДИСК)";
                        }

                        report.LoadedDlls.Add(new LoadedDllEntry
                        {
                            Pid = 0,
                            Name = name,
                            Path = dll,
                            Signed = signed,
                            Status = status,
                            Level = lvl
                        });
                    }
                }
                catch { report.Skipped++; }
            }
        }

        private void CollectDefaultGameDirs(HashSet<string> dirs)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            string[] candidates =
            {
                Path.Combine(appData, ".minecraft"),
                Path.Combine(appData, ".tlauncher", "legacy", "Minecraft", "game"),
                Path.Combine(appData, "PrismLauncher", "instances"),
                Path.Combine(appData, "ModrinthApp", "profiles"),
                Path.Combine(userProf, "curseforge", "minecraft", "Instances"),
                Path.Combine(appData, ".feather"),
                Path.Combine(userProf, ".lunarclient", "offline", "multiver"),
                Path.Combine(userProf, ".lunarclient", "profiles"),
                Path.Combine(userProf, ".lunarclient", "settings", "game"),
                Path.Combine(appData, ".minecraft", "labymod-neo", "instances"),
                Path.Combine(localApp, "Programs", "ModrinthApp")
            };

            foreach (string c in candidates)
            {
                if (!Directory.Exists(c)) continue;
                if (c.EndsWith("instances", StringComparison.OrdinalIgnoreCase)
                    || c.EndsWith("profiles", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(c))
                        {
                            string mcSub = Path.Combine(sub, ".minecraft");
                            if (Directory.Exists(mcSub)) dirs.Add(mcSub);
                            else if (Directory.Exists(Path.Combine(sub, "mods"))) dirs.Add(sub);
                        }
                    }
                    catch { }
                }
                else
                {
                    dirs.Add(c);
                }
            }
        }

        private void ScanMinecraftDirectory(string gameDir, ScanReport report, HashSet<string> scannedModDirs,CancellationToken stop)
        {
            // Collect <gameDir>\mods AND TLauncher/custom <gameDir>\versions\*\mods
            var modDirsToScan = new List<string>();
            string mainMods = Path.Combine(gameDir, "mods");
            if (Directory.Exists(mainMods) && scannedModDirs.Add(mainMods))
                modDirsToScan.Add(mainMods);

            string versionsDir = Path.Combine(gameDir, "versions");
            if (Directory.Exists(versionsDir))
            {
                try
                {
                    foreach (string ver in Directory.GetDirectories(versionsDir))
                    {
                        string vMods = Path.Combine(ver, "mods");
                        if (Directory.Exists(vMods) && scannedModDirs.Add(vMods))
                            modDirsToScan.Add(vMods);
                    }
                }
                catch { report.Skipped++; }
            }

            // Collect all .jar mods across discovered mod directories and inspect in parallel for max speed
            var jarQueue = new List<Tuple<string, string>>();
            foreach (string modsDir in modDirsToScan)
            {
                try
                {
                    DateTime dirMod = Directory.GetLastWriteTime(modsDir);
                    if ((DateTime.Now - dirMod).TotalMinutes < 10.0)
                    {
                        report.Add(Severity.Info, "Анти-SS",
                            "Папка mods изменялась менее 10 минут назад!",
                            "Время изменения: " + dirMod.ToString("HH:mm:ss") + " | " + modsDir,
                            modsDir);
                    }

                    foreach (string jar in Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.AllDirectories))
                    {
                        stop.ThrowIfCancellationRequested();
                        jarQueue.Add(Tuple.Create(jar, modsDir));
                    }
                }
                catch(OperationCanceledException) { throw; }
                catch { report.Skipped++; }
            }

            if (jarQueue.Count > 0)
            {
                object sync = new object();
                Parallel.ForEach(jarQueue, new ParallelOptions { MaxDegreeOfParallelism = JarWorkers(Environment.ProcessorCount), CancellationToken=stop }, pair =>
                {
                    Interlocked.Increment(ref report.ModsScanned);
                    InspectModJarThreadSafe(pair.Item1, pair.Item2, report, sync,stop);
                });
            }

            if (Directory.Exists(versionsDir))
            {
                try
                {
                    foreach (string ver in Directory.GetDirectories(versionsDir))
                    {
                        string vname = Path.GetFileName(ver);
                        string kw = Signatures.MatchCheatFileOrFolderName(vname, ver);
                        if (kw != null)
                        {
                            report.Add(Severity.Critical, "Чит-версия",
                                "Подозрительно • версия Minecraft • " + vname,
                                "Совпадение: '" + kw + "' | Путь: " + ver,
                                ver);
                            report.DiskHits.Add(new DiskHitEntry
                            {
                                Type = "ВЕРСИЯ",
                                Name = vname,
                                MatchedKeyword = kw,
                                LastModified = Directory.GetLastWriteTime(ver).ToString("yyyy-MM-dd HH:mm"),
                                Path = ver,
                                Level = Severity.Critical
                            });
                        }
                    }
                }
                catch { report.Skipped++; }
            }

            string rpDir = Path.Combine(gameDir, "resourcepacks");
            if (Directory.Exists(rpDir))
            {
                try
                {
                    foreach (string entry in Directory.GetFileSystemEntries(rpDir))
                    {
                        string name = Path.GetFileName(entry);
                        string kw = Signatures.MatchKeyword(name, Signatures.MinecraftOnlyKeywords);
                        if (kw != null)
                        {
                            Severity s = kw == "fullbright" ? Severity.Suspicious : Severity.Critical;
                            report.Add(s, "Ресурспак",
                                "Подозрительно • набор ресурсов • " + name,
                                "Совпадение: '" + kw + "' | Путь: " + entry,
                                entry);
                        }
                    }
                }
                catch { report.Skipped++; }
            }

            string logFile = Path.Combine(gameDir, "logs", "latest.log");
            if (File.Exists(logFile))
            {
                try
                {
                    using (var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        int lineNum = 0;
                        int hits = 0;
                        string line;
                        while ((line = sr.ReadLine()) != null && lineNum < 1500 && hits < 5)
                        {
                            lineNum++;
                            if (line.IndexOf("Loading", StringComparison.OrdinalIgnoreCase) < 0
                                && line.IndexOf("Mixin", StringComparison.OrdinalIgnoreCase) < 0
                                && line.IndexOf("mod", StringComparison.OrdinalIgnoreCase) < 0)
                                continue;

                            string kw = Signatures.MatchKeyword(line, Signatures.CheatKeywords);
                            if (kw != null)
                            {
                                hits++;
                                report.Add(Severity.Critical, "Лог Minecraft",
                                    "Совпадение в журнале игры • " + kw,
                                    line.Length > 200 ? line.Substring(0, 200) + "..." : line,
                                    logFile);
                            }
                        }
                    }
                }
                catch { report.Skipped++; }
            }
        }

        private void InspectModJarThreadSafe(string jarPath, string modsRoot, ScanReport report, object sync,System.Threading.CancellationToken stop)
        {
            string fileName = Path.GetFileName(jarPath);
            JarReview match;
            string hit=null;
            try {
                if(report.Hashes.Value.Count==0) match=JarReview.Inspect(jarPath);
                else using(var stream=File.OpenRead(jarPath)) {
                    hit=report.CheckDigest(stream,stop);
                    match=JarReview.Inspect(jarPath);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                lock (sync)
                {
                    report.Unreadable++;
                    if(hit!=null) report.Add(Severity.Suspicious,"Мод JAR","SHA-256 · "+hit,fileName,jarPath);
                    report.Add(Severity.Info, "Чтение", "JAR недоступен • " + fileName,
                        "Архив не прочитан полностью. Проверьте формат и права доступа.", jarPath);
                    report.Mods.Add(new ModEntry { SourceDir=modsRoot, FileName=fileName, ModId="",
                        Status="НЕ ПРОЧИТАН", Level=Severity.Suspicious, FullPath=jarPath });
                }
                return;
            }

            lock(sync)
            {
                if (match.Issues.Count>0)
                {
                    report.Skipped+=match.Issues.Count;
                    report.Add(Severity.Info,"Чтение","Часть метаданных недоступна • "+fileName,
                        string.Join(", ",match.Issues),jarPath);
                }
                bool review=match.NeedsReview || hit!=null;
                string names=hit==null ? match.Names : "SHA-256 · "+hit+(match.HasMatch ? " / "+match.Names : "");
                string evidence=hit==null ? match.Evidence : "Точное совпадение SHA-256 · "+hit+" "+match.Evidence;
                if(match.HasMatch || review)
                {
                    report.Add(review ? Severity.Suspicious : Severity.Info,
                        review ? "Мод JAR" : "Правила сервера",names+"  ·  "+fileName,
                        evidence+"  •  "+jarPath,jarPath);
                }
                report.Mods.Add(new ModEntry
                {
                    SourceDir=modsRoot, FileName=fileName, ModId=string.Join(", ",match.Ids),
                    Status=review ? "Подозрительно" : match.Issues.Count>0 ? "НЕПОЛНО" : match.HasMatch ? "ПРАВИЛА" : "—",
                    Level=review || match.Issues.Count>0 ? Severity.Suspicious : Severity.Info,
                    FullPath=jarPath, Match=names, Evidence=evidence
                });
            }
        }

        private void ScanExternalProcesses(ScanReport report)
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string name = p.ProcessName;
                    if (Signatures.IsWhitelistedAppOrPath(name)) continue;

                    string kw = Signatures.BinaryMatch(name) ?? Signatures.MatchKeyword(name, Signatures.SuspiciousProcesses)
                        ?? Signatures.MatchCheatFileOrFolderName(name, name);
                    if (kw != null)
                    {
                        string path = "";
                        try { path = p.MainModule != null ? p.MainModule.FileName : ""; } catch { }
                        if (Signatures.IsWhitelistedAppOrPath(path)) continue;

                        report.Add(Severity.Suspicious, "Внешний софт",
                            "Подозрительно • приложение • " + name + ".exe (PID " + p.Id + ")",
                            "Совпадение: '" + kw + "'" + (!string.IsNullOrEmpty(path) ? " | Путь: " + path : ""),
                            path);
                        report.ProcessLog.Add("[!] " + name + ".exe (PID " + p.Id + ") -> " + path);
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// Scans common user & root locations for Minecraft cheat loaders (.exe, .jar, .dll, .lnk, folders)
        /// such as Zenith Client, Nursultan, Delta, Celestial, Expensive, Vape, Doomsday, etc.
        /// </summary>
        private void ScanCheatExesAndFolders(ScanReport report)
        {
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string downloads = Path.Combine(userProf, "Downloads");
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.StartMenu);
            string tempDir = Path.GetTempPath();

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. User folders (depth 3 for Desktop/Downloads/Documents, depth 2 for AppData/LocalAppData/StartMenu/Temp)
            ScanDirRecursive(desktop, 3, report, seenPaths);
            ScanDirRecursive(downloads, 3, report, seenPaths);
            ScanDirRecursive(documents, 2, report, seenPaths);
            ScanDirRecursive(startMenu, 3, report, seenPaths);
            ScanDirRecursive(appData, 2, report, seenPaths);
            ScanDirRecursive(localApp, 2, report, seenPaths);
            ScanDirRecursive(tempDir, 1, report, seenPaths);

            // 2. Root of fixed & removable drives (depth 2 — catches C:\Zenith, C:\Nursultan, C:\Delta, D:\Cheats, etc.)
            string[] skipRootDirs =
            {
                "windows", "program files", "program files (x86)", "programdata",
                "users", "$recycle.bin", "system volume information", "recovery",
                "perflogs", "msocache", "intel", "amd", "nvidia", "drivers"
            };
            try
            {
                foreach (DriveInfo drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    if (drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.Removable) continue;

                    string root = drive.RootDirectory.FullName;
                    try
                    {
                        foreach (string f in Directory.GetFiles(root))
                        {
                            CheckSuspiciousFile(f, report, seenPaths);
                        }
                        foreach (string d in Directory.GetDirectories(root))
                        {
                            string dn = Path.GetFileName(d).ToLowerInvariant();
                            if (skipRootDirs.Contains(dn)) continue;
                            CheckSuspiciousFolder(d, report, seenPaths);
                            ScanDirRecursive(d, 2, report, seenPaths);
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private void ScanDirRecursive(string dir, int depth, ScanReport report, HashSet<string> seenPaths)
        {
            if (depth < 0 || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

            string lowDir = dir.ToLowerInvariant();
            if (lowDir.Contains(@"\node_modules\") || lowDir.Contains(@"\.git\")
                || lowDir.Contains(@"\.gemini\") || lowDir.Contains(@"\packages\")
                || lowDir.Contains(@"\microsoft\") || lowDir.Contains(@"\google\")
                || lowDir.Contains(@"\mozilla\") || lowDir.Contains(@"\cache\")
                || lowDir.Contains(@"\code cache\") || lowDir.Contains(@"\temp\lwjgl"))
                return;

            try
            {
                foreach (string file in Directory.GetFiles(dir))
                {
                    CheckSuspiciousFile(file, report, seenPaths);
                }
            }
            catch { report.Skipped++; }

            if (depth == 0) return;

            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    CheckSuspiciousFolder(sub, report, seenPaths);
                    ScanDirRecursive(sub, depth - 1, report, seenPaths);
                }
            }
            catch { report.Skipped++; }
        }

        private static readonly string[] TargetFileExts = { ".exe", ".dll", ".jar", ".lnk", ".zip", ".rar", ".7z", ".bat", ".cmd" };

        private void CheckSuspiciousFile(string filePath, ScanReport report, HashSet<string> seenPaths)
        {
            report.FilesScanned++;
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (!TargetFileExts.Contains(ext)) return;

            string fname = Path.GetFileName(filePath);
            if (fname.Equals("NeurasSS.exe", StringComparison.OrdinalIgnoreCase)
                || fname.Equals("NeurasCheck.exe", StringComparison.OrdinalIgnoreCase)) return;

            string kw = Signatures.MatchCheatFileOrFolderName(fname, filePath);
            if(kw==null && ext!=".dll" && ext!=".jar") kw=Signatures.MatchKeyword(fname, Signatures.SuspiciousProcesses);
            if (kw == null) return;
            if (!seenPaths.Add(filePath)) return;

            string typeTag = ext == ".exe" ? "EXE"
                : (ext == ".dll" ? "DLL"
                : (ext == ".jar" ? "JAR"
                : (ext == ".lnk" ? "ЯРЛЫК" : "АРХИВ")));

            string modified = "";
            try { modified = File.GetLastWriteTime(filePath).ToString("yyyy-MM-dd HH:mm"); } catch { }

            Severity lvl = Severity.Suspicious;

            report.DiskHits.Add(new DiskHitEntry
            {
                Type = typeTag,
                Name = fname,
                MatchedKeyword = kw,
                LastModified = modified,
                Path = filePath,
                Level = lvl
            });

            report.Add(lvl, "Чит-файл (" + typeTag + ")",
                "Совпадение по имени файла • " + fname,
                "Сигнатура: '" + kw + "' | Изменён: " + modified + " | Путь: " + filePath,
                filePath);
        }

        private void CheckSuspiciousFolder(string dirPath, ScanReport report, HashSet<string> seenPaths)
        {
            string dname = Path.GetFileName(dirPath);
            if (string.IsNullOrEmpty(dname)) return;

            string kw = Signatures.MatchCheatFileOrFolderName(dname, dirPath);
            if (kw == null) return;
            if (!seenPaths.Add(dirPath)) return;

            string modified = "";
            try { modified = Directory.GetLastWriteTime(dirPath).ToString("yyyy-MM-dd HH:mm"); } catch { }

            report.DiskHits.Add(new DiskHitEntry
            {
                Type = "ПАПКА",
                Name = dname,
                MatchedKeyword = kw,
                LastModified = modified,
                Path = dirPath,
                Level = Severity.Critical
            });

            report.Add(Severity.Critical, "Папка чита",
                "Совпадение по имени папки • " + dname,
                "Сигнатура: '" + kw + "' | Изменена: " + modified + " | Путь: " + dirPath,
                dirPath);
        }

        /// <summary>
        /// Reads HKCU MUICache & AppSwitched/Compatibility Assistant — works WITHOUT Admin rights
        /// and detects launched cheat .exe loaders even after deletion!
        /// </summary>
        private void ScanMuiCacheAndHistory(ScanReport report)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bamTimes = ForensicTools.ReadBamLaunchTimes();

            // First check BAM directly (gives exact launch timestamp of every executed .exe!)
            foreach (var kv in bamTimes)
            {
                if (!kv.Key.Contains("\\")) continue;
                string exePath = kv.Key;
                if (Signatures.IsWhitelistedAppOrPath(exePath)) continue;
                string exeName = Path.GetFileName(exePath);
                string kw = Signatures.MatchCheatFileOrFolderName(exeName, exePath)
                    ?? Signatures.MatchKeyword(exePath, Signatures.SuspiciousProcesses);
                if (kw != null && seen.Add(exePath))
                {
                    bool exists = File.Exists(exePath);
                    string timeStr = kv.Value.ToString("yyyy-MM-dd HH:mm:ss") + (exists ? "" : " (УДАЛЁН)");
                    report.DiskHits.Add(new DiskHitEntry
                    {
                        Type = "BAM (Запуск)",
                        Name = exeName,
                        MatchedKeyword = kw,
                        LastModified = timeStr,
                        Path = exePath,
                        Level = Severity.Critical
                    });
                    report.Add(Severity.Critical, "Запуск EXE (BAM)",
                        "История запуска • " + exeName + " в " + kv.Value.ToString("HH:mm:ss"),
                        "Сигнатура: '" + kw + "' | Время запуска: " + timeStr + " | Путь: " + exePath,
                        exists ? exePath : null);
                }
            }

            string[] regKeys =
            {
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache",
                @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store"
            };

            foreach (string keyPath in regKeys)
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
                    {
                        if (key == null) continue;
                        string sourceName = keyPath.Contains("MuiCache") ? "MUICache" : "AppCompat";

                        foreach (string valName in key.GetValueNames())
                        {
                            if (string.IsNullOrEmpty(valName)) continue;
                            string cleanPath = valName;
                            int dotFriendly = cleanPath.IndexOf(".FriendlyAppName", StringComparison.OrdinalIgnoreCase);
                            if (dotFriendly > 0) cleanPath = cleanPath.Substring(0, dotFriendly);
                            int dotCompany = cleanPath.IndexOf(".ApplicationCompany", StringComparison.OrdinalIgnoreCase);
                            if (dotCompany > 0) cleanPath = cleanPath.Substring(0, dotCompany);

                            if (!cleanPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                            if (Signatures.IsWhitelistedAppOrPath(cleanPath)) continue;

                            string exeName = Path.GetFileName(cleanPath);
                            string kw = Signatures.MatchCheatFileOrFolderName(exeName, cleanPath)
                                ?? Signatures.MatchKeyword(cleanPath, Signatures.SuspiciousProcesses);

                            if (kw != null && seen.Add(cleanPath))
                            {
                                bool exists = File.Exists(cleanPath);
                                DateTime bamDt;
                                string timeInfo;
                                if (bamTimes.TryGetValue(cleanPath, out bamDt) || bamTimes.TryGetValue(exeName, out bamDt))
                                    timeInfo = "Запуск: " + bamDt.ToString("dd.MM HH:mm:ss") + (exists ? "" : " (УДАЛЁН)");
                                else if (exists)
                                    timeInfo = File.GetLastWriteTime(cleanPath).ToString("yyyy-MM-dd HH:mm");
                                else
                                    timeInfo = "УДАЛЁН!";

                                report.DiskHits.Add(new DiskHitEntry
                                {
                                    Type = sourceName,
                                    Name = exeName,
                                    MatchedKeyword = kw,
                                    LastModified = timeInfo,
                                    Path = cleanPath,
                                    Level = Severity.Critical
                                });

                                report.Add(Severity.Critical, "История запусков (" + sourceName + ")",
                                    "История запуска • " + exeName + (exists ? "" : " (файл не найден)"),
                                    "Сигнатура: '" + kw + "' | " + timeInfo + " | Путь: " + cleanPath,
                                    exists ? cleanPath : null);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// Reads browser History / places.sqlite files read-only (with FileShare.ReadWrite) and extracts
        /// ONLY URLs matching Minecraft cheat keywords/domains. Never reads cookies, passwords, or tokens.
        /// </summary>
        private void ScanBrowserHistory(ScanReport report)
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            var historyFiles = new List<Tuple<string, string>>();

            // Chromium-based browsers (Default + Profile 1..3)
            var chromiumRoots = new[]
            {
                Tuple.Create("Chrome", Path.Combine(localApp, @"Google\Chrome\User Data")),
                Tuple.Create("Edge", Path.Combine(localApp, @"Microsoft\Edge\User Data")),
                Tuple.Create("Brave", Path.Combine(localApp, @"BraveSoftware\Brave-Browser\User Data")),
                Tuple.Create("Yandex", Path.Combine(localApp, @"Yandex\YandexBrowser\User Data")),
                Tuple.Create("Vivaldi", Path.Combine(localApp, @"Vivaldi\User Data")),
                Tuple.Create("Opera", Path.Combine(appData, @"Opera Software\Opera Stable")),
                Tuple.Create("Opera GX", Path.Combine(appData, @"Opera Software\Opera GX Stable"))
            };

            foreach (var br in chromiumRoots)
            {
                if (!Directory.Exists(br.Item2)) continue;
                string directHist = Path.Combine(br.Item2, "History");
                if (File.Exists(directHist))
                {
                    historyFiles.Add(Tuple.Create(br.Item1, directHist));
                    continue;
                }
                string[] profiles = { "Default", "Profile 1", "Profile 2", "Profile 3" };
                foreach (string prof in profiles)
                {
                    string h = Path.Combine(br.Item2, prof, "History");
                    if (File.Exists(h))
                        historyFiles.Add(Tuple.Create(br.Item1 + " (" + prof + ")", h));
                }
            }

            // Firefox profiles (places.sqlite)
            string ffRoot = Path.Combine(appData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffRoot))
            {
                try
                {
                    foreach (string profDir in Directory.GetDirectories(ffRoot))
                    {
                        string places = Path.Combine(profDir, "places.sqlite");
                        if (File.Exists(places))
                            historyFiles.Add(Tuple.Create("Firefox", places));
                    }
                }
                catch { report.Skipped++; }
            }

            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var urlRx = new Regex(@"https?://[A-Za-z0-9\-._~:/?#\[\]@!$&'()*+,;=%]{4,240}", RegexOptions.Compiled);

            foreach (var item in historyFiles)
            {
                string browserName = item.Item1;
                string dbPath = item.Item2;
                report.BrowsersScanned++;

                try
                {
                    // Read up to 24 MB directly with FileShare.ReadWrite (works even while browser is open)
                    byte[] raw;
                    using (var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        int len = (int)Math.Min(fs.Length, 24L * 1024 * 1024);
                        raw = new byte[len];
                        int totalRead = 0;
                        while (totalRead < len)
                        {
                            int n = fs.Read(raw, totalRead, len - totalRead);
                            if (n <= 0) break;
                            totalRead += n;
                        }
                        if (totalRead < len) Array.Resize(ref raw, totalRead);
                    }

                    // Decode ASCII/UTF-8 text safely for URL extraction
                    string text = Encoding.UTF8.GetString(raw);
                    int browserHitsAdded = 0;
                    foreach (Match m in urlRx.Matches(text))
                    {
                        if (browserHitsAdded >= 25) break;
                        string url = m.Value;
                        if (Signatures.IsWhitelistedAppOrPath(url)) continue;

                        string decoded = url;
                        try { decoded = Uri.UnescapeDataString(url); } catch { }

                        string kw = Signatures.MatchKeyword(decoded, Signatures.BrowserCheatKeywords);
                        if (kw == null) continue;

                        // Normalize key without long query noise
                        string dedup = url.Length > 140 ? url.Substring(0, 140) : url;
                        if (!seenUrls.Add(dedup)) continue;

                        browserHitsAdded++;
                        string displayUrl = decoded.Length > 180 ? decoded.Substring(0, 180) + "..." : decoded;

                        report.BrowserHits.Add(new BrowserHitEntry
                        {
                            Browser = browserName,
                            Keyword = kw,
                            Url = displayUrl
                        });

                        report.Add(Severity.Info, "Браузер (" + browserName + ")",
                            "Совпадение в истории браузера • " + kw,
                            displayUrl);
                    }
                }
                catch { report.Skipped++; }
            }
        }

        private void ScanTamperingAndPrefetch(ScanReport report)
        {
            try
            {
                foreach (var exp in Process.GetProcessesByName("explorer"))
                {
                    if (!report.ExplorerStartTime.HasValue || exp.StartTime > report.ExplorerStartTime.Value)
                        report.ExplorerStartTime = exp.StartTime;
                    TimeSpan up = DateTime.Now - exp.StartTime;
                    report.ProcessLog.Add(string.Format("Explorer.exe PID {0} запущен: {1} (аптайм {2:hh\\:mm\\:ss})",
                        exp.Id, exp.StartTime.ToString("HH:mm:ss"), up));
                    if (up.TotalMinutes < 5.0)
                    {
                        report.Add(Severity.Info, "Анти-SS",
                            "Проводник (explorer.exe) был перезапущен менее 5 минут назад!",
                            "Время запуска: " + exp.StartTime.ToString("HH:mm:ss"));
                    }
                }
            }
            catch { }

            try
            {
                using (var sc = new ServiceController("SysMain"))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        report.Add(Severity.Info, "Анти-SS",
                            "Служба SysMain (Prefetch) отключена (" + sc.Status + ")",
                            "Настройки службы могут быть изменены администратором.");
                    }
                }
            }
            catch { }

            string prefetchDir = @"C:\Windows\Prefetch";
            if (Directory.Exists(prefetchDir))
            {
                try
                {
                    foreach (string pf in Directory.GetFiles(prefetchDir, "*.pf"))
                    {
                        string name = Path.GetFileName(pf);
                        if (Signatures.IsWhitelistedAppOrPath(name)) continue;

                        string kw = Signatures.BinaryMatch(name) ?? Signatures.MatchKeyword(name, Signatures.SuspiciousProcesses)
                            ?? Signatures.MatchCheatFileOrFolderName(name, name);
                        if (kw != null)
                        {
                            DateTime lw = File.GetLastWriteTime(pf);
                            report.DiskHits.Add(new DiskHitEntry
                            {
                                Type = "Prefetch",
                                Name = name,
                                MatchedKeyword = kw,
                                LastModified = lw.ToString("yyyy-MM-dd HH:mm"),
                                Path = pf,
                                Level = Severity.Critical
                            });
                            report.Add(Severity.Critical, "Prefetch",
                                "История запуска • " + name,
                                "Последний запуск: " + lw.ToString("yyyy-MM-dd HH:mm:ss") + " | Сигнатура: '" + kw + "'",
                                pf);
                        }
                    }
                }
                catch { }
            }

            try
            {
                string rb = @"C:\$Recycle.Bin";
                if (Directory.Exists(rb))
                {
                    foreach (string sidDir in Directory.GetDirectories(rb))
                    {
                        try
                        {
                            DateTime lw = Directory.GetLastWriteTime(sidDir);
                            if ((DateTime.Now - lw).TotalMinutes < 10.0)
                            {
                                report.Add(Severity.Info, "Анти-SS",
                                    "Корзина ($Recycle.Bin) изменялась менее 10 минут назад!",
                                    "Время изменения: " + lw.ToString("HH:mm:ss") + ".");
                                break;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        private static Dictionary<int, string> GetProcessCommandLines()
        {
            var dict = new Dictionary<int, string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='javaw.exe' OR Name='java.exe'"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject obj in results)
                    {
                        try
                        {
                            int pid = Convert.ToInt32(obj["ProcessId"]);
                            string cmd = obj["CommandLine"] as string ?? "";
                            dict[pid] = cmd;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return dict;
        }

        private static string ExtractFlagContext(string cmd, string flag)
        {
            int idx = cmd.IndexOf(flag, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return cmd;
            int end = cmd.IndexOf(' ', idx);
            if (end < 0) end = Math.Min(cmd.Length, idx + 180);
            return cmd.Substring(idx, Math.Min(200, end - idx));
        }
    }
}
