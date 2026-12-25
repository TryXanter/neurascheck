using System;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace NeurasSS {
    internal static class Receipt {
        public static byte[] Bytes(ScanReport r) { return Encoding.UTF8.GetBytes(r.BuildTextReport()); }
        public static bool Parse(string input,out Uri url) {
            return Uri.TryCreate(input.Trim(),UriKind.Absolute,out url)
                && (url.Scheme=="https" || (url.Scheme=="http" && url.Host=="127.0.0.1"))
                && url.UserInfo=="" && url.Query=="" && url.AbsolutePath=="/v1/redeem"
                && Regex.IsMatch(url.Fragment,@"\A#[0-9a-f]{32}\z");
        }
        public static bool Send(Uri url,byte[] report) {
            string digest;
            using(var sha=SHA256.Create()) digest=BitConverter.ToString(sha.ComputeHash(report)).Replace("-","").ToLowerInvariant();
            var data=Encoding.ASCII.GetBytes(url.Fragment.Substring(1)+"\n"+digest);
            var req=(HttpWebRequest)WebRequest.Create(url.GetLeftPart(UriPartial.Path));
            req.Method="POST"; req.AllowAutoRedirect=false;
            req.Timeout=req.ReadWriteTimeout=8000;
            req.ContentType="text/plain";
            req.ContentLength=data.Length;
            using(var stream=req.GetRequestStream()) stream.Write(data,0,data.Length);
            using(var res=(HttpWebResponse)req.GetResponse()) return res.StatusCode==HttpStatusCode.NoContent;
        }
    }
    internal sealed partial class MainForm {
        private void RegisterSummary() {
            if(_lastReport==null || !_lastReport.Completed) { _summaryHint.Text=T("Сначала завершите проверку."); return; }
            var bytes=Receipt.Bytes(_lastReport);
            using(var dlg=Dialog(T("NeurasCheck  /  Подтверждение TXT"),570,267)) {
                var field=EntryAt(24,62,522);
                field.MaxLength=512;
                var host=Caption(T("Вставьте ссылку с кодом от модератора."),24,100,522,42);
                var note=Caption(T("Сверьте адрес. На сервер уйдут только одноразовый код и SHA-256 сводки. Передайте модератору исходный TXT без правок."),24,147,522,56);
                var send=ButtonAt(T("Подтвердить"),389,211,157,true);
                var close=ButtonAt(T("Закрыть"),254,211,124);
                close.DialogResult=DialogResult.Cancel;
                send.Enabled=false;
                field.TextChanged+=(s,e)=>{
                    Uri u;
                    send.Enabled=Receipt.Parse(field.Text,out u);
                    host.Text=send.Enabled ? T("Сервер  ·  ")+u.GetLeftPart(UriPartial.Authority) : T("Нужна полная ссылка с одноразовым кодом.");
                    send.Enabled=send.Enabled && u.GetLeftPart(UriPartial.Authority).Length<=60;
                };
                bool busy=false;
                dlg.FormClosing+=(s,e)=>{ e.Cancel=busy; };
                send.Click+=async (s,e)=>{
                    Uri u;
                    if(busy || !Receipt.Parse(field.Text,out u)) return;
                    busy=true;
                    send.Enabled=field.Enabled=close.Enabled=false;
                    send.Text=T("Отправка…");
                    bool ok=false;
                    try { ok=await Task.Run(()=>Receipt.Send(u,bytes)); }
                    catch(WebException ex) {
                        using(var res=ex.Response as HttpWebResponse)
                            host.Text=res!=null && (int)res.StatusCode==409 ? T("Код неверный, просрочен или уже использован.") : T("Нет ответа. Уточните у модератора статус кода.");
                    }
                    catch(Exception) { host.Text=T("Не удалось зарегистрировать отчёт."); }
                    finally { busy=false; send.Text=T("Подтвердить"); close.Enabled=true; }
                    if(ok) {
                        _summaryHint.Text=_lblStatus.Text=T("Хеш зарегистрирован. Передайте модератору сохранённый TXT.");
                        dlg.Close();
                    } else { field.Enabled=send.Enabled=true; }
                };
                dlg.Controls.AddRange(new Control[]{Caption(T("Одноразовый код"),24,18,520,36,true),field,host,note,close,send});
                dlg.CancelButton=close;
                dlg.ShowDialog(this);
            }
        }
    }
}
