using System;
using System.Diagnostics;
using System.Management;
using System.Threading;
using System.Globalization;
using System.Runtime.InteropServices;

namespace NeurasSS
{
    // One point-in-time check. WMI filters locally and returns only a process name.
    internal static class LivePython
    {
        internal static string Query(int session, int? testPid)
        {
            string filter="SELECT Name FROM Win32_Process WHERE SessionId="+session.ToString(CultureInfo.InvariantCulture);
            if(testPid.HasValue) filter+=" AND ProcessId="+testPid.Value.ToString(CultureInfo.InvariantCulture);
            filter+=" AND (Name='python.exe' OR Name='pythonw.exe' OR Name='python3.exe') AND (";
            var clauses=new System.Collections.Generic.List<string>();
            foreach(string brand in new[]{"systemdlc","system[_]dlc","system dlc","system-dlc"}) {
                clauses.Add("CommandLine LIKE '% -c %"+brand+"%'");
                if(brand=="systemdlc" || brand=="system[_]dlc") {
                    clauses.Add("CommandLine LIKE '% -m "+brand+"'");
                    clauses.Add("CommandLine LIKE '% -m "+brand+"[ .]%'");
                }
            }
            return filter+string.Join(" OR ",clauses)+")";
        }

        internal static int Count(CancellationToken stop,int? testPid)
        {
            stop.ThrowIfCancellationRequested();
            int session;
            using(var own=Process.GetCurrentProcess()) session=own.SessionId;
            var options=new EnumerationOptions { ReturnImmediately=true,Rewindable=false,Timeout=TimeSpan.FromSeconds(3) };
            int matches=0;
            using(var query=new ManagementObjectSearcher(@"root\cimv2",Query(session,testPid),options))
            using(var result=query.Get())
                foreach(ManagementObject row in result)
                    using(row) { stop.ThrowIfCancellationRequested(); matches++; }
            return matches;
        }

        public static void Check(ScanReport report,CancellationToken stop)
        {
            try { Record(report,Count(stop,null)); }
            catch(ManagementException) { report.LiveUnavailable=true; }
            catch(UnauthorizedAccessException) { report.LiveUnavailable=true; }
            catch(COMException) { report.LiveUnavailable=true; }
            catch(System.Security.SecurityException) { report.LiveUnavailable=true; }
            catch(TimeoutException) { report.LiveUnavailable=true; }
        }

        internal static void Record(ScanReport report,int matches)
        {
            report.LiveMatches=matches;
            if(matches>0)
                report.Add(Severity.Suspicious,Review.Live,"Упоминание System DLC в запуске Python",
                    "Активных совпадений — "+matches+". Командная строка не сохранена. Подозрительно.");
        }
    }

    internal sealed partial class ScanReport
    {
        public int? LiveMatches;
        public bool LiveUnavailable;
    }
}
