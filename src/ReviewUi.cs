using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CancelSource = System.Threading.CancellationTokenSource;

namespace NeurasSS
{
    internal sealed partial class MainForm
    {
        private const string StartLabel="Start";
        private CancelSource _stop;
        private bool _toolRunning;

        private static Button ButtonAt(string caption, int left, int top, int width, bool primary=false)
        {
            var b=new DialogPill { Primary=primary,
                Text=caption, Location=new Point(left,top), Size=new Size(width,35),
                ForeColor=primary ? Color.White : TextPrimary, BackColor=primary ? Palette.Current.Accent : Palette.Current.Raised,
                Cursor=Cursors.Hand, FlatStyle=FlatStyle.Flat, UseVisualStyleBackColor=false,
                Font=new Font("Segoe UI",9f,FontStyle.Bold)
            };
            b.FlatAppearance.BorderSize=0;
            return b;
        }

        private static TextBox EntryAt(int left, int top, int width)
        {
            return new TextBox { Left=left, Top=top, Width=width, Font=new Font("Segoe UI",11f),
                BorderStyle=BorderStyle.FixedSingle, BackColor=Palette.Current.Field, ForeColor=TextPrimary };
        }

        private static Label Caption(string text, int left, int top, int width, int height, bool heading=false)
        {
            return new Label { Text=text, ForeColor=heading ? TextPrimary : TextSecondary, UseMnemonic=false,
                Left=left, Top=top, Width=width, Height=height, AutoEllipsis=true,
                Font=new Font("Segoe UI",heading ? 13f : 9.5f,heading ? FontStyle.Bold : FontStyle.Regular) };
        }

        private static Form Dialog(string title, int width, int height)
        {
            var dialog=new Form { Text=title, ClientSize=new Size(width,height), FormBorderStyle=FormBorderStyle.FixedDialog,
                BackColor=BgMain, ForeColor=TextPrimary, Font=new Font("Segoe UI",9.5f), StartPosition=FormStartPosition.CenterParent,
                MaximizeBox=false, MinimizeBox=false, ShowInTaskbar=false, AutoScroll=true, AutoScaleMode=AutoScaleMode.None };
            dialog.HandleCreated+=(s,e)=>Win32Native.ApplyWindowTheme(dialog.Handle,BgHeader,!Palette.Current.IsLight);
            return dialog;
        }

        private void Details(string title,string body)
        {
            using (var dlg=Dialog(title,680,416))
            {
                var text=new RichTextBox { ReadOnly=true,DetectUrls=false,Text=body,BackColor=BgCard,ForeColor=TextPrimary,
                    Font=new Font("Segoe UI",10.5f),BorderStyle=BorderStyle.None,Location=new Point(24,24),Size=new Size(632,312) };
                var close=ButtonAt(T("Закрыть"),526,357,130);
                close.DialogResult=DialogResult.OK;
                dlg.AcceptButton=close;
                dlg.CancelButton=close;
                dlg.Controls.AddRange(new Control[]{text,close});
                dlg.ShowDialog(this);
            }
        }

        private void ViewSelectedFinding()
        {
            if (_lvFindings.SelectedIndices.Count==0) return;
            int index=_lvFindings.SelectedIndices[0];
            if (index<0 || index>=_lvFindings.VirtualListSize) return;
            var f=_findings.At(index);
            Details(Review.Group(f),Review.Heading(f)+"\r\n\r\n"+Review.Explain(f)+"\r\n\r\nЛокальные сведения\r\n"+f.Details);
        }

        private void ResetReview()
        {
            _lastReport=null;
            ClearTables();
            SetReviewFilter(false);
            for(int i=1;i<=3;i++) _navTabs[i].Enabled=true;
            _lvTools.Items.Clear();
            var labels=new[]{T("Находки"),T("EXE и ПК"),T("Браузер"),"DLL",T("Моды")};
            for (int i=0;i<labels.Length;i++) _navTabs[i].Text=labels[i];
            _lblTimeBoot.Text=_lblTimeMc.Text=_lblTimeExp.Text=_lblTimeScan.Text="—";
            _txtTableSearch.Text="";
            _lblFilterCount.Text="";
            _rtbReport.Clear();
            _summaryHint.Text=T("Результаты остаются на вашем компьютере.");
            SwitchTab(0);
        }

        private bool _stopped;
        private static ReviewOptions ExtendedOptions() { return new ReviewOptions { FolderOnly=false,PythonOnly=false }; }
        private async void StartScan()
        {
            if(_intro!=null) return;
            if (_scanning)
            {
                _stop.Cancel();
                _btnScan.Enabled=false;
                _btnScan.Text=T("Остановка…");
                _lblStatus.Text=T("Ожидание окончания текущего этапа…");
                return;
            }
            if (_toolRunning) { _lblStatus.Text=T("Дождитесь завершения утилиты."); return; }
            var options=ExtendedOptions();
            _stopped=false;
            ResetReview();
            _scanning=true;
            UpdateWelcome();
            _btnScan.Chrome=false;
            _btnScan.Text=T("Остановить");
            _stop=new CancelSource();
            var source=_stop;
            _progress.Value=1;
            _lblStatus.Text=T("Подготовка…");
            try
            {
                IProgress<Tuple<int,string>> progress=new Progress<Tuple<int,string>>(info=>{
                    if (IsDisposed || _stop!=source || source.IsCancellationRequested) return;
                    _progress.Value=info.Item1;
                    _lblStatus.Text=_english ? "Scanning  ·  "+info.Item1+"%" : info.Item2;
                });
                var scanner=new CheatScanner();
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                long nextUpdate=0;
                var result=await Task.Run(()=>{
                    var ready=scanner.RunScan(options,(n,msg)=>{
                        long now=elapsed.ElapsedMilliseconds;
                        if(now<nextUpdate && n<100) return;
                        nextUpdate=now+50;
                        progress.Report(Tuple.Create(n,msg));
                    },source.Token);
                    source.Token.ThrowIfCancellationRequested();
                    if(ready.Mods.Count>=1000) ready.OrderedMods();
                    return ready;
                });
                if (IsDisposed) return;
                source.Token.ThrowIfCancellationRequested();
                _lastReport=result;
                PopulateResults(result);
                _progress.Value=100;
            }
            catch (OperationCanceledException) { if (!IsDisposed) StopStatus(T("Остановлено"),T("Незавершённый результат не сохранён.")); }
            catch (Exception ex) { if (!IsDisposed) StopStatus(T("Проверка неполная"),"Не удалось завершить проверку. "+ex.Message); }
            finally
            {
                _scanning=false;
                _stop=null;
                source.Dispose();
                if (!IsDisposed) { UpdateWelcome(); _btnScan.Chrome=true; _btnScan.Text=StartLabel; _btnScan.Enabled=true; }
            }
        }
        private void StopStatus(string title,string reason)
        {
            ResetReview();
            _progress.Value=0;
            _stopped=true;
            _lblStatus.Text=_rtbReport.Text=T(title)+" · "+T(reason);
            UpdateWelcome();
        }
    }
}
