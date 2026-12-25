using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace NeurasSS
{
    internal sealed class UsnEntry
    {
        public DateTime Timestamp;
        public string FileName;
        public string Reason;
        public string Drive;
        public bool Highlight;
    }

    internal sealed class ShellBagEntry
    {
        public DateTime LastOpened;
        public string FolderName;
        public string FullPath;
        public bool Highlight;
    }

    internal sealed class SearchHit
    {
        public string Name;
        public string SizeText;
        public DateTime Modified;
        public string FullPath;
        public bool Highlight;
    }

    internal sealed class UsbEntry
    {
        public string DeviceName;
        public string Serial;
        public DateTime LastSeen;
        public bool Recent; // plugged/unplugged within 60 minutes
        public string Source;
    }

    internal sealed class PcaEntry
    {
        public string Source; // PCA / ShimCache
        public string Path;
        public string LastRun;
        public string MatchedKeyword;
        public bool Deleted;
    }

    internal sealed class AntiBypassEntry
    {
        public string Category; // Служба / Журнал / Время
        public string Name;
        public string Status;
        public string Details;
        public bool Suspicious;
        public bool Critical;
    }

    internal sealed class MacroEntry
    {
        public string Vendor;
        public string Name;
        public DateTime LastModified;
        public string Path;
        public bool Recent;
        public bool Running;
    }

    internal sealed class RenamedExeHit
    {
        public string FileName;
        public string OriginalName;
        public string Reason;
        public string FullPath;
        public string Modified;
    }

    internal static class ForensicTools
    {
        // =========================================================================
        // 1. BAM (Background Activity Moderator) — Exact EXE launch timestamps
        // =========================================================================
        public static Dictionary<string, DateTime> ReadBamLaunchTimes()
        {
            var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            string[] bases =
            {
                @"SYSTEM\CurrentControlSet\Services\bam\State\UserSettings",
                @"SYSTEM\CurrentControlSet\Services\bam\UserSettings"
            };

            foreach (string basePath in bases)
            {
                try
                {
                    using (var root = Registry.LocalMachine.OpenSubKey(basePath))
                    {
                        if (root == null) continue;
                        foreach (string sid in root.GetSubKeyNames())
                        {
                            using (var userKey = root.OpenSubKey(sid))
                            {
                                if (userKey == null) continue;
                                foreach (string valName in userKey.GetValueNames())
                                {
                                    if (string.IsNullOrEmpty(valName) || !valName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                        continue;
                                    byte[] raw = userKey.GetValue(valName) as byte[];
                                    if (raw == null || raw.Length < 8) continue;
                                    long fileTime = BitConverter.ToInt64(raw, 0);
                                    if (fileTime <= 0) continue;
                                    try
                                    {
                                        DateTime dt = DateTime.FromFileTime(fileTime);
                                        string norm = NormalizeDevicePath(valName);
                                        DateTime existing;
                                        if (!map.TryGetValue(norm, out existing) || dt > existing)
                                            map[norm] = dt;
                                        // Also index by filename fallback
                                        string fname = Path.GetFileName(norm);
                                        if (!map.TryGetValue(fname, out existing) || dt > existing)
                                            map[fname] = dt;
                                    }
                                    catch { }
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return map;
        }

        private static string NormalizeDevicePath(string p)
        {
            // \Device\HarddiskVolume3\Users\... -> Users\... or C:\Users\...
            if (p.StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase))
            {
                int idx = p.IndexOf('\\', 22);
                if (idx > 0 && idx + 1 < p.Length)
                    return @"C:\" + p.Substring(idx + 1);
            }
            return p;
        }

        // =========================================================================
        // 2. JournalTrace — Native NTFS USN Change Journal reader (deleted/renamed/created files)
        // =========================================================================
        private const uint GENERIC_READ = 0x80000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FSCTL_QUERY_USN_JOURNAL = 0x000900f4;
        private const uint FSCTL_READ_USN_JOURNAL = 0x000900bb;

        private const uint USN_REASON_FILE_CREATE = 0x00000100;
        private const uint USN_REASON_FILE_DELETE = 0x00000200;
        private const uint USN_REASON_RENAME_OLD_NAME = 0x00001000;
        private const uint USN_REASON_RENAME_NEW_NAME = 0x00002000;

        [StructLayout(LayoutKind.Sequential)]
        private struct USN_JOURNAL_DATA_V0
        {
            public ulong UsnJournalID;
            public long FirstUsn;
            public long NextUsn;
            public long LowestValidUsn;
            public long MaxUsn;
            public ulong MaximumSize;
            public ulong AllocationDelta;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct READ_USN_JOURNAL_DATA_V0
        {
            public long StartUsn;
            public uint ReasonMask;
            public uint ReturnOnlyOnClose;
            public ulong Timeout;
            public ulong BytesToWaitFor;
            public ulong UsnJournalID;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition,
            uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(
            IntPtr hDevice, uint dwIoControlCode,
            IntPtr lpInBuffer, int nInBufferSize,
            IntPtr lpOutBuffer, int nOutBufferSize,
            out uint lpBytesReturned, IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static List<UsnEntry> ReadJournalTrace(string driveLetter, string filterExtOrWord, int maxEntries, out string error)
        {
            error = null;
            var results = new List<UsnEntry>();
            string volPath = @"\\.\" + driveLetter.TrimEnd('\\', ':') + ":";

            IntPtr hVol = CreateFileW(volPath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (hVol == Win32Native.INVALID_HANDLE_VALUE || hVol == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                error = err == 5
                    ? "JournalTrace требует запуск NeurasCheck от имени Администратора (ПКМ -> Запуск от имени администратора)."
                    : "Не удалось открыть том " + volPath + " (код ошибки " + err + ").";
                return results;
            }

            IntPtr qBuf = IntPtr.Zero;
            IntPtr inBuf = IntPtr.Zero;
            IntPtr outBuf = IntPtr.Zero;
            try
            {
                int qSize = Marshal.SizeOf(typeof(USN_JOURNAL_DATA_V0));
                qBuf = Marshal.AllocHGlobal(qSize);
                uint bytesRet;
                if (!DeviceIoControl(hVol, FSCTL_QUERY_USN_JOURNAL, IntPtr.Zero, 0, qBuf, qSize, out bytesRet, IntPtr.Zero))
                {
                    error = "USN Journal отключён или недоступен на диске " + driveLetter + " (код " + Marshal.GetLastWin32Error() + ").";
                    return results;
                }

                var jData = (USN_JOURNAL_DATA_V0)Marshal.PtrToStructure(qBuf, typeof(USN_JOURNAL_DATA_V0));

                // Read recent tail of USN journal (~last 16 MB of USN space for instant speed)
                long startUsn = Math.Max(jData.FirstUsn, jData.NextUsn - (24L * 1024 * 1024));
                var readData = new READ_USN_JOURNAL_DATA_V0
                {
                    StartUsn = startUsn,
                    ReasonMask = USN_REASON_FILE_DELETE | USN_REASON_RENAME_OLD_NAME | USN_REASON_RENAME_NEW_NAME | USN_REASON_FILE_CREATE,
                    ReturnOnlyOnClose = 0,
                    Timeout = 0,
                    BytesToWaitFor = 0,
                    UsnJournalID = jData.UsnJournalID
                };

                int inSize = Marshal.SizeOf(typeof(READ_USN_JOURNAL_DATA_V0));
                inBuf = Marshal.AllocHGlobal(inSize);
                int outSize = 64 * 1024;
                outBuf = Marshal.AllocHGlobal(outSize);
                byte[] managed = new byte[outSize];

                string filterLow = (filterExtOrWord ?? "").Trim().ToLowerInvariant();
                string[] interestingExts = { ".exe", ".dll", ".jar", ".zip", ".rar", ".lnk", ".pf", ".bat" };

                int pages = 0;
                while (pages++ < 220 && results.Count < maxEntries)
                {
                    Marshal.StructureToPtr(readData, inBuf, false);
                    if (!DeviceIoControl(hVol, FSCTL_READ_USN_JOURNAL, inBuf, inSize, outBuf, outSize, out bytesRet, IntPtr.Zero))
                        break;
                    if (bytesRet <= 8) break;

                    Marshal.Copy(outBuf, managed, 0, (int)bytesRet);
                    long nextUsn = BitConverter.ToInt64(managed, 0);
                    if (nextUsn <= readData.StartUsn) break;
                    readData.StartUsn = nextUsn;

                    int offset = 8;
                    while (offset + 60 <= bytesRet)
                    {
                        int recLen = BitConverter.ToInt32(managed, offset);
                        if (recLen <= 0 || offset + recLen > bytesRet) break;

                        long tsRaw = BitConverter.ToInt64(managed, offset + 32);
                        uint reason = BitConverter.ToUInt32(managed, offset + 40);
                        ushort nameLen = BitConverter.ToUInt16(managed, offset + 56);
                        ushort nameOff = BitConverter.ToUInt16(managed, offset + 58);

                        if (nameLen > 0 && offset + nameOff + nameLen <= bytesRet)
                        {
                            string fname = Encoding.Unicode.GetString(managed, offset + nameOff, nameLen);
                            string low = fname.ToLowerInvariant();

                            bool extMatch = interestingExts.Any(ex => low.EndsWith(ex));
                            bool filterMatch = string.IsNullOrEmpty(filterLow)
                                ? extMatch
                                : low.Contains(filterLow);

                            if (filterMatch)
                            {
                                DateTime dt = DateTime.MinValue;
                                try { dt = DateTime.FromFileTime(tsRaw); } catch { }

                                string reasonText = FormatUsnReason(reason);
                                bool hl = Signatures.MatchCheatFileOrFolderName(fname, fname) != null
                                    || Signatures.MatchKeyword(fname, Signatures.SuspiciousProcesses) != null;

                                results.Add(new UsnEntry
                                {
                                    Timestamp = dt,
                                    FileName = fname,
                                    Reason = reasonText,
                                    Drive = driveLetter.TrimEnd('\\', ':') + ":",
                                    Highlight = hl
                                });
                            }
                        }
                        offset += recLen;
                    }
                }
            }
            finally
            {
                if (qBuf != IntPtr.Zero) Marshal.FreeHGlobal(qBuf);
                if (inBuf != IntPtr.Zero) Marshal.FreeHGlobal(inBuf);
                if (outBuf != IntPtr.Zero) Marshal.FreeHGlobal(outBuf);
                CloseHandle(hVol);
            }

            results.Sort((a, b) => b.Timestamp.CompareTo(a.Timestamp));
            return results;
        }

        private static string FormatUsnReason(uint reason)
        {
            var parts = new List<string>();
            if ((reason & USN_REASON_FILE_DELETE) != 0) parts.Add("УДАЛЁН");
            if ((reason & USN_REASON_RENAME_OLD_NAME) != 0) parts.Add("ПЕРЕИМЕНОВАН (старое)");
            if ((reason & USN_REASON_RENAME_NEW_NAME) != 0) parts.Add("ПЕРЕИМЕНОВАН (новое)");
            if ((reason & USN_REASON_FILE_CREATE) != 0) parts.Add("СОЗДАН");
            return parts.Count > 0 ? string.Join(" + ", parts) : "ИЗМЕНЁН";
        }

        // =========================================================================
        // 3. ShellBags (BagMRU) — Recently opened folders (even deleted / USB!)
        // =========================================================================
        public static List<ShellBagEntry> ReadShellBags(string filterWord)
        {
            var list = new List<ShellBagEntry>();
            string[] roots =
            {
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\BagMRU",
                @"Software\Microsoft\Windows\Shell\BagMRU"
            };
            string filterLow = (filterWord ?? "").Trim().ToLowerInvariant();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rPath in roots)
            {
                try
                {
                    using (var root = Registry.CurrentUser.OpenSubKey(rPath))
                    {
                        if (root != null)
                            WalkBagMru(root, "", 0, filterLow, seen, list);
                    }
                }
                catch { }
            }

            list.Sort((a, b) =>
            {
                int hl = b.Highlight.CompareTo(a.Highlight);
                if (hl != 0) return hl;
                return b.LastOpened.CompareTo(a.LastOpened);
            });
            return list;
        }

        private static void WalkBagMru(RegistryKey key, string parentPath, int depth, string filterLow, HashSet<string> seen, List<ShellBagEntry> outList)
        {
            if (depth > 8 || outList.Count > 600) return;

            foreach (string subName in key.GetSubKeyNames())
            {
                byte[] itemId = key.GetValue(subName) as byte[];
                string folderName = DecodeShellItemName(itemId);
                string curPath = string.IsNullOrEmpty(parentPath)
                    ? folderName
                    : (string.IsNullOrEmpty(folderName) ? parentPath : parentPath + "\\" + folderName);

                if (!string.IsNullOrEmpty(folderName))
                {
                    bool match = string.IsNullOrEmpty(filterLow)
                        || curPath.ToLowerInvariant().Contains(filterLow);

                    if (match && seen.Add(curPath))
                    {
                        bool hl = Signatures.MatchCheatFileOrFolderName(folderName, curPath) != null
                            || Signatures.MatchKeyword(curPath, Signatures.CheatKeywords) != null;

                        DateTime dt = ExtractDosTimestamp(itemId);
                        outList.Add(new ShellBagEntry
                        {
                            LastOpened = dt,
                            FolderName = folderName,
                            FullPath = curPath,
                            Highlight = hl
                        });
                    }
                }

                try
                {
                    using (var subKey = key.OpenSubKey(subName))
                    {
                        if (subKey != null)
                            WalkBagMru(subKey, curPath, depth + 1, filterLow, seen, outList);
                    }
                }
                catch { }
            }
        }

        private static string DecodeShellItemName(byte[] data)
        {
            if (data == null || data.Length < 6) return "";

            // Drive root item (type 0x2F = volume, ASCII like "C:\")
            if (data.Length >= 5 && data[2] == 0x2F)
            {
                int end = Array.IndexOf(data, (byte)0, 3);
                if (end > 3)
                    return Encoding.ASCII.GetString(data, 3, end - 3).TrimEnd('\\');
            }

            // Look for BEEF0004 Windows extension block (contains clean UTF-16LE long folder name!)
            for (int i = 0; i <= data.Length - 4; i++)
            {
                if (data[i] == 0x04 && data[i + 1] == 0x00 && data[i + 2] == 0xEF && data[i + 3] == 0xBE)
                {
                    // Search forward for UTF-16LE readable string inside BEEF0004 block
                    int start = i + 42;
                    if (start < data.Length - 4)
                    {
                        string uni = ReadNullTerminatedUnicode(data, start);
                        if (IsReasonableName(uni)) return uni;
                    }
                    // Fallback scan inside block
                    for (int off = i + 16; off < Math.Min(data.Length - 6, i + 48); off += 2)
                    {
                        string uni = ReadNullTerminatedUnicode(data, off);
                        if (IsReasonableName(uni) && uni.Length >= 2) return uni;
                    }
                }
            }

            // Fallback: classic file/folder SHITEMID (type 0x31/0x35/0x32, short ASCII name at offset 14)
            if (data.Length > 16 && (data[2] == 0x31 || data[2] == 0x35 || data[2] == 0x32 || data[2] == 0x36))
            {
                int end = Array.IndexOf(data, (byte)0, 14);
                if (end > 14 && end <= data.Length)
                {
                    string asc = Encoding.Default.GetString(data, 14, end - 14);
                    if (IsReasonableName(asc)) return asc;
                }
            }

            return "";
        }

        private static string ReadNullTerminatedUnicode(byte[] data, int start)
        {
            int end = start;
            while (end + 1 < data.Length)
            {
                if (data[end] == 0 && data[end + 1] == 0) break;
                end += 2;
            }
            if (end <= start) return "";
            return Encoding.Unicode.GetString(data, start, end - start);
        }

        private static bool IsReasonableName(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 120) return false;
            int printable = 0;
            foreach (char c in s)
            {
                if (c < 0x20 || c == 0xFFFD) return false;
                if (char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.' || c == ':' || c == '\\')
                    printable++;
            }
            return printable >= Math.Max(1, s.Length - 2);
        }

        private static DateTime ExtractDosTimestamp(byte[] data)
        {
            if (data == null || data.Length < 12) return DateTime.MinValue;
            try
            {
                // Standard DOS date/time at offset 8..11 in 0x31/0x35 SHITEMID
                if (data[2] == 0x31 || data[2] == 0x35 || data[2] == 0x32)
                {
                    ushort dosDate = BitConverter.ToUInt16(data, 8);
                    ushort dosTime = BitConverter.ToUInt16(data, 10);
                    int year = ((dosDate >> 9) & 0x7F) + 1980;
                    int month = (dosDate >> 5) & 0x0F;
                    int day = dosDate & 0x1F;
                    int hour = (dosTime >> 11) & 0x1F;
                    int min = (dosTime >> 5) & 0x3F;
                    int sec = (dosTime & 0x1F) * 2;
                    if (year >= 2000 && year <= 2035 && month >= 1 && month <= 12 && day >= 1 && day <= 31
                        && hour <= 23 && min <= 59 && sec <= 59)
                    {
                        return new DateTime(year, month, day, hour, min, sec);
                    }
                }
            }
            catch { }
            return DateTime.MinValue;
        }

        // =========================================================================
        // 4. Everything-style Fast File Search across User & Root Drives
        // =========================================================================
        public static List<SearchHit> FastFileSearch(string query, int maxResults)
        {
            var hits = new List<SearchHit>();
            if (string.IsNullOrWhiteSpace(query)) return hits;

            string q = query.Trim().ToLowerInvariant();
            bool extMode = q.StartsWith("*.") && q.Length > 2;
            string extFilter = extMode ? q.Substring(1) : null;

            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var roots = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(userProf, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Path.GetTempPath()
            };

            string[] skipSystem = { "windows", "program files", "program files (x86)", "programdata", "users", "$recycle.bin", "system volume information" };
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    foreach (string sub in Directory.GetDirectories(d.RootDirectory.FullName))
                    {
                        string dn = Path.GetFileName(sub).ToLowerInvariant();
                        if (!skipSystem.Contains(dn)) roots.Add(sub);
                    }
                }
            }
            catch { }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (hits.Count >= maxResults) break;
                SearchWalk(r, 4, q, extMode, extFilter, maxResults, seen, hits);
            }

            hits.Sort((a, b) => b.Modified.CompareTo(a.Modified));
            return hits;
        }

        private static void SearchWalk(string dir, int depth, string q, bool extMode, string extFilter, int maxResults, HashSet<string> seen, List<SearchHit> hits)
        {
            if (depth < 0 || hits.Count >= maxResults || !Directory.Exists(dir)) return;
            string low = dir.ToLowerInvariant();
            if (low.Contains(@"\node_modules\") || low.Contains(@"\.git\") || low.Contains(@"\cache\")
                || low.Contains(@"\code cache\") || low.Contains(@"\microsoft\edge\") || low.Contains(@"\google\chrome\"))
                return;

            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (hits.Count >= maxResults) return;
                    string fn = Path.GetFileName(f);
                    string lowFn = fn.ToLowerInvariant();
                    bool ok = extMode ? lowFn.EndsWith(extFilter) : lowFn.Contains(q);
                    if (!ok || !seen.Add(f)) continue;

                    long sz = 0;
                    DateTime mod = DateTime.MinValue;
                    try
                    {
                        var fi = new FileInfo(f);
                        sz = fi.Length;
                        mod = fi.LastWriteTime;
                    }
                    catch { }

                    bool hl = Signatures.MatchCheatFileOrFolderName(fn, f) != null
                        || Signatures.MatchKeyword(fn, Signatures.SuspiciousProcesses) != null;

                    hits.Add(new SearchHit
                    {
                        Name = fn,
                        SizeText = FormatSize(sz),
                        Modified = mod,
                        FullPath = f,
                        Highlight = hl
                    });
                }
            }
            catch { }

            if (depth == 0) return;
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    if (hits.Count >= maxResults) return;
                    SearchWalk(sub, depth - 1, q, extMode, extFilter, maxResults, seen, hits);
                }
            }
            catch { }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024 * 1024) return string.Format("{0:0.0} МБ", bytes / (1024.0 * 1024.0));
            if (bytes >= 1024) return string.Format("{0:0} КБ", bytes / 1024.0);
            return bytes + " Б";
        }

        // =========================================================================
        // 5. SHA-256 Hash Helper (for VirusTotal lookup & copy in context menu)
        // =========================================================================
        public static string ComputeSha256(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] hash = sha.ComputeHash(fs);
                    var sb = new StringBuilder(64);
                    foreach (byte b in hash) sb.Append(b.ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return null; }
        }

        // =========================================================================
        // 6. USB / Flash Drive History (USBSTOR Registry + Registry LastWriteTime)
        // =========================================================================
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegQueryInfoKeyW(
            Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey,
            IntPtr lpClass, IntPtr lpcchClass, IntPtr lpReserved,
            IntPtr lpcSubKeys, IntPtr lpcbMaxSubKeyLen, IntPtr lpcbMaxClassLen,
            IntPtr lpcValues, IntPtr lpcbMaxValueNameLen, IntPtr lpcbMaxValueLen,
            IntPtr lpcbSecurityDescriptor, out long lpftLastWriteTime);

        public static List<UsbEntry> ReadUsbHistory()
        {
            var list = new List<UsbEntry>();
            try
            {
                using (var usbstor = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USBSTOR"))
                {
                    if (usbstor != null)
                    {
                        foreach (string devClass in usbstor.GetSubKeyNames())
                        {
                            using (var classKey = usbstor.OpenSubKey(devClass))
                            {
                                if (classKey == null) continue;
                                foreach (string serial in classKey.GetSubKeyNames())
                                {
                                    using (var serKey = classKey.OpenSubKey(serial))
                                    {
                                        if (serKey == null) continue;
                                        string friendly = serKey.GetValue("FriendlyName") as string;
                                        if (string.IsNullOrEmpty(friendly))
                                            friendly = devClass.Replace("Disk&Ven_", "").Replace("&Prod_", " ").Replace("&Rev_", " rev ");

                                        DateTime lastWrite = DateTime.MinValue;
                                        try
                                        {
                                            long ft;
                                            if (RegQueryInfoKeyW(serKey.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                                                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                                                IntPtr.Zero, IntPtr.Zero, out ft) == 0 && ft > 0)
                                            {
                                                lastWrite = DateTime.FromFileTime(ft);
                                            }
                                        }
                                        catch { }

                                        bool recent = lastWrite != DateTime.MinValue && (DateTime.Now - lastWrite).TotalMinutes <= 60.0;
                                        list.Add(new UsbEntry
                                        {
                                            DeviceName = friendly,
                                            Serial = serial,
                                            LastSeen = lastWrite,
                                            Recent = recent,
                                            Source = "USBSTOR"
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // Also check Windows DriverFrameworks / Kernel-PnP recent USB mount/unmount events (last 2h)
            try
            {
                string query = "*[System[(EventID=2003 or EventID=2100 or EventID=2102) and TimeCreated[timediff(@SystemTime) <= 7200000]]]";
                var elq = new EventLogQuery("Microsoft-Windows-DriverFrameworks-UserMode/Operational", PathType.LogName, query);
                using (var reader = new EventLogReader(elq))
                {
                    EventRecord rec;
                    int cap = 0;
                    while ((rec = reader.ReadEvent()) != null && cap++ < 20)
                    {
                        using (rec)
                        {
                            string desc = "";
                            try { desc = rec.FormatDescription() ?? ""; } catch { }
                            if (desc.IndexOf("USBSTOR", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            DateTime ts = rec.TimeCreated.HasValue ? rec.TimeCreated.Value : DateTime.Now;
                            list.Add(new UsbEntry
                            {
                                DeviceName = rec.Id == 2102 ? "Флешка отключена (USB)" : "Флешка подключена (USB)",
                                Serial = desc.Length > 90 ? desc.Substring(0, 90).Replace("\r", " ").Replace("\n", " ") : desc,
                                LastSeen = ts,
                                Recent = (DateTime.Now - ts).TotalMinutes <= 60.0,
                                Source = "EventLog #" + rec.Id
                            });
                        }
                    }
                }
            }
            catch { }

            list.Sort((a, b) => b.LastSeen.CompareTo(a.LastSeen));
            return list;
        }

        // =========================================================================
        // 7. Windows 10/11 PCA (PcaAppLaunchDic.txt) & ShimCache (AppCompatCache)
        // =========================================================================
        public static List<PcaEntry> ScanPcaAndShimCache()
        {
            var hits = new List<PcaEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 7a. PcaAppLaunchDic.txt & PcaGeneralDb0.txt (exact launch path + timestamp, even from USB!)
            string[] pcaFiles =
            {
                @"C:\Windows\appcompat\pca\PcaAppLaunchDic.txt",
                @"C:\Windows\appcompat\pca\PcaGeneralDb0.txt",
                @"C:\Windows\appcompat\pca\PcaGeneralDb1.txt"
            };
            foreach (string pf in pcaFiles)
            {
                if (!File.Exists(pf)) continue;
                try
                {
                    using (var fs = new FileStream(pf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            if (string.IsNullOrWhiteSpace(line)) continue;
                            string[] parts = line.Split('|');
                            string exePath = parts[0].Trim();
                            if (exePath.Length < 4 || !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                // PcaGeneralDb format: timestamp|type|exePath|...
                                if (parts.Length >= 3 && parts[2].Trim().EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                                    exePath = parts[2].Trim();
                                else
                                    continue;
                            }

                            string fname = Path.GetFileName(exePath);
                            string kw = Signatures.MatchCheatFileOrFolderName(fname, exePath)
                                ?? Signatures.MatchKeyword(exePath, Signatures.SuspiciousProcesses);
                            if (kw == null) continue;
                            if (!seen.Add("PCA|" + exePath)) continue;

                            string ts = parts.Length >= 2 ? parts[1].Trim() : "";
                            if (ts.Length > 22) ts = ts.Substring(0, 19);
                            bool deleted = !File.Exists(exePath);

                            hits.Add(new PcaEntry
                            {
                                Source = "PCA (Win11)",
                                Path = exePath,
                                LastRun = string.IsNullOrEmpty(ts) ? (deleted ? "УДАЛЁН!" : "Запускался") : ("Запуск: " + ts + (deleted ? " (УДАЛЁН!)" : "")),
                                MatchedKeyword = kw,
                                Deleted = deleted
                            });
                        }
                    }
                }
                catch { }
            }

            // 7b. ShimCache (HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\AppCompatCache)
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\AppCompatCache"))
                {
                    byte[] raw = key != null ? key.GetValue("AppCompatCache") as byte[] : null;
                    if (raw != null && raw.Length > 64)
                    {
                        // Extract UTF-16LE paths ending in .exe from the binary ShimCache blob
                        string decoded = Encoding.Unicode.GetString(raw);
                        int idx = 0;
                        while ((idx = decoded.IndexOf(":\\", idx, StringComparison.Ordinal)) > 0)
                        {
                            int start = idx - 1;
                            if (start >= 0 && char.IsLetter(decoded[start]))
                            {
                                int end = start;
                                while (end < decoded.Length && end - start < 260)
                                {
                                    char c = decoded[end];
                                    if (c < 0x20 || c > 0x04FF || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|')
                                        break;
                                    end++;
                                }
                                string candidate = decoded.Substring(start, end - start);
                                int exeIdx = candidate.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                                if (exeIdx > 0)
                                {
                                    string exePath = candidate.Substring(0, exeIdx + 4);
                                    string fname = Path.GetFileName(exePath);
                                    string kw = Signatures.MatchCheatFileOrFolderName(fname, exePath)
                                        ?? Signatures.MatchKeyword(exePath, Signatures.SuspiciousProcesses);
                                    if (kw != null && seen.Add("SHIM|" + exePath))
                                    {
                                        bool deleted = !File.Exists(exePath);
                                        hits.Add(new PcaEntry
                                        {
                                            Source = "ShimCache",
                                            Path = exePath,
                                            LastRun = deleted ? "ShimCache (УДАЛЁН!)" : "ShimCache",
                                            MatchedKeyword = kw,
                                            Deleted = deleted
                                        });
                                    }
                                }
                                idx = end + 1;
                            }
                            else
                            {
                                idx += 2;
                            }
                        }
                    }
                }
            }
            catch { }

            return hits;
        }

        // =========================================================================
        // 8. Anti-Bypass: Critical Services + EventLog Clear / USN Delete / Clock Tamper
        // =========================================================================
        public static List<AntiBypassEntry> CheckAntiBypassAndServices()
        {
            var results = new List<AntiBypassEntry>();

            // 8a. Critical Windows forensic services
            Tuple<string, string>[] services =
            {
                Tuple.Create("SysMain", "Prefetch / Superfetch"),
                Tuple.Create("DPS", "Diagnostic Policy Service"),
                Tuple.Create("EventLog", "Журнал событий Windows"),
                Tuple.Create("PcaSvc", "Program Compatibility Assistant"),
                Tuple.Create("DiagTrack", "Телеметрия запусков"),
                Tuple.Create("bam", "Background Activity Moderator")
            };

            foreach (var svc in services)
            {
                try
                {
                    using (var sc = new ServiceController(svc.Item1))
                    {
                        bool running = sc.Status == ServiceControllerStatus.Running;
                        bool isCore = svc.Item1 == "EventLog" || svc.Item1 == "DPS" || svc.Item1 == "PcaSvc" || svc.Item1 == "bam";
                        results.Add(new AntiBypassEntry
                        {
                            Category = "Служба",
                            Name = svc.Item1 + " (" + svc.Item2 + ")",
                            Status = running ? "РАБОТАЕТ" : sc.Status.ToString().ToUpperInvariant(),
                            Details = running ? "Норма" : "Служба остановлена — игрок мог отключить её для обхода SS!",
                            Suspicious = !running && !isCore,
                            Critical = !running && isCore
                        });
                    }
                }
                catch
                {
                    // 'bam' is a kernel driver — check registry Start value (1 = System, 4 = Disabled)
                    if (svc.Item1 == "bam")
                    {
                        try
                        {
                            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\bam"))
                            {
                                int startVal = k != null && k.GetValue("Start") is int ? (int)k.GetValue("Start") : -1;
                                bool disabled = startVal == 4;
                                results.Add(new AntiBypassEntry
                                {
                                    Category = "Драйвер",
                                    Name = "bam (Background Activity Moderator)",
                                    Status = disabled ? "ОТКЛЮЧЁН!" : "АКТИВЕН",
                                    Details = disabled ? "Драйвер BAM отключён в реестре (обход истории запусков!)" : "Норма (Start=" + startVal + ")",
                                    Suspicious = false,
                                    Critical = disabled
                                });
                            }
                        }
                        catch { }
                    }
                }
            }

            // 8b. EventLog Tampering (Log Cleared: Security 1102 / System 104, USN Deleted: 3079, Clock Changed: 4616)
            CheckRecentEvent("Security", "*[System[(EventID=1102) and TimeCreated[timediff(@SystemTime) <= 86400000]]]",
                "Очистка журнала", "Security Event #1102", "Журнал безопасности Windows был очищен за последние 24ч!", true, results);
            CheckRecentEvent("System", "*[System[(EventID=104) and TimeCreated[timediff(@SystemTime) <= 86400000]]]",
                "Очистка журнала", "System Event #104", "Системный журнал событий был очищен за последние 24ч!", true, results);
            CheckRecentEvent("Application", "*[System[(EventID=3079) and TimeCreated[timediff(@SystemTime) <= 86400000]]]",
                "Очистка USN", "USN Journal Event #3079", "USN Journal (JournalTrace) был принудительно удалён!", true, results);
            CheckRecentEvent("Security", "*[System[(EventID=4616) and TimeCreated[timediff(@SystemTime) <= 86400000]]]",
                "Смена времени", "Clock Event #4616", "Системное время ПК изменялось вручную за последние 24ч!", false, results);

            return results;
        }

        private static void CheckRecentEvent(string logName, string xpath, string cat, string name, string msg, bool critical, List<AntiBypassEntry> outList)
        {
            try
            {
                var q = new EventLogQuery(logName, PathType.LogName, xpath) { ReverseDirection = true };
                using (var reader = new EventLogReader(q))
                {
                    using (var rec = reader.ReadEvent())
                    {
                        if (rec != null)
                        {
                            string when = rec.TimeCreated.HasValue ? rec.TimeCreated.Value.ToString("yyyy-MM-dd HH:mm:ss") : "недавно";
                            outList.Add(new AntiBypassEntry
                            {
                                Category = cat,
                                Name = name,
                                Status = critical ? "ОБНАРУЖЕНО!" : "ПОДОЗРИТЕЛЬНО",
                                Details = msg + " (" + when + ")",
                                Suspicious = !critical,
                                Critical = critical
                            });
                        }
                    }
                }
            }
            catch { }
        }

        // =========================================================================
        // 9. Mouse Software & Macro Detection (Logitech, Bloody, Razer, AHK, Keyran)
        // =========================================================================
        public static List<MacroEntry> ScanMacrosAndMouseSoftware()
        {
            var list = new List<MacroEntry>();
            var runningNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var p in Process.GetProcesses())
                    runningNames.Add(p.ProcessName);
            }
            catch { }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            // 9a. Known gaming mouse / macro software configs
            Tuple<string, string, string>[] knownConfigs =
            {
                Tuple.Create("Logitech G HUB", "lghub_agent", Path.Combine(localApp, @"LGHUB\settings.db")),
                Tuple.Create("Razer Synapse", "Razer Synapse 3", Path.Combine(progData, @"Razer\Razer Central")),
                Tuple.Create("Bloody / Oscar", "Bloody7", @"C:\Program Files (x86)\Bloody7\Bloody7\Data\Mouse\English\ScriptsMacros"),
                Tuple.Create("Bloody / Oscar", "Bloody6", @"C:\Program Files (x86)\Bloody6\Bloody6\Data\Mouse\English\ScriptsMacros"),
                Tuple.Create("Glorious Core", "Glorious Core", Path.Combine(appData, @"Glorious Core")),
                Tuple.Create("SteelSeries GG", "SteelSeriesGG", Path.Combine(progData, @"SteelSeries\GG\db\database.db")),
                Tuple.Create("Keyran", "Keyran", Path.Combine(appData, "Keyran")),
                Tuple.Create("BotMek", "BotMek", Path.Combine(appData, "BotMek"))
            };

            foreach (var cfg in knownConfigs)
            {
                bool running = runningNames.Contains(cfg.Item2);
                bool exists = File.Exists(cfg.Item3) || Directory.Exists(cfg.Item3);
                if (!running && !exists) continue;

                DateTime mod = DateTime.MinValue;
                try
                {
                    if (File.Exists(cfg.Item3)) mod = File.GetLastWriteTime(cfg.Item3);
                    else if (Directory.Exists(cfg.Item3)) mod = Directory.GetLastWriteTime(cfg.Item3);
                }
                catch { }

                bool recent = mod != DateTime.MinValue && (DateTime.Now - mod).TotalMinutes <= 60.0;
                list.Add(new MacroEntry
                {
                    Vendor = cfg.Item1,
                    Name = running ? (cfg.Item1 + " (ЗАПУЩЕН)") : cfg.Item1,
                    LastModified = mod,
                    Path = exists ? cfg.Item3 : "(процесс " + cfg.Item2 + ")",
                    Recent = recent,
                    Running = running
                });
            }

            // 9b. Macro script files (*.ahk, *.amc, *.mgn, *.krn, *.bmk) in user folders
            string[] macroExts = { ".ahk", ".amc", ".mgn", ".krn", ".bmk" };
            string[] scanDirs =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(userProf, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };
            foreach (string d in scanDirs)
            {
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(d, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        string ext = Path.GetExtension(f).ToLowerInvariant();
                        if (!macroExts.Contains(ext)) continue;
                        DateTime mod = File.GetLastWriteTime(f);
                        list.Add(new MacroEntry
                        {
                            Vendor = ext == ".ahk" ? "AutoHotkey" : (ext == ".krn" ? "Keyran" : "Макрос (" + ext + ")"),
                            Name = Path.GetFileName(f),
                            LastModified = mod,
                            Path = f,
                            Recent = (DateTime.Now - mod).TotalMinutes <= 120.0,
                            Running = runningNames.Contains("AutoHotkey") || runningNames.Contains("AutoHotkey64")
                        });
                    }
                }
                catch { }
            }

            return list;
        }

        // =========================================================================
        // 10. Renamed / Spoofed / Packed Unsigned EXE Inspector
        //     Catches renamed & VMProtect/UPX/custom-packed cheat loaders (e.g. Cortex Legit as Claude.exe)!
        // =========================================================================
        public static List<RenamedExeHit> InspectRenamedUnsignedExes()
        {
            var hits = new List<RenamedExeHit>();
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] dirs =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(userProf, "Downloads"),
                Path.GetTempPath()
            };
            string[] spoofedSystemNames =
            {
                "svchost.exe", "explorer.exe", "csrss.exe", "lsass.exe", "winlogon.exe",
                "conhost.exe", "taskhostw.exe", "dwm.exe", "runtimebroker.exe"
            };
            // Famous apps that are ALWAYS digitally signed by their vendor — an unsigned binary with empty metadata
            // using one of these names in Downloads/Desktop/Temp is a classic cheat loader disguise!
            string[] spoofedBrandNames =
            {
                "claude.exe", "discord.exe", "discordsetup.exe", "spotify.exe", "chrome.exe",
                "telegram.exe", "steam.exe", "obs64.exe", "anydesk.exe", "javaw.exe",
                "java.exe", "nvidia.exe", "geforce.exe", "zoom.exe", "vscode.exe",
                "opera.exe", "yandex.exe", "firefox.exe", "edge.exe"
            };
            string[] packerSectionNames = { ".vmp", "vmp0", "vmp1", ".themida", "themida", "upx0", "upx1", ".enigma", ".mpress", ".aspack", ".petite", ".nsp0" };

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int checkedCount = 0;

            foreach (string d in dirs)
            {
                if (!Directory.Exists(d) || checkedCount >= 80) continue;
                try
                {
                    foreach (string f in Directory.GetFiles(d, "*.exe", SearchOption.TopDirectoryOnly))
                    {
                        if (checkedCount >= 80 || !seen.Add(f)) continue;
                        string fn = Path.GetFileName(f);
                        string lowFn = fn.ToLowerInvariant();
                        if (Signatures.IsWhitelistedAppOrPath(fn) || Signatures.IsWhitelistedAppOrPath(f)) continue;
                        if (Signatures.MatchCheatFileOrFolderName(fn, f) != null) continue;

                        long len = 0;
                        DateTime mod = DateTime.MinValue;
                        DateTime modUtc = DateTime.MinValue;
                        try { var fi = new FileInfo(f); len = fi.Length; mod = fi.LastWriteTime; modUtc = fi.LastWriteTimeUtc; } catch { continue; }
                        if (len < 10 * 1024 || len > 80 * 1024 * 1024) continue;

                        checkedCount++;
                        if (Win32Native.IsFileSigned(f)) continue; // Valid Authenticode signature -> skip

                        string origName = "";
                        string prodName = "";
                        string compName = "";
                        try
                        {
                            var fvi = FileVersionInfo.GetVersionInfo(f);
                            origName = (fvi.OriginalFilename ?? "").Trim();
                            prodName = (fvi.ProductName ?? "").Trim();
                            compName = (fvi.CompanyName ?? "").Trim();
                        }
                        catch { }
                        bool emptyMeta = string.IsNullOrEmpty(origName) && string.IsNullOrEmpty(prodName) && string.IsNullOrEmpty(compName);

                        // Check 1: Unsigned EXE impersonating Windows system process
                        if (spoofedSystemNames.Contains(lowFn))
                        {
                            hits.Add(new RenamedExeHit
                            {
                                FileName = fn,
                                OriginalName = origName,
                                Reason = "Неподписанный EXE маскируется под системный процесс Windows!",
                                FullPath = f,
                                Modified = mod.ToString("yyyy-MM-dd HH:mm")
                            });
                            continue;
                        }

                        // Check 2: OriginalFilename or ProductName reveals a renamed cheat loader
                        string kwMeta = Signatures.MatchCheatFileOrFolderName(origName, origName)
                            ?? Signatures.MatchKeyword(prodName, Signatures.CheatKeywords);
                        if (kwMeta != null)
                        {
                            hits.Add(new RenamedExeHit
                            {
                                FileName = fn,
                                OriginalName = !string.IsNullOrEmpty(origName) ? origName : prodName,
                                Reason = "Переименованный чит-лоадер! PE-метаданные содержат '" + kwMeta + "'",
                                FullPath = f,
                                Modified = mod.ToString("yyyy-MM-dd HH:mm")
                            });
                            continue;
                        }

                        // Check 3: PE Header / Packer / Protector / Stub Heuristic Analysis
                        // Catches VMProtect / Themida / UPX / custom encrypted cheat loaders (e.g. Cortex Legit)
                        var peReasons = AnalyzeSuspiciousPeStructure(f, len, modUtc, emptyMeta, spoofedBrandNames.Contains(lowFn), packerSectionNames);
                        if (peReasons.Count > 0)
                        {
                            hits.Add(new RenamedExeHit
                            {
                                FileName = fn,
                                OriginalName = emptyMeta ? "НЕТ МЕТАДАННЫХ / УПАКОВАН" : origName,
                                Reason = "Скрытый/упакованный лоадер (PE-эвристика): " + string.Join("; ", peReasons),
                                FullPath = f,
                                Modified = mod.ToString("yyyy-MM-dd HH:mm")
                            });
                            continue;
                        }

                        // Check 4: Scan first 2 MB of unsigned EXE binary for strong cheat strings
                        try
                        {
                            int toRead = (int)Math.Min(len, 2 * 1024 * 1024);
                            byte[] raw = new byte[toRead];
                            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            {
                                int n = fs.Read(raw, 0, toRead);
                                if (n > 0)
                                {
                                    string ascii = Encoding.ASCII.GetString(raw, 0, n).ToLowerInvariant();
                                    foreach (string pat in Signatures.MemoryCheatStrings)
                                    {
                                        if (ascii.Contains(pat))
                                        {
                                            hits.Add(new RenamedExeHit
                                            {
                                                FileName = fn,
                                                OriginalName = origName,
                                                Reason = "Переименованный чит! В теле неподписанного EXE найдена строка '" + pat + "'",
                                                FullPath = f,
                                                Modified = mod.ToString("yyyy-MM-dd HH:mm")
                                            });
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return hits;
        }

        private static List<string> AnalyzeSuspiciousPeStructure(
            string path, long fileLen, DateTime fileModUtc, bool emptyMeta, bool spoofedBrand, string[] packerSectionNames)
        {
            var flags = new List<string>();
            int score = 0;

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var br = new BinaryReader(fs))
                {
                    if (fileLen < 512) return flags;
                    if (br.ReadUInt16() != 0x5A4D) return flags; // Not MZ
                    fs.Position = 0x3C;
                    int peOff = br.ReadInt32();
                    if (peOff < 0x40 || peOff + 256 > fileLen) return flags;

                    fs.Position = peOff;
                    if (br.ReadUInt32() != 0x00004550) return flags; // Not PE\0\0

                    ushort machine = br.ReadUInt16();
                    ushort numSec = br.ReadUInt16();
                    uint tsUnix = br.ReadUInt32();
                    fs.Position = peOff + 20;
                    ushort optSize = br.ReadUInt16();
                    long secStart = peOff + 24 + optSize;
                    if (numSec == 0 || numSec > 64 || secStart + numSec * 40 > fileLen) return flags;

                    bool hasRwxCode = false;
                    string packerSec = null;
                    long maxRawEnd = 0;

                    fs.Position = secStart;
                    for (int i = 0; i < numSec; i++)
                    {
                        byte[] nb = br.ReadBytes(8);
                        string sName = Encoding.ASCII.GetString(nb).Trim('\0');
                        string sLow = sName.ToLowerInvariant();
                        uint vSize = br.ReadUInt32();
                        uint vAddr = br.ReadUInt32();
                        uint rawSize = br.ReadUInt32();
                        uint rawPtr = br.ReadUInt32();
                        fs.Position += 12;
                        uint chars = br.ReadUInt32();

                        long end = (long)rawPtr + (long)rawSize;
                        if (end > maxRawEnd) maxRawEnd = end;

                        // IMAGE_SCN_MEM_WRITE (0x80000000) | IMAGE_SCN_MEM_EXECUTE (0x20000000)
                        if ((chars & 0xA0000000u) == 0xA0000000u)
                            hasRwxCode = true;

                        foreach (string pk in packerSectionNames)
                        {
                            if (sLow.Contains(pk)) { packerSec = sName; break; }
                        }
                    }

                    long overlayBytes = Math.Max(0, fileLen - maxRawEnd);

                    if (packerSec != null)
                    {
                        score += 3;
                        flags.Add("секция протектора '" + packerSec + "'");
                    }
                    if (hasRwxCode)
                    {
                        score += 2;
                        flags.Add("RWX-секция кода (упакован/криптован)");
                    }
                    if (spoofedBrand && emptyMeta)
                    {
                        score += 3;
                        flags.Add("маскировка под известный бренд без подписи и метаданных");
                    }
                    if (numSec <= 3 && emptyMeta && fileLen >= 512 * 1024)
                    {
                        score += 2;
                        flags.Add("аномально мало PE-секций (" + numSec + ") и пустые метаданные");
                    }
                    if (overlayBytes >= 2L * 1024 * 1024 && emptyMeta)
                    {
                        score += 2;
                        flags.Add(string.Format("скрытый PE-оверлей ({0:0.0} МБ)", overlayBytes / (1024.0 * 1024.0)));
                    }

                    // Per-user server-built stub: PE compile timestamp matches download/write time within 20 min!
                    if (tsUnix > 1577836800 && emptyMeta)
                    {
                        DateTime compileUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(tsUnix);
                        if (Math.Abs((fileModUtc - compileUtc).TotalMinutes) <= 20.0)
                        {
                            score += 2;
                            flags.Add("персональный билд на лету (время компиляции = времени скачивания)");
                        }
                    }
                }
            }
            catch { }

            // Require score >= 3 (e.g. RWX + emptyMeta/few sections, or brand spoof + no sig, or protector section)
            // so normal unsigned installers (Cristalix, Dota Mod Manager, etc.) produce ZERO false positives!
            if (score < 3) flags.Clear();
            return flags;
        }
    }
}
