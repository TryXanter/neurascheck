using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace NeurasSS
{
    // Review only explicitly supplied source. No interpreter, execution, network or process access.
    internal static class PythonReview
    {
        internal const int MaxFiles=32, MaxBytes=2*1024*1024;
        private static readonly Regex NamePattern=new Regex(
            @"^system[ _.-]?dlc(?:[ _-]?(?:client|loader))?(?:[ _-]?v?\d+(?:\.\d+){0,4})?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static readonly Regex Cmd=new Regex(
            @"^\s*(?:py|python|python3)(?:\.exe)?\s+-c\s+(['""])(.*)\1\s*$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        private static bool Named(string text)
        {
            return text.Length<=96 && NamePattern.IsMatch(text.Trim());
        }
        private static bool Module(string text)
        {
            int dot=text.IndexOf('.');
            return Named(dot<0 ? text : text.Substring(0,dot));
        }
        private static bool BrandedHost(string literal)
        {
            if(!literal.StartsWith("https://",StringComparison.OrdinalIgnoreCase) &&
               !literal.StartsWith("http://",StringComparison.OrdinalIgnoreCase)) return false;
            Uri uri;
            if(!Uri.TryCreate(literal,UriKind.Absolute,out uri)) return false;
            var parts=uri.Host.Split('.');
            return parts.Length>=2 && Named(parts[parts.Length-2]);
        }

        private static string Read(string path)
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext!=".py" && ext!=".pyw") return null;
            if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0) return null;
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(file.Length==0 || file.Length>MaxBytes) return null;
                var bytes=new byte[(int)file.Length];
                int n=0;
                while(n<bytes.Length) {
                    int r=file.Read(bytes,n,bytes.Length-n);
                    if(r==0) return null;
                    n+=r;
                }
                if(n>=2 && bytes[0]==255 && bytes[1]==254) return new UnicodeEncoding(false,false,true).GetString(bytes,2,n-2);
                if(n>=2 && bytes[0]==254 && bytes[1]==255) return new UnicodeEncoding(true,false,true).GetString(bytes,2,n-2);
                int start=n>=3 && bytes[0]==239 && bytes[1]==187 && bytes[2]==191 ? 3 : 0;
                return new UTF8Encoding(false,true).GetString(bytes,start,n-start);
            }
        }

        // Tiny lexical pass. Quoted examples, comments and docstrings are not imports.
        private sealed class Evidence
        {
            public int Import, Label, Reference, Mention;
            public bool NamedFile;
            public bool Reviewable { get { return Import>0 || Label>0 || Reference>0; } }
            public string Describe()
            {
                var reasons=new List<string>();
                if(Import>0) reasons.Add("импорт модуля, строка "+Import);
                if(Label>0) reasons.Add("название приложения, строка "+Label);
                if(Reference>0) reasons.Add("название в адресе запроса, строка "+Reference);
                if(Mention>0 && !Reviewable) reasons.Add("текстовая метка, строка "+Mention);
                if(NamedFile) reasons.Add("имя файла");
                return string.Join(" · ",reasons);
            }
        }
        private static Evidence Inspect(string raw,string fileName,CancellationToken stop)
        {
            var hit=new Evidence { NamedFile=Named(Path.GetFileNameWithoutExtension(fileName)) };
            string text=raw.Replace("\r\n","\n").Replace('\r','\n');
            if(text.Length<=32768) {
                Match command=Cmd.Match(text);
                if(command.Success) text=command.Groups[2].Value;
            }
            int line=1;
            string prev="",before="";
            bool inImports=false;
            for(int i=0;i<text.Length;)
            {
                if((i&4095)==0) stop.ThrowIfCancellationRequested();
                char c=text[i++];
                if(c=='#') {
                    while(i<text.Length && text[i]!='\n') i++;
                    continue;
                }
                if(c=='\n' || c==';') {
                    if(c=='\n') line++;
                    prev=before=""; inImports=false;
                    continue;
                }
                if(char.IsWhiteSpace(c)) continue;
                if(c=='\'' || c=='"') {
                    bool triple=i+1<text.Length && text[i]==c && text[i+1]==c;
                    if(triple) i+=2;
                    int start=i, at=line;
                    bool closed=false;
                    while(i<text.Length) {
                        if(text[i]=='\\' && i+1<text.Length) {
                            if(text[i+1]=='\n') line++;
                            i+=2; continue;
                        }
                        if(text[i]=='\n') {
                            if(!triple) break;
                            line++;
                        }
                        if(text[i]==c && (!triple || (i+2<text.Length && text[i+1]==c && text[i+2]==c))) {
                            closed=true; break;
                        }
                        i++;
                    }
                    if(closed && !triple && i-start<=4096) {
                        string literal=text.Substring(start,i-start);
                        if(prev=="(" && (before=="import_module" || before=="__import__") && Module(literal))
                            hit.Import=at;
                        else if(BrandedHost(literal)) {
                            if(prev=="(" && (before=="get" || before=="post" || before=="urlopen" || before=="urlretrieve"))
                                hit.Reference=at;
                            else hit.Mention=at;
                        }
                        else if(Named(literal)) {
                            if((prev=="=" && (before=="client_name" || before=="app_name" || before=="__title__" || before=="clientname"))
                                || (prev=="(" && (before=="title" || before=="setwindowtitle")))
                                hit.Label=at;
                            else hit.Mention=at;
                        }
                    }
                    if(closed) i+=triple ? 3 : 1;
                    before=prev; prev="string";
                    continue;
                }
                string token;
                if(char.IsLetterOrDigit(c) || c=='_') {
                    int start=i-1;
                    while(i<text.Length && (char.IsLetterOrDigit(text[i]) || text[i]=='_')) i++;
                    token=i-start>128 ? "identifier" : text.Substring(start,i-start).ToLowerInvariant();
                    if((prev=="from" || prev=="import" || (inImports && prev==",")) && Named(token)) hit.Import=line;
                    if(token=="import") inImports=true;
                } else token=c.ToString();
                before=prev; prev=token;
            }
            return hit;
        }

        internal static void CheckGameFiles(IEnumerable<string> roots,ScanReport target,CancellationToken stop)
        {
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paths=new List<string>();
            foreach(string root in roots) {
                stop.ThrowIfCancellationRequested();
                try {
                    var dir=new DirectoryInfo(root);
                    if(!seen.Add(dir.FullName.TrimEnd(Path.DirectorySeparatorChar))) continue;
                    bool skip=dir.FullName.StartsWith(@"\\",StringComparison.Ordinal);
                    for(var parent=dir; !skip && parent!=null; parent=parent.Parent)
                        skip=(parent.Attributes & FileAttributes.ReparsePoint)!=0;
                    if(skip) { target.PythonLimited=true; continue; }
                    foreach(string path in Directory.EnumerateFiles(dir.FullName,"*.py*",SearchOption.TopDirectoryOnly)) {
                        stop.ThrowIfCancellationRequested();
                        string ext=Path.GetExtension(path).ToLowerInvariant();
                        if(ext!=".py" && ext!=".pyw") continue;
                        if(paths.Count>=MaxFiles) { target.PythonLimited=true; break; }
                        paths.Add(path);
                    }
                }
                catch(IOException) { target.PythonLimited=true; }
                catch(UnauthorizedAccessException) { target.PythonLimited=true; }
                catch(ArgumentException) { target.PythonLimited=true; }
            }
            if(paths.Count==0) return;
            var result=Run(new ReviewOptions { PythonOnly=true,PythonFiles=paths.ToArray() },(n,msg)=>{},stop);
            target.Findings.AddRange(result.Findings);
            target.PythonTotal=result.PythonTotal;
            target.PythonRead=result.PythonRead;
            target.PythonImports=result.PythonImports;
            target.PythonLabels=result.PythonLabels;
            target.PythonReferences=result.PythonReferences;
            target.PythonHints=result.PythonHints;
        }

        public static ScanReport Run(ReviewOptions options,Action<int,string> progress,CancellationToken stop)
        {
            var timer=Stopwatch.StartNew();
            var files=options.PythonFiles;
            string pasted=options.PythonText;
            options.PythonText=null;
            options.PythonFiles=null;
            bool code=pasted!=null;
            int total=code ? 1 : (files==null ? 0 : files.Length);
            if(total<1 || total>MaxFiles || (code && files!=null))
                throw new ArgumentException("Выберите от 1 до 32 файлов или вставьте код.");
            var report=new ScanReport { Options=options, PythonTotal=total, PythonPasted=code };
            for(int i=0;i<total;i++) {
                stop.ThrowIfCancellationRequested();
                progress(5+90*i/total,"Python · "+(i+1)+" из "+total);
                string path=code ? null : files[i];
                string fileName=code ? "" : Path.GetFileName(path);
                string label=code ? "Вставленный код" : fileName;
                string text=null;
                try { text=code ? pasted : Read(path); }
                catch(IOException) {} catch(UnauthorizedAccessException) {} catch(DecoderFallbackException) {}
                if(string.IsNullOrWhiteSpace(text) || text.IndexOf('\0')>=0 || Encoding.UTF8.GetByteCount(text)>MaxBytes) {
                    report.Add(Severity.Info,Review.PythonError,label,"Не удалось прочитать исходный текст. Проверьте размер и кодировку.");
                    continue;
                }
                Evidence result=Inspect(text,fileName,stop);
                report.PythonRead++;
                if(result.Reviewable || result.NamedFile || result.Mention>0) {
                    report.Add(result.Reviewable ? Severity.Suspicious : Severity.Info,Review.Python,
                        label,"System DLC · "+result.Describe());
                    if(!result.Reviewable) report.PythonHints++;
                    if(result.Import>0) report.PythonImports++;
                    if(result.Label>0) report.PythonLabels++;
                    if(result.Reference>0) report.PythonReferences++;
                }
            }
            stop.ThrowIfCancellationRequested();
            report.ScanDurationSec=timer.Elapsed.TotalSeconds;
            report.Completed=true;
            progress(100,"Проверка Python завершена");
            return report;
        }
    }

    internal sealed partial class ScanReport
    {
        public int PythonRead,PythonTotal,PythonHints,PythonImports,PythonLabels,PythonReferences;
        public bool PythonPasted,PythonLimited;
        private void AppendPython(StringBuilder s)
        {
            s.AppendLine("Прочитано источников — "+PythonRead+" из "+PythonTotal);
            if(PythonRead>0) {
                s.AppendLine("System DLC · импорт — "+PythonImports+"  •  название приложения — "+PythonLabels);
                if(PythonReferences!=0) s.AppendLine("Название в адресе запроса — "+PythonReferences);
                if(PythonHints!=0) s.AppendLine("Только имя файла или текстовая метка — "+PythonHints+" (контекст)");
                if(ReviewCount==0 && PythonHints==0) s.AppendLine("Явных меток System DLC в прочитанном тексте нет.");
            }
            foreach(string issue in Limitations()) s.AppendLine("• "+issue);
            s.AppendLine();
            s.AppendLine("Проверены только явные названия в переданном материале. Код не запускался.");
            s.AppendLine("Совпадение не доказывает запуск клиента. Решение принимает модератор.");
        }
    }
}
