using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace NeurasSS
{
    internal sealed partial class MainForm
    {
        private static ScanReport Py(string code)
        {
            return new CheatScanner().RunScan(new ReviewOptions { PythonOnly=true, PythonText=code },
                (n,msg)=>{},CancellationToken.None);
        }
        private static void TestPython(string root)
        {
            var clean=Py("# System DLC\nimport os\nimport sys\nprint('Python IDLE')\nimport systemdlc_tools\nimport mysystemdlc");
            Check(clean.PythonRead==1 && clean.Findings.Count==0 && clean.Limitations().Count==0,"normal Python, unrelated modules and comments");
            Check(Py("'''from systemdlc import a\nimport system_dlc'''\n# import systemdlc\nx=\"example: import systemdlc\"").Findings.Count==0,"ignore quoted code and documentation");
            Check(Py("print('System DLC')").PythonHints==1 && Py("print('System DLC')").ReviewCount==0,"mention only is context");
            Check(Py("import os, system_dlc as mod").PythonImports==1,"comma import");
            Check(Py("python -c \"from SystemDLC import client\"").PythonImports==1,"pasted Python CMD");
            Check(Py(">>> import systemdlc").PythonImports==1,"pasted IDLE");
            Check(Py("importlib.import_module('systemdlc.core')").ReviewCount==1,"literal module reference");
            Check(Py("window.title('System DLC')").PythonLabels==1,"application title");
            Check(Py("client_name = 'System-DLC 1.2'").ReviewCount==1,"client metadata");
            Check(Py("example.get('https://api.systemdlc.invalid/path')").PythonReferences==1,"brand in request string without connection");
            Check(Py("example.get('https://example.invalid/systemdlc')").Findings.Count==0,"incidental URL path ignored");
            var pasted=Py("\n\nimport system_dlc\napp_name='System DLC'\n# note-private");
            Check(pasted.ReviewCount==1 && pasted.PythonImports==1 && pasted.PythonLabels==1 && pasted.Findings.Single().Details.Contains("строка 3"),"one finding per source and original line number");
            Check(pasted.Options.PythonText==null && !pasted.BuildTextReport().Contains("note-private") && pasted.PythonPasted,"clear pasted text");
            Check(Py("  ").SummaryStatus.Contains("неполная"),"blank source incomplete");
            var directory=Directory.CreateDirectory(Path.Combine(root,"python")).FullName;
            string file=Path.Combine(directory,"private-example.pyw");
            string weak=Path.Combine(directory,"System DLC.py");
            string broken=Path.Combine(directory,"bad.py");
            string extra=Path.Combine(directory,"not-selected.py");
            string large=Path.Combine(directory,"large.py");
            string other=Path.Combine(directory,"other.txt");
            File.WriteAllText(file,"from system_dlc.core import example\n# note-private",Encoding.UTF8);
            File.WriteAllText(weak,"import sys",Encoding.Unicode);
            File.WriteAllBytes(broken,new byte[]{0xfe,0x80,0x81});
            File.WriteAllText(extra,"import systemdlc");
            File.WriteAllText(large,new string('X',PythonReview.MaxBytes+1));
            File.WriteAllText(other,"import systemdlc");
            var report=new CheatScanner().RunScan(new ReviewOptions {PythonOnly=true,PythonFiles=new[]{weak,file,broken,large,other}},
                (i,status)=>{},CancellationToken.None);
            Check(report.PythonRead==2 && report.PythonTotal==5 && report.PythonHints==1 && report.ReviewCount==1 && report.ContextCount==1,"selected files only, pyw, UTF16, filename as context");
            Check(report.SummaryStatus.Contains("Неполная") && report.Limitations().Count==1 && report.Findings.Count==5,"unsupported, damaged and oversize sources incomplete");
            string summary=report.BuildTextReport()+report.BuildDiscordSummary();
            Check(summary.Contains("System DLC") && summary.Contains("2 из 5") && !summary.Contains("JAR") &&
                !summary.Contains("private") && !summary.Contains("system_dlc.core") && !summary.Contains(directory) && !summary.Contains(".py"),"private source and paths not exported");
            Check(report.Options.PythonFiles==null && report.BrowsersScanned==0 && report.DllsScanned==0 && report.ModsScanned==0 && report.FilesScanned==0,"no expanded scan");
            using(var cancel=new CancellationTokenSource()) {
                try {
                    new CheatScanner().RunScan(new ReviewOptions {PythonOnly=true,PythonFiles=new[]{file,extra}},
                        (i,status)=>cancel.Cancel(),cancel.Token);
                    throw new Exception("Cancel failed");
                } catch(OperationCanceledException) { Check(true,"python cancellation"); }
            }

            var persisted=new CaseHistory(Path.Combine(directory,"py-history"));
            report.Options.KeepHistory=true;
            persisted.Save(report);
            int skipped;
            var stored=persisted.Load(out skipped).Single();
            Check(stored.Mode=="Python · файлы" && !stored.Summary.Contains("private-example") && !stored.Summary.Contains(directory),"Python history roundtrip without source");
            var integrated=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true };
            var otherGame=Directory.CreateDirectory(Path.Combine(root,"otherGame")).FullName;
            File.WriteAllText(Path.Combine(otherGame,"client.py"),"import systemdlc");
            PythonReview.CheckGameFiles(new[]{directory,otherGame,directory},integrated,CancellationToken.None);
            Check(integrated.PythonTotal==6 && integrated.PythonRead==4 && integrated.ReviewCount==3,"automatic multi-folder Python review and deduplication");
            Check(integrated.BuildTextReport().Contains("System DLC") && !integrated.BuildDiscordSummary().Contains("private-example"),"combined summary");
            using(var form=new MainForm(Path.Combine(directory,"prefs"))) {
                form.Size=form.MinimumSize;
                Render(form,Path.Combine(root,"pyHome.png"));
                form._lastReport=pasted;
                form.PopulateResults(pasted);
                Render(form,Path.Combine(root,"pySummary.png"));
                Check(form._rtbReport.Text.Contains("System DLC") && form._activeTab==6 && !form._navTabs[4].Enabled && !form._navTabs[2].Enabled,"python summary first and irrelevant tabs disabled");
                form.SwitchTab(0);
                Render(form,Path.Combine(root,"pyResults.png"));
                Check(form._dashboard.Height==72,"compact results strip");
                form.SetReviewFilter(true);
                Check(form._lvFindings.VirtualListSize==1 && form._findings.At(0).Category==Review.Python,"python review filter");
            }
        }
    }
}
