using System;
using System.IO;
using System.Threading;
namespace NeurasSS {
    internal sealed partial class MainForm {
        static void DriverTests(string root) {
            var r=new ScanReport { Options=new ReviewOptions { FolderOnly=false },Completed=true };
            var d=r.Drivers;
            try { d.Run(r,new CancellationToken(true)); throw new Exception("cancel missed"); }
            catch(OperationCanceledException) { Check(true,"cancel before driver query"); }
            Check(DriverReview.LocalPath(@"\\host\share\x.sys")==null && DriverReview.LocalPath(@"C:\bin\x.sys.exe")==null &&
                DriverReview.LocalPath(@"\SystemRoot\System32\drivers\test.sys").EndsWith(@"drivers\test.sys"),"local driver paths only");
            d.Active(r,"Disk",@"C:\Windows\System32\drivers\disk.sys",null);
            d.Active(r,"EasyAntiCheat",@"C:\Windows\System32\drivers\EasyAntiCheat.sys",null);
            Check(r.ReviewCount==0 && d.running==2,"ordinary system drivers");
            const string ci=@"<Event><EventData><Data Name='File Name'>\Device\HarddiskVolume2\Private\Sample.sys</Data></EventData></Event>";
            try { d.ParseEvent(r,3077,"<Event/>"); throw new Exception("unknown schema"); }
            catch(InvalidDataException) { Check(true,"unknown driver event is incomplete"); }
            d.ParseEvent(r,3077,ci);
            d.ParseEvent(r,3077,ci);
            d.ParseEvent(r,3076,ci);
            Check(d.blocked==1 && r.ContextCount==1 && r.ReviewCount==0,"Windows block is context and deduplicated");
            const string av=@"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><EventData><Data Name='Threat Name'>HackTool:Win32/GameHack!Test</Data><Data Name='Path'>file:_C:\Private\DriverTest.SYS</Data></EventData></Event>";
            d.ParseEvent(r,1116,av.Replace(".SYS",".sys.exe"));
            d.ParseEvent(r,1116,av.Replace("GameHack","Unknown"));
            Check(r.ReviewCount==0 && d.detected==1,"ordinary AV alert not a cheat verdict");
            d.ParseEvent(r,1116,av);
            d.ParseEvent(r,1116,av);
            Check(d.cheatAlerts==1 && r.ReviewCount==1,"Defender game label needs review");
            d.Active(r,"PrivateService",@"C:\Private\SystemDLC.sys",null);
            Check(d.named==1 && d.hashHits==0 && r.ReviewCount==2,"driver name only");
            var sample=Path.Combine(root,"synthetic.sys");
            File.WriteAllBytes(sample,new byte[]{97,98,99});
            string key=DriverReview.HashLocal(sample,CancellationToken.None);
            Check(key=="BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD","known synthetic SYS digest");
            var file=Path.Combine(root,"fixture-driver.txt");
            File.WriteAllText(file,key+" PrivateLabel");
            d.Active(r,"Service",sample,ScanReport.ReadCatalog(file)[key]);
            Check(d.hashHits==1 && r.ReviewCount==3,"renamed SYS reference");
            var text=r.BuildTextReport()+r.BuildDiscordSummary();
            Check(text.Contains("Драйверы") && !text.Contains("Private") && !text.Contains("DriverTest") && !text.Contains(key) && !text.Contains(root),"no driver paths or labels exported");
            Check(text.Contains("Журнал Defender недоступен"),"driver limits reported");
        }
    }
}
