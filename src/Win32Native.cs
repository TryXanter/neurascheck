using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace NeurasSS
{
    internal static class Win32Native
    {
        public const uint TH32CS_SNAPMODULE = 0x00000008;
        public const uint TH32CS_SNAPMODULE32 = 0x00000010;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_VM_READ = 0x0010;

        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_PRIVATE = 0x20000;
        public const uint PAGE_READWRITE = 0x04;
        public const uint PAGE_EXECUTE = 0x10;
        public const uint PAGE_EXECUTE_READ = 0x20;
        public const uint PAGE_EXECUTE_READWRITE = 0x40;
        public const uint PAGE_EXECUTE_WRITECOPY = 0x80;
        public const uint PAGE_GUARD = 0x100;

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MODULEENTRY32W
        {
            public uint dwSize;
            public uint th32ModuleID;
            public uint th32ProcessID;
            public uint GlblcntUsage;
            public uint ProccntUsage;
            public IntPtr modBaseAddr;
            public uint modBaseSize;
            public IntPtr hModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szModule;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExePath;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool Module32FirstW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool Module32NextW(IntPtr hSnapshot, ref MODULEENTRY32W lpme);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern UIntPtr VirtualQueryEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            out MEMORY_BASIC_INFORMATION lpBuffer,
            UIntPtr dwLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            byte[] lpBuffer,
            int dwSize,
            out IntPtr lpNumberOfBytesRead);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        public static bool BeginHighResTimer()
        {
            try { return timeBeginPeriod(1) == 0; }
            catch { return false; }
        }

        public static void EndHighResTimer()
        {
            try { timeEndPeriod(1); }
            catch { }
        }

        private const int LVM_GETHEADER = 0x101F;

        public static void ApplyWindowTheme(IntPtr formHandle, System.Drawing.Color captionColor, bool dark)
        {
            try
            {
                int darkMode = dark ? 1 : 0;
                DwmSetWindowAttribute(formHandle, 20, ref darkMode, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 2004+ / Win11)
                DwmSetWindowAttribute(formHandle, 19, ref darkMode, sizeof(int)); // Fallback older Win10
                // Win11 exact caption color (COLORREF = 0x00BBGGRR)
                int colorRef = captionColor.R | (captionColor.G << 8) | (captionColor.B << 16);
                DwmSetWindowAttribute(formHandle, 35, ref colorRef, sizeof(int)); // DWMWA_CAPTION_COLOR
            }
            catch { }
        }

        public static void ApplyScrollbars(IntPtr ctrlHandle, bool isListView, bool dark)
        {
            try
            {
                SetWindowTheme(ctrlHandle, dark ? "DarkMode_Explorer" : "Explorer", null);
                if (isListView)
                {
                    IntPtr hdr = SendMessage(ctrlHandle, LVM_GETHEADER, IntPtr.Zero, IntPtr.Zero);
                    if (hdr != IntPtr.Zero)
                        SetWindowTheme(hdr, dark ? "DarkMode_ItemsView" : "ItemsView", null);
                }
            }
            catch { }
        }

        // --- WinVerifyTrust for Authenticode Digital Signature check ---
        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_NONE = 0;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1;
        private const uint WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 =
            new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public string pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

        public static bool IsFileSigned(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !System.IO.File.Exists(filePath))
                return false;

            IntPtr fileInfoPtr = IntPtr.Zero;
            try
            {
                WINTRUST_FILE_INFO fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)),
                    pcwszFilePath = filePath,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };

                fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                WINTRUST_DATA data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA)),
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_NONE,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = fileInfoPtr,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL
                };

                Guid action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
                uint result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);

                // Clean up state handle
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                WinVerifyTrust(IntPtr.Zero, ref action, ref data);

                return result == 0;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(fileInfoPtr);
            }
        }

        public sealed class ModuleInfo
        {
            public string Name;
            public string Path;
            public ulong BaseAddress;
            public uint Size;
            public bool IsSigned;
        }

        public static List<ModuleInfo> GetProcessModules(uint pid, out string error)
        {
            error = null;
            var list = new List<ModuleInfo>();
            IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPMODULE | TH32CS_SNAPMODULE32, pid);
            if (snap == INVALID_HANDLE_VALUE || snap == IntPtr.Zero)
            {
                error = "Нет доступа к модулям PID " + pid + " (код " + Marshal.GetLastWin32Error() + ", запустите от Администратора)";
                return list;
            }

            try
            {
                MODULEENTRY32W me = new MODULEENTRY32W();
                me.dwSize = (uint)Marshal.SizeOf(typeof(MODULEENTRY32W));
                if (Module32FirstW(snap, ref me))
                {
                    do
                    {
                        list.Add(new ModuleInfo
                        {
                            Name = me.szModule ?? "",
                            Path = me.szExePath ?? "",
                            BaseAddress = (ulong)me.modBaseAddr.ToInt64(),
                            Size = me.modBaseSize
                        });
                    } while (Module32NextW(snap, ref me));
                }
            }
            finally
            {
                CloseHandle(snap);
            }
            return list;
        }

        public sealed class HiddenPeHit
        {
            public ulong Address;
            public ulong RegionSize;
            public string Protection;
        }

        /// <summary>
        /// Scans MEM_PRIVATE executable regions for hidden MZ + PE\0\0 headers (manual-map DLL injection indicator).
        /// </summary>
        public static List<HiddenPeHit> ScanForManualMapPe(uint pid, out int rwxRegionCount, out string error)
        {
            error = null;
            rwxRegionCount = 0;
            var hits = new List<HiddenPeHit>();

            IntPtr hProc = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, pid);
            if (hProc == IntPtr.Zero)
            {
                error = "Нет доступа к памяти PID " + pid + " (код " + Marshal.GetLastWin32Error() + ")";
                return hits;
            }

            try
            {
                ulong addr = 0;
                ulong maxAddr = IntPtr.Size == 8 ? 0x00007FFFFFFFFFFFUL : 0x7FFF0000UL;
                byte[] headerBuf = new byte[512];
                int inspected = 0;

                while (addr < maxAddr && inspected < 40000)
                {
                    MEMORY_BASIC_INFORMATION mbi;
                    UIntPtr res = VirtualQueryEx(
                        hProc,
                        new IntPtr((long)addr),
                        out mbi,
                        new UIntPtr((uint)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))));
                    if (res == UIntPtr.Zero) break;

                    ulong regionSize = (ulong)mbi.RegionSize.ToInt64();
                    if (regionSize == 0) break;

                    bool isPrivateCommit = (mbi.State == MEM_COMMIT) && (mbi.Type == MEM_PRIVATE);
                    uint prot = mbi.Protect & 0xFF;
                    bool isGuard = (mbi.Protect & PAGE_GUARD) != 0;
                    bool isExec = !isGuard && (prot == PAGE_EXECUTE_READWRITE || prot == PAGE_EXECUTE_READ || prot == PAGE_EXECUTE_WRITECOPY);

                    if (isPrivateCommit && isExec)
                    {
                        if (prot == PAGE_EXECUTE_READWRITE) rwxRegionCount++;

                        // Only check regions large enough to hold a PE header (>= 4KB and <= 64MB)
                        if (regionSize >= 4096 && regionSize <= 64UL * 1024 * 1024)
                        {
                            IntPtr read;
                            if (ReadProcessMemory(hProc, mbi.BaseAddress, headerBuf, headerBuf.Length, out read)
                                && read.ToInt64() >= 64)
                            {
                                // Check DOS "MZ" magic and valid PE\0\0 signature at e_lfanew
                                if (headerBuf[0] == 0x4D && headerBuf[1] == 0x5A)
                                {
                                    int peOffset = BitConverter.ToInt32(headerBuf, 0x3C);
                                    if (peOffset >= 0x40 && peOffset <= 400 && peOffset + 4 <= read.ToInt64())
                                    {
                                        if (headerBuf[peOffset] == 0x50 && headerBuf[peOffset + 1] == 0x45
                                            && headerBuf[peOffset + 2] == 0x00 && headerBuf[peOffset + 3] == 0x00)
                                        {
                                            hits.Add(new HiddenPeHit
                                            {
                                                Address = (ulong)mbi.BaseAddress.ToInt64(),
                                                RegionSize = regionSize,
                                                Protection = prot == PAGE_EXECUTE_READWRITE ? "RWX" : "RX"
                                            });
                                        }
                                    }
                                }
                            }
                        }
                    }

                    ulong next = (ulong)mbi.BaseAddress.ToInt64() + regionSize;
                    if (next <= addr) break;
                    addr = next;
                    inspected++;
                }
            }
            finally
            {
                CloseHandle(hProc);
            }
            return hits;
        }

        public sealed class MemoryStringHit
        {
            public string Pattern;
            public ulong Address;
            public string Context;
        }

        /// <summary>
        /// Fast Self-Destruct String Scanner: scans MEM_PRIVATE committed RW/RWX pages of javaw.exe
        /// for residual ASCII / UTF-16LE cheat strings left behind after client unload/self-destruct.
        /// </summary>
        public static List<MemoryStringHit> ScanMemoryForStrings(uint pid, string[] patterns, out long bytesScanned)
        {
            bytesScanned = 0;
            var hits = new List<MemoryStringHit>();
            if (patterns == null || patterns.Length == 0) return hits;

            IntPtr hProc = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, pid);
            if (hProc == IntPtr.Zero) return hits;

            // Precompute lowercase ASCII pattern bytes
            var patBytes = new byte[patterns.Length][];
            var foundSet = new bool[patterns.Length];
            for (int i = 0; i < patterns.Length; i++)
                patBytes[i] = System.Text.Encoding.ASCII.GetBytes(patterns[i].ToLowerInvariant());

            const int chunkSize = 512 * 1024; // 512 KB read buffer
            const long maxTotalBytes = 180L * 1024 * 1024; // Cap at 180 MB for <1s speed
            byte[] buf = new byte[chunkSize];

            try
            {
                ulong addr = 0;
                ulong maxAddr = IntPtr.Size == 8 ? 0x00007FFFFFFFFFFFUL : 0x7FFF0000UL;
                int inspected = 0;

                while (addr < maxAddr && inspected < 30000 && bytesScanned < maxTotalBytes && hits.Count < 25)
                {
                    MEMORY_BASIC_INFORMATION mbi;
                    UIntPtr res = VirtualQueryEx(
                        hProc,
                        new IntPtr((long)addr),
                        out mbi,
                        new UIntPtr((uint)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))));
                    if (res == UIntPtr.Zero) break;

                    ulong regionSize = (ulong)mbi.RegionSize.ToInt64();
                    if (regionSize == 0) break;

                    bool isPrivateCommit = (mbi.State == MEM_COMMIT) && (mbi.Type == MEM_PRIVATE);
                    uint prot = mbi.Protect & 0xFF;
                    bool isGuard = (mbi.Protect & PAGE_GUARD) != 0;
                    bool isReadable = !isGuard && (prot == PAGE_READWRITE || prot == PAGE_EXECUTE_READWRITE || prot == PAGE_EXECUTE_READ);

                    if (isPrivateCommit && isReadable && regionSize >= 4096 && regionSize <= 32UL * 1024 * 1024)
                    {
                        ulong regBase = (ulong)mbi.BaseAddress.ToInt64();
                        ulong off = 0;
                        while (off < regionSize && bytesScanned < maxTotalBytes && hits.Count < 25)
                        {
                            int toRead = (int)Math.Min((ulong)chunkSize, regionSize - off);
                            IntPtr readPtr;
                            if (!ReadProcessMemory(hProc, new IntPtr((long)(regBase + off)), buf, toRead, out readPtr))
                                break;
                            int n = (int)readPtr.ToInt64();
                            if (n <= 0) break;
                            bytesScanned += n;

                            // In-place fast ASCII lowercase scan
                            for (int p = 0; p < patBytes.Length; p++)
                            {
                                if (foundSet[p]) continue;
                                byte[] needle = patBytes[p];
                                int idx = IndexOfAsciiCaseInsensitive(buf, n, needle);
                                if (idx >= 0)
                                {
                                    foundSet[p] = true;
                                    hits.Add(new MemoryStringHit
                                    {
                                        Pattern = patterns[p],
                                        Address = regBase + off + (ulong)idx,
                                        Context = ExtractPrintableSnippet(buf, n, idx)
                                    });
                                }
                            }

                            off += (ulong)n;
                        }
                    }

                    ulong next = (ulong)mbi.BaseAddress.ToInt64() + regionSize;
                    if (next <= addr) break;
                    addr = next;
                    inspected++;
                }
            }
            finally
            {
                CloseHandle(hProc);
            }

            return hits;
        }

        private static int IndexOfAsciiCaseInsensitive(byte[] hay, int hayLen, byte[] needle)
        {
            int nLen = needle.Length;
            if (nLen == 0 || hayLen < nLen) return -1;
            byte first = needle[0];
            byte firstUpper = (first >= (byte)'a' && first <= (byte)'z') ? (byte)(first - 32) : first;
            int limit = hayLen - nLen;

            for (int i = 0; i <= limit; i++)
            {
                byte b = hay[i];
                if (b != first && b != firstUpper) continue;
                int j = 1;
                while (j < nLen)
                {
                    byte hb = hay[i + j];
                    if (hb >= (byte)'A' && hb <= (byte)'Z') hb = (byte)(hb + 32);
                    if (hb != needle[j]) break;
                    j++;
                }
                if (j == nLen) return i;
            }
            return -1;
        }

        private static string ExtractPrintableSnippet(byte[] buf, int len, int center)
        {
            int start = Math.Max(0, center - 16);
            int end = Math.Min(len, center + 48);
            var sb = new System.Text.StringBuilder(end - start);
            for (int i = start; i < end; i++)
            {
                byte b = buf[i];
                if (b >= 32 && b <= 126) sb.Append((char)b);
                else if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
            }
            return sb.ToString().Trim();
        }
    }
}
