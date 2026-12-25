using System;
using System.IO;
using System.IO.Compression;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Linq;

namespace NeurasSS
{
    internal sealed partial class MainForm
    {
        private static int assertions;
        private static void Check(bool condition,string name)
        {
            if (!condition) throw new Exception("FAIL " + name);
            Console.WriteLine("OK "+name);
            assertions++;
        }

        private static void Render(Form form,string target)
        {
            form.ShowInTaskbar=false;
            form.Opacity=0;
            form.StartPosition=FormStartPosition.Manual;
            form.Location=new Point(-16000,-16000);
            form.Show();
            Application.DoEvents();
            form.PerformLayout();
            using (var bitmap=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(bitmap,new Rectangle(0,0,bitmap.Width,bitmap.Height));
                bitmap.Save(target,ImageFormat.Png);
            }
        }

        [STAThread]
        public static int RunTestSuite(string[] args)
        {
            string root=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            Uri endpoint;
            Check(!Receipt.Parse("http://example.org/v1/redeem#"+new string('a',32),out endpoint),"reject remote HTTP");
            Check(!Receipt.Parse("https://example.org/v1/redeem?token=abc#"+new string('a',32),out endpoint),"reject query");
            Check(Receipt.Parse("https://example.org/v1/redeem#"+new string('a',32),out endpoint),"accept HTTPS");
            string mods=Directory.CreateDirectory(Path.Combine(root,"mods")).FullName;
            Action<int,string> report=(n,s)=>{};
            var opt=new ReviewOptions { Folder=mods,Player="PlayerOnly",Reviewer="ModOnly" };
            var scan=new CheatScanner();
            var empty=scan.RunScan(opt,report,CancellationToken.None);
            Check(empty.Limitations().Count!=0 && empty.SummaryStatus.Contains("неполная"),"empty input");
            using (var zip=ZipFile.Open(Path.Combine(mods,"example.jar"),ZipArchiveMode.Create))
            using (var writer=new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
                writer.Write("{\"id\":\"examplemod\"}");
            Directory.CreateDirectory(Path.Combine(mods,"sub"));
            File.WriteAllText(Path.Combine(mods,"sub","ignore.jar"),"test");
            string catalog=Path.Combine(root,"catalog.txt");
            File.WriteAllText(catalog,"bad data");
            Check(ScanReport.ReadCatalog(catalog).Count==0,"invalid reference");
            string jar=Path.Combine(mods,"example.jar");
            string digest;
            using(var sha=System.Security.Cryptography.SHA256.Create())
                digest=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(jar))).Replace("-","").ToLowerInvariant();
            File.WriteAllText(catalog,digest+" Synthetic");
            var builtIn=ScanReport.ReadCatalog(null);
            Check(builtIn.Count>0 && builtIn.ContainsKey("57f61ebecbb34a88f9bed18f4436cb11a96c99aa36c18e5add04b4399cb7328a"),"embedded official release SHA-256");
            bool recovered; string catalogId;
            Check(ScanReport.SelectCatalog(catalog,out catalogId,out recovered).Count==1 && !recovered,"external references take priority");
            var oldPath=Path.Combine(root,"old.txt");
            File.WriteAllText(oldPath,"# empty");
            Check(ScanReport.SelectCatalog(oldPath,out catalogId,out recovered).Count==builtIn.Count && recovered,"empty old database fallback");
            Check(ScanReport.ReadCatalog(Path.Combine(Path.GetFullPath(args[0]),"..","sha256.txt")).OrderBy(p=>p.Key).SequenceEqual(builtIn.OrderBy(p=>p.Key)),"embedded and distributed hashes agree");
            var hashSample=new ScanReport();
            hashSample.Hashes=new Lazy<System.Collections.Generic.Dictionary<string,string>>(()=>ScanReport.ReadCatalog(catalog));
            using(var input=File.OpenRead(jar)) Check(hashSample.CheckDigest(input)=="Synthetic","streamed SHA-256");
            using(var input=new MemoryStream(new byte[8])) Check(hashSample.CheckDigest(input)==null,"unknown SHA-256");
            using(var testStream=new MemoryStream(new byte[131073])) {
                try { hashSample.CheckDigest(testStream,new CancellationToken(true)); throw new Exception("cancel missed"); }
                catch(OperationCanceledException) { Check(true,"cancel digest"); }
                using(var refSha=System.Security.Cryptography.SHA256.Create()) {
                    string known=BitConverter.ToString(refSha.ComputeHash(testStream)).Replace("-","");
                    hashSample.Hashes.Value.Add(known,"large");
                    testStream.Position=0;
                    Check(hashSample.CheckDigest(testStream)=="large","multi-block hash verified");
                }
            }
            var good=scan.RunScan(opt,report,CancellationToken.None);
            Check(good.ModsScanned==1 && good.Mods.Count==1 && good.Mods[0].ModId=="examplemod","only top-level archive");
            Check(good.ReviewCount==0 && good.Limitations().Count==0,"ordinary mod");
            Check(good.MinecraftProcessesFound==0 && good.DllsScanned==0 && good.FilesScanned==0 && good.BrowsersScanned==0,"scope");
            File.WriteAllText(Path.Combine(mods,"broken.jar"),"invalid archive");
            var partial=scan.RunScan(opt,report,CancellationToken.None);
            Check(partial.ModsScanned==2 && partial.Unreadable==1 && partial.SummaryStatus.Contains("неполная"),"damaged archive");
            Check(partial.Mods.Any(x=>x.Status=="НЕ ПРОЧИТАН"),"per-file error");
            var cts=new CancellationTokenSource();
            try { scan.RunScan(opt,(n,s)=>cts.Cancel(),cts.Token); throw new Exception("No cancellation"); }
            catch(OperationCanceledException) { Check(true,"cancel"); }
            var limited=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true };
            Check(limited.SummaryStatus.Contains("неполная"),"missing coverage");
            var never=new CancellationToken(true);
            try { scan.RunScan(limited.Options,report,never); throw new Exception("Unexpected extended scan"); }
            catch(OperationCanceledException){ Check(true,"cancel before expanded mode"); }
            var r=good;
            r.Add(Severity.Critical,"Макросы / Мышь","NeverInclude","C:\\Users\\PrivateUser\\Desktop");
            r.Add(Severity.Suspicious,"USB / Флешка","SerialOnly","usb");
            r.Add(Severity.Suspicious,"Браузер (Test)","https://example.invalid","url");
            Check(r.ReviewCount==0 && r.ContextCount==3,"context is not a verdict");
            r.Add(Severity.Critical,"Мод JAR","Подозрительно • мод • Sample.jar","Найдено совпадение в архиве","C:\\PrivateFile");
            Check(r.ReviewCount==1 && r.SummaryStatus=="Подозрительно","one finding");
            r.Add(Severity.Suspicious,"Мод JAR","Other.jar","private");
            Check(r.SummaryStatus=="Подозрительно","same group");
            r.Add(Severity.Critical,"Ресурспак","NameOnly","local");
            Check(r.SummaryStatus.Contains("несколько групп"),"two groups");
            partial.Add(Severity.Suspicious,"Мод JAR","test","test");
            Check(partial.SummaryStatus.Contains("Неполная") && partial.SummaryStatus.Contains("Подозрительно"),"alerts plus missing coverage");
            r.BrowserHits.Add(new BrowserHitEntry {Url="https://example.invalid"});
            r.DiskHits.Add(new DiskHitEntry{ Path="C:\\Users\\PrivateUser",Name="private",Type="fixture" });
            string exported=r.BuildTextReport()+r.BuildDiscordSummary();
            string[] forbidden={"NeverInclude","PrivateUser","SerialOnly","https:","Sample.jar","NameOnly","PlayerOnly","ModOnly","PrivateFile"};
            Check(forbidden.All(x=>!exported.Contains(x)) && exported.Contains(r.CaseId),"shareable text");
            Check(r.CaseId!=partial.CaseId && r.CaseId.Length==12,"case identity");
            string dir=Path.Combine(root,"records");
            var history=new CaseHistory(dir);
            history.Save(r);
            Check(!Directory.Exists(dir),"storage off by default");
            opt.KeepHistory=true;
            history.Save(r);
            int skipped;
            var saved=new CaseHistory(dir).Load(out skipped);
            Check(saved.Count==1 && skipped==0 && saved[0].Player==opt.Player && saved[0].Summary==r.BuildTextReport(),"history roundtrip");
            Check(saved[0].Matches("player") && saved[0].Matches("#"+r.CaseId) && saved[0].Matches("modonly") && !saved[0].Matches("missing"),"search");
            File.WriteAllText(Path.Combine(dir,"broken.txt"),"malformed");
            Check(history.Load(out skipped).Count==1 && skipped==1,"ignore malformed row");
            history.Remove(saved[0]);
            Check(history.Load(out skipped).Count==0 && File.Exists(Path.Combine(dir,"broken.txt")),"delete selected only");
            Check(!ReviewOptions.ValidName("a\r\nb") && ReviewOptions.ValidName("Проверяющий_1"),"validate names");

            Check(CheatScanner.JarWorkers(1)==1 && CheatScanner.JarWorkers(4)==2 && CheatScanner.JarWorkers(32)==3,"bound archive worker count");
            var liveReport=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true };
            LivePython.Record(liveReport,2);
            Check(liveReport.ReviewCount==1 && liveReport.LiveMatches==2 && liveReport.Findings[0].TargetPath==null &&
                liveReport.BuildTextReport().Contains("активных запусках Python — 2"),"aggregate live matches without raw commands");
            var liveEmpty=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true };
            LivePython.Record(liveEmpty,0);
            Check(liveEmpty.ReviewCount==0 && liveEmpty.Findings.Count==0,"no active matches");
            var unavailable=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true,LiveUnavailable=true };
            Check(unavailable.Limitations().Any(x=>x.Contains("активных запусках")) && !unavailable.BuildTextReport().Contains("активных запусках Python — 0"),"unavailable is not zero");
            Check(LivePython.Query(12,null).StartsWith("SELECT Name FROM Win32_Process WHERE SessionId=12 ") &&
                !LivePython.Query(12,null).Contains("cmd.exe"),"project only process name in current session");
            try { LivePython.Count(new CancellationToken(true),null); throw new Exception("cancel missing"); }
            catch(OperationCanceledException) { Check(true,"cancel before WMI"); }
            CatalogTests(root);
            DriverTests(root);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var splash=new Launch()) Render(splash,Path.Combine(root,"launch.png"));
            TestPython(root);
            history.Save(r);
            var prefs=Path.Combine(root,"theme.txt");
            using (var form=new MainForm(prefs))
            {
                Check(form._animationTimer.Enabled && !File.Exists(prefs),"automatic motion, no preference written on startup");
                Check(Palette.Current.Paths && form._welcome.BackColor==Palette.Current.Panel
                    && form._header.BackColor==Palette.All[6].Header,"black first launch with no preferences");
                form._animationTimer.Stop();
                Check(form._navTabs.Length==7 && !form._navTabs.Any(x=>x.Text=="История" || x.Text=="База") && !form._toolRunning && !form._scanning,"no scan at startup");
                form.Size=form.MinimumSize;
                Check(ScrollIntro.Ease(0)==0 && ScrollIntro.Ease(1)==1 &&
                    Enumerable.Range(1,100).All(n=>ScrollIntro.Ease(n/100.0)>ScrollIntro.Ease((n-1)/100.0)),"smooth monotone transition");
                form.ShowIntro();
                Render(form,Path.Combine(root,"intro.png"));
                using(var picture=new Bitmap(form._intro.Width,form._intro.Height)) {
                    form._intro.DrawToBitmap(picture,form._intro.ClientRectangle);
                    picture.Save(Path.Combine(root,"intro.png"),ImageFormat.Png);
                }
                Check(form._intro.Visible && form._intro.Bounds==form.ClientRectangle && form.Controls.GetChildIndex(form._intro)==0,"intro covers home");
                form.OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,50,50,120));
                Check(!form._intro.Sliding,"scroll up ignored");
                form.OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,50,50,-120));
                var intro=form._intro;
                Check(intro.Sliding && !form._scanning,"scroll down reveals home only");
                Thread.Sleep(515); intro.Step();
                Check(intro.Travel>0 && intro.Travel<intro.Height && intro.Top==0,"composited reveal without layout moves");
                using(var bitmap=new Bitmap(intro.Width,intro.Height)) {
                    intro.DrawToBitmap(bitmap,intro.ClientRectangle);
                    bitmap.Save(Path.Combine(root,"transition.png"),ImageFormat.Png);
                }
                intro.SetPaused(true);
                Check(!intro.Sliding,"paused intro");
                intro.SetPaused(false);
                Thread.Sleep(410); intro.Step();
                Check(intro.IsDisposed && form._intro==null && !form._scanning,"intro released");
                Render(form,Path.Combine(root,"home.png"));
                Check(form._welcome.BackgroundBytes>0 && form._welcome.BackgroundBytes<=3L*form._welcome.Width*(form._welcome.Height+1),"background cache reduced");
                Check(form._navTabs.All(b=>b.Font.Bold && b.Font.Unit==GraphicsUnit.Pixel && b.Font.Size>=14),"tab font only");
                var rail=form._navTabs[0].Parent.Parent;
                var tab=form._navTabs[5];
                using(var stillRail=new Bitmap(rail.Width,rail.Height))
                using(var hotRail=new Bitmap(rail.Width,rail.Height)) {
                    rail.DrawToBitmap(stillRail,rail.ClientRectangle);
                    for(int i=0;i<14;i++) tab.AdvanceLetters(tab.Width/2,tab.Height/2,-500,32);
                    rail.DrawToBitmap(hotRail,rail.ClientRectangle);
                    hotRail.Save(Path.Combine(root,"hover.png"),ImageFormat.Png);
                    int changed=0;
                    for(int x=0;x<rail.Width;x++) for(int y=0;y<rail.Height;y++)
                        if(stillRail.GetPixel(x,y)!=hotRail.GetPixel(x,y)) changed++;
                    Check(changed>70,"pointer lights tab letters");
                    for(int i=0;i<20;i++) tab.AdvanceLetters(-1000,0,-500,32);
                    rail.DrawToBitmap(hotRail,rail.ClientRectangle);
                    bool restored=true;
                    for(int x=0;x<rail.Width;x++) for(int y=0;y<rail.Height;y++)
                        if(stillRail.GetPixel(x,y)!=hotRail.GetPixel(x,y)) restored=false;
                    Check(restored,"letters settle after pointer leaves");
                }
                Check(!ExtendedOptions().FolderOnly && !ExtendedOptions().PythonOnly && !form._header.Controls.OfType<ThemeStrip>().Any(),"direct Start and clean header");
                using(var window=form.SettingsDialog()) {
                    Render(window,Path.Combine(root,"settings.png"));
                    ((Button)window.Controls["pace0"]).PerformClick();
                    ((CheckBox)window.Controls["skip"]).Checked=true;
                    ((Button)window.Controls["en"]).PerformClick();
                    ((Button)window.Controls["save"]).PerformClick();
                }
                Check(form._pace==0 && form._skipIntro && File.ReadAllText(form.MotionFile)=="01","motion settings saved");
                Check(form._english && form._navTabs[0].Text=="Findings" && form._settings.Text=="Settings" && File.ReadAllText(form.LanguageFile)=="en","English applied and saved");
                form.ResetReview();
                Check(form._navTabs[0].Text=="Findings","language survives reset");
                Render(form,Path.Combine(root,"english.png"));
                using(var window=form.SettingsDialog()) {
                    Render(window,Path.Combine(root,"settings-en.png"));
                    ((Button)window.Controls["pace1"]).PerformClick();
                    ((CheckBox)window.Controls["skip"]).Checked=false;
                    ((Button)window.Controls["ru"]).PerformClick();
                    ((Button)window.Controls["save"]).PerformClick();
                }
                Check(form._navTabs[6].Text=="Сводка" && !form._english && File.ReadAllText(form.LanguageFile)=="ru","Russian restored");
                Render(form,Path.Combine(root,"home.png"));
                var hero=form._welcome;
                var area=hero.wordBounds;
                var originalStart=hero.BeginCheck.Bounds;
                Check(area.Left>0 && area.Right<hero.Width && area.Bottom<originalStart.Top,"headline fits above Start");
                hero.UpdateWord(new Point(area.Left+area.Width/2,area.Top+area.Height/2),2000,500);
                using(var portrait=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(portrait,new Rectangle(Point.Empty,form.Size));
                    portrait.Save(Path.Combine(root,"title-hover.png"),ImageFormat.Png);
                }
                Check(hero.BeginCheck.Bounds==originalStart && !form._scanning,"headline hover leaves Start in place");
                hero.UpdateWord(new Point(-1,-1),3000,600);
                var start=form._welcome.BeginCheck;
                Check(start.Visible && !form._btnScan.Visible && start.Chrome && start.Text.Contains("Start"),"chrome Start button");
                using(var still=new Bitmap(start.Width,start.Height))
                using(var next=new Bitmap(start.Width,start.Height)) {
                    start.DrawToBitmap(still,start.ClientRectangle);
                    for(int i=0;i<24;i++) start.Roll();
                    start.DrawToBitmap(next,start.ClientRectangle);
                    int delta=0;
                    for(int x=0;x<start.Width;x++) for(int y=0;y<start.Height;y++) if(still.GetPixel(x,y)!=next.GetPixel(x,y)) delta++;
                    Check(delta>100 && still.GetPixel(70,20)==next.GetPixel(70,20),"animated ring with stable label");
                }
                form.Size=new Size(1240,805);
                Render(form,Path.Combine(root,"large.png"));
                var view=form._welcome;
                using(var a=new Bitmap(view.Width,view.Height))
                using(var b=new Bitmap(view.Width,view.Height)) {
                    view.DrawToBitmap(a,view.ClientRectangle);
                    Thread.Sleep(145);
                    view.Step();
                    view.DrawToBitmap(b,view.ClientRectangle);
                    int moved=0;
                    for(int x=0;x<view.Width;x+=3) for(int y=view.Height*2/3;y<view.Height;y+=3)
                        if(a.GetPixel(x,y)!=b.GetPixel(x,y)) moved++;
                    Check(moved>30,"white highlights move independently of button");
                }
                form._scanning=true;
                form.UpdateWelcome();
                Check(!start.Visible && form._btnScan.Visible && view.Busy,"header stop control while busy");
                Render(form,Path.Combine(root,"blackBusy.png"));
                form._scanning=false;
                form.UpdateWelcome();
                Check(form._animationTimer.Enabled && form.Text=="NeurasCheck","visible animation and application title");
                form.Hide();
                Check(!form._animationTimer.Enabled,"hidden window timer paused");
                form.Show();
                Check(form._animationTimer.Enabled,"automatic animation resume");
                form.Size=form.MinimumSize;
                foreach(int i in new[]{1,2,3,4,5,6,0})
                {
                    form.ChangeTheme(i);
                    var p=Palette.All[i];
                    Check(form.BackColor==p.Main && form._header.BackColor==p.Header && form._navTabs[0].FillColor==p.Selected
                        && form._welcome.BackColor==p.Panel && form._brRowEven.Color==p.List && form._btnScan.FillColor==p.Accent
                        && form._progress.TrackColor==p.Field && form._txtTableSearch.BackColor==p.List && Palette.Read(prefs)==i,
                        "palette "+i);
                    Check(!form._btnScan.Visible && start.Visible,"one Start control "+i);
                    Render(form,Path.Combine(root,"theme"+i+".png"));
                    using(var sample=new Bitmap(view.Width,view.Height))
                    using(var later=new Bitmap(view.Width,view.Height)) {
                        view.DrawToBitmap(sample,view.ClientRectangle);
                        Thread.Sleep(108);
                        view.Step();
                        view.DrawToBitmap(later,view.ClientRectangle);
                        int motion=0;
                        for(int x=0;x<view.Width;x+=4) for(int y=view.Height*2/3;y<view.Height;y+=4)
                            if(sample.GetPixel(x,y)!=later.GetPixel(x,y)) motion++;
                        Check(motion>10,"animated themed lines "+i);
                    }
                    if(i==5) {
                        Check(p.IsLight && p.Panel.ToArgb()==Color.White.ToArgb() && form._navTabs[0].ForeColor==Palette.Current.Light
                           && form._navTabs[1].ForeColor==p.Muted && form._rtbReport.ForeColor==p.Text,"white surfaces and contrasting text");
                        Render(form,Path.Combine(root,"white.png"));
                        form.Size=new Size(1240,805);
                        Render(form,Path.Combine(root,"whiteLarge.png"));
                        form.Size=form.MinimumSize;
                        using(var dlg=form.SettingsDialog()) {
                            Check(dlg.ForeColor==p.Text && dlg.Controls["save"].ForeColor==Color.White,"white dialog theme");
                            Render(dlg,Path.Combine(root,"whiteSetup.png"));
                        }
                    }
                    if(i==2) {
                        Render(form,Path.Combine(root,"mint.png"));
                        using(var dlg=form.SettingsDialog()) {
                            Check(dlg.BackColor==p.Main && dlg.Controls["save"].BackColor==p.Accent,"dialog theme");
                            Render(dlg,Path.Combine(root,"setupMint.png"));
                        }
                    }
                }
                int navYBefore = form._navTabs[0].PointToScreen(Point.Empty).Y;
                float lampBefore = form._lampX;
                form.AnimateTab(6);
                Check(form._pageSlide!=null && form._pageSlide.Bounds==form._auxPage.Bounds,"page overlay fits content");
                var firstSlide=form._pageSlide;
                Check(Math.Abs(form._lampX - lampBefore) < 0.01f, "lamp starts smoothly without instant jump");
                Check(form._navTabs[6].PointToScreen(Point.Empty).Y == navYBefore, "nav rail pinned during tab switch");
                Thread.Sleep((int)SlideMs+10); form.StepLamp(false);
                Check(firstSlide.IsDisposed && form._pageSlide==null,"frames released after slide");
                Check(Math.Abs(form._navTabs[6].Lamp-form._navTabs[6].Width/2f)<1,"animated lamp follows active tab");
                form.Size = new Size(1120, 740);
                Application.DoEvents();
                form.SwitchTab(0);
                Application.DoEvents();
                Check(form._tablePage.Width == form.ClientSize.Width && form._navTabs[0].PointToScreen(Point.Empty).Y == navYBefore, "resize on aux tab syncs table page");
                form.Size = form.MinimumSize;
                Application.DoEvents();
                form.SwitchTab(6);
                Thread.Sleep((int)SlideMs+10); form.StepLamp(false);
                form._progress.Value=91;
                for(int i=0;i<60;i++) form._progress.Step();
                Check(form._progress.Value==91,"animated progress");
                form.SwitchTab(5);
                form.SelectToolMode(2);
                Render(form,Path.Combine(root,"tools.png"));
                Check(form._lvTools.Columns.Cast<ColumnHeader>().Sum(c=>c.Width)<=form._lvTools.ClientSize.Width,"tools fit at minimum width");
                Check(form._btnOpenExternalEverything.Right<=form._btnOpenExternalEverything.Parent.ClientSize.Width,"rightmost action visible");
                Check(form._settings.Right<=form._header.ClientSize.Width-22 && form._settings.Left>form._header.Controls.OfType<Label>().Single().Right+8 && form._settings.Right<=form._header.ClientSize.Width,"header spacing");
                Check(form._avatar!=null && form._avatar.Visible,"embedded avatar");
                form.SwitchTab(0);
                form.ChangeTheme(5);
                form.ResetReview();
                form._lastReport=r;
                form.PopulateResults(r);
                Check(form._rtbReport.Text.Contains(r.CaseId) && form._rtbReport.Text.Contains(r.SummaryStatus),"report consistency");
                Check(form._activeTab==6 && !form._dashboard.Visible && form._summaryPanel.Visible && !form._lvFindings.Visible
                    && forbidden.All(x=>!form._rtbReport.Text.Contains(x)),"summary first without local details");
                Render(form,Path.Combine(root,"summary.png"));
                Check(form._welcome.BackgroundBytes==0,"hidden background released");
                form.SwitchTab(0);
                Check(form._findings.Show(r,"",true)==3 && form._lvFindings.VirtualListSize==3,"review-only filter");
                form.RefreshActiveTableFilter();
                form.ChangeTheme(1);
                Check(form._btnOnlySusp.Text.StartsWith("Подозрительные") && form._lvFindings.Items[0].Text=="Подозрительно","suspicious labels");
                Check(!form._header.Controls.Cast<Control>().Any(c=>c.Text=="Копировать сводку" || c.Text=="Сводка TXT"),"clean report header");
                Render(form,Path.Combine(root,"main.png"));
                Check(!form._navTabs[2].Enabled,"unscanned section disabled");
                Check(form._lvMods.VirtualMode && form._lvMods.VirtualListSize==0 && form._lvFindings.VirtualListSize==6,"lazy tabs");
                form._lvFindings.Items[0].Selected=true;
                Check(form._lvFindings.SelectedIndices.Count==1 && form._lvFindings.Items[0].Tag as string==form._findings.At(0).TargetPath,"virtual selection and row action");
                form.ChangeTheme(5);
                Check(Palette.Current.RowColor(form._lvFindings.Items[0].ForeColor)==Palette.Current.Warn
                    && form._lvFindings.ContextMenuStrip.Items[0].ForeColor==Palette.Current.Text
                    && form._lvFindings.SelectedIndices.Count==1,"recolor cached report, menu and preserve selection");
                Render(form,Path.Combine(root,"whiteResults.png"));
                form.SetReviewFilter(true);
                Check(form._lvFindings.VirtualListSize==3 && form._lvFindings.SelectedIndices.Count==0,"filter clears stale selection");
                form.SetReviewFilter(false);
                var fake=new ScanReport { Options=new ReviewOptions { FolderOnly=false }, Completed=true };
                fake.DiskHits.Add(new DiskHitEntry{ Type="fixture",Name="item",Path="fakeA",Level=Severity.Critical });
                fake.BrowserHits.Add(new BrowserHitEntry{ Browser="fixture",Keyword="sample",Url="example.invalid" });
                fake.LoadedDlls.Add(new LoadedDllEntry{ Status="fixture",Name="sample",Path="fakeB" });
                form.ResetReview();
                form._lastReport=fake;
                form.PopulateResults(fake);
                form.SwitchTab(1);
                Check((string)form._lvDiskHits.Items[0].Tag=="fakeA","synthetic file row");
                form.SwitchTab(2);
                Check(form._lvBrowser.Items[0].SubItems[2].Text=="example.invalid","synthetic browser row");
                form.SwitchTab(3);
                Check((string)form._lvDlls.Items[0].Tag=="fakeB","synthetic module row");
                var bulk=new ScanReport { Options=new ReviewOptions(), Completed=true };
                for(int i=24999;i>=0;i--)
                    bulk.Mods.Add(new ModEntry { FileName="Example"+i.ToString("D5")+".jar",Status="TEST",FullPath="fixture"+i });
                form.ResetReview();
                form._lastReport=bulk;
                System.Threading.Tasks.Task.Run(()=>bulk.OrderedMods()).Wait();
                var watch=System.Diagnostics.Stopwatch.StartNew();
                form.PopulateResults(bulk);
                form.SwitchTab(4);
                Application.DoEvents();
                Console.WriteLine("25k initial view ms "+watch.ElapsedMilliseconds);
                Check(form._activeTab==4 && form._lvMods.VirtualListSize==25000 && form._mods.CachedRows<=128,"virtual 25k");
                for(int i=0;i<25000;i+=41) {
                    var item=form._lvMods.Items[i];
                    if((string)item.Tag!="fixture"+i) throw new Exception("Stale row cache");
                }
                Check(form._mods.CachedRows<=128 && form._lvMods.Items[24999].SubItems[1].Text=="Example24999.jar","scroll and bounded cache");
                var first=form._lvMods.Items[0];
                watch.Restart();
                form.AnimateTab(6);
                Console.WriteLine("25k transition preparation ms "+watch.ElapsedMilliseconds);
                var interrupted=form._pageSlide;
                interrupted.Advance(.4f);
                form.AnimateTab(4);
                Check(!interrupted.IsDisposed && form._pageSlide==interrupted && form._activeTab==4,"rapid reversal uses current frame");
                var nextSlide=form._pageSlide;
                using(var picture=new Bitmap(nextSlide.Width,nextSlide.Height)) {
                    var frameWatch=System.Diagnostics.Stopwatch.StartNew();
                    for(int n=0;n<40;n++) {
                        nextSlide.Advance(n/40f);
                        nextSlide.DrawToBitmap(picture,nextSlide.ClientRectangle);
                    }
                    Console.WriteLine("40 transition frames ms "+frameWatch.ElapsedMilliseconds);
                    nextSlide.Advance(.57f);
                    nextSlide.DrawToBitmap(picture,nextSlide.ClientRectangle);
                    picture.Save(Path.Combine(root,"page-slide.png"),ImageFormat.Png);
                }
                form.Width+=12;
                Check(nextSlide.IsDisposed && form._pageSlide==null,"resize releases frames");
                form.Width-=12;
                form.SwitchTab(6);
                form.SwitchTab(4);
                Check(first==form._lvMods.Items[0],"unchanged tab reuses cache");
                form._txtTableSearch.Text="ex";
                form._txtTableSearch.Text="example2499";
                Check(form._searchDelay.Enabled && form._lvMods.VirtualListSize==25000,"typing batches filter");
                watch.Restart();
                form.RefreshActiveTableFilter();
                Console.WriteLine("25k search ms "+watch.ElapsedMilliseconds);
                Check(!form._searchDelay.Enabled && form._lvMods.VirtualListSize==10 && (string)form._lvMods.Items[9].Tag=="fixture24999","search 25k case insensitive");
                form._txtTableSearch.Text="example24998";
                form.RefreshActiveTableFilter();
                Check(form._lvMods.VirtualListSize==1,"narrow search");
                form._txtTableSearch.Text="example2499";
                form.RefreshActiveTableFilter();
                Check(form._lvMods.VirtualListSize==10,"widen search");
                form.ChangeTheme(4);
                Check(form._lvMods.VirtualListSize==10 && form._txtTableSearch.Text=="example2499" && form._navTabs[4].FillColor==Palette.Current.Selected,"theme preserves search");
                form.ChangeTheme(1);
                form._txtTableSearch.Clear();
                Check(form._lvMods.VirtualListSize==25000,"clear filter");
                form.SetReviewFilter(true);
                form.StopStatus("Остановлено","Тест");
                Check(!form._onlySuspicious && !form._navTabs[2].Enabled,"reset clears filter");
                Check(form._lastReport==null && form._lvMods.Items.Count==0 && form._rtbReport.Text=="Остановлено · Тест","reset clears stale export");
                form.ChangeTheme(5);
            }
            using(var again=new MainForm(prefs))
            {
                Check(again.BackColor==Palette.All[5].Main && again._btnScan.FillColor==Palette.All[5].Accent && again._rtbReport.ForeColor==Palette.Current.Text,"white theme on reopening");
                again.ChangeTheme(0);
                Check(again.BackColor==Palette.All[0].Main && again._navTabs[0].ForeColor==Palette.Current.Light && again._welcome.BackColor==Palette.All[0].Panel,"restore dark theme");
            }
            using(var remembered=new MainForm(prefs))
                Check(Palette.Index==0 && remembered.BackColor==Palette.All[0].Main,"saved dark choice overrides white default");
            File.WriteAllText(prefs,"999");
            Check(Palette.Read(prefs)==6,"invalid theme id defaults to black");
            File.WriteAllText(prefs,"bad setting");
            Check(Palette.Read(prefs)==6,"corrupt preference fallback");
            Console.WriteLine("PASS "+assertions);
            Console.WriteLine(root);
            return 0;
        }
    }

    internal static class CheckSuite
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try {
                if(args.Length==3 && args[0]=="--receipt-test") {
                    Uri url;
                    if(!Receipt.Parse(args[1],out url) || url.Host!="127.0.0.1") return 2;
                    var r=new CheatScanner().RunScan(new ReviewOptions { Folder=Path.GetDirectoryName(args[2]), FolderOnly=true },(n,t)=>{},CancellationToken.None);
                    if(r.ReviewCount!=1 || !r.HashSummary.Contains("совпадений — 1")) throw new Exception(r.BuildTextReport());
                    var bytes=Receipt.Bytes(r);
                    File.WriteAllBytes(args[2],bytes);
                    return Receipt.Send(url,bytes) ? 0 : 1;
                }
                return MainForm.RunTestSuite(args);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
