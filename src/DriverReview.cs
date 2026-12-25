using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Management;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace NeurasSS {
    internal sealed partial class ScanReport {
        internal readonly DriverReview Drivers=new DriverReview();
    }
    internal sealed class DriverReview {
        internal int running, named, checkedHashes, hashHits, blocked, detected, cheatAlerts;
        internal bool inventoryOk, defenderOk, integrityOk;
        internal int references, skipped;
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Regex CheatTag=new Regex(@"(?:^|[:/!._\-\s])(?:gamehack|gamecheat|minecraftcheat|cheattool)(?=$|[:/!._\-\s])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex SysPath=new Regex(@"(?:^|[\\/])([^\\/:;""\r\n|<>]{1,180}\.sys)(?=$|[;""|\r\n])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal string Summary {
            get {
                return "Драйверы · запущено — "+(inventoryOk ? running.ToString() : "нет полных данных")+
                    "  •  совпадений имени — "+named+Environment.NewLine+
                    (references==0 ? "SHA-256 драйверов · эталоны не загружены" :
                    "SHA-256 драйверов · эталонов — "+references+"  •  сверено — "+checkedHashes+"  •  совпадений — "+hashHits)+
                    Environment.NewLine+"За 24 ч · Defender (.sys) — "+(defenderOk ? detected.ToString() : "неполно")+
                    "  •  игровых меток — "+(defenderOk ? cheatAlerts.ToString() : "неполно")+"  •  блокировок Windows (.sys) — "+(integrityOk ? blocked.ToString() : "неполно");
            }
        }
        internal void Limitations(List<string> issues) {
            if(!inventoryOk) issues.Add("Список запущенных драйверов недоступен или неполон.");
            if(!defenderOk) issues.Add("Журнал Defender недоступен или прочитан частично.");
            if(!integrityOk) issues.Add("Журнал контроля целостности Windows недоступен или прочитан частично.");
            if(skipped>0) issues.Add("Не удалось проверить драйверы — "+skipped);
        }
        internal static string LocalPath(string raw) {
            if(String.IsNullOrWhiteSpace(raw)) return null;
            string p=raw.Trim().Trim('"');
            if(p.StartsWith(@"\??\",StringComparison.Ordinal)) p=p.Substring(4);
            string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach(string prefix in new[]{@"\SystemRoot\",@"%SystemRoot%\",@"%windir%\"})
                if(p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) p=win+@"\"+p.Substring(prefix.Length);
            if(p.StartsWith(@"system32\",StringComparison.OrdinalIgnoreCase)) p=win+@"\"+p;
            if(!Regex.IsMatch(p,@"^[A-Za-z]:\\[^:<>""|?*]+\.sys$",RegexOptions.IgnoreCase) || p.Contains("..") || p.Contains("/")) return null;
            return p;
        }
        internal static string HashLocal(string file,CancellationToken stop) {
            if(file==null || new DriveInfo(file.Substring(0,3)).DriveType!=DriveType.Fixed) return null;
            for(string path=file;path!=null;path=Path.GetDirectoryName(path))
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return null;
            using(var stream=File.OpenRead(file))
            using(var sha=new SHA256Cng()) {
                if(stream.Length==0 || stream.Length>64L*1024*1024) return null;
                stop.ThrowIfCancellationRequested();
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
            }
        }
        internal void Active(ScanReport report,string service,string file,string label) {
            running++;
            string stem=String.IsNullOrEmpty(file) ? "" : Path.GetFileNameWithoutExtension(file);
            string matched=Signatures.BinaryMatch(stem) ?? Signatures.BinaryMatch(service);
            if(label==null && matched==null) return;
            if(matched!=null) named++;
            if(label!=null) hashHits++;
            report.Add(Severity.Suspicious,Review.Drivers,label!=null ? "Совпадение SHA-256 драйвера" : "Похожее имя активного драйвера",
                "Служба: "+service+" • Файл: "+Path.GetFileName(file ?? "")+" • "+(label ?? matched)+
                (label==null ? " • Только имя, требуется ручная проверка." : " • Совпадение файла на диске с локальным эталоном."));
        }
        internal void Run(ScanReport report,CancellationToken stop) {
            stop.ThrowIfCancellationRequested();
            var db=ScanReport.ReadCatalog(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"driver-sha256.txt"));
            references=db.Count;
            var timer=Stopwatch.StartNew();
            try {
                var options=new System.Management.EnumerationOptions { ReturnImmediately=true,Rewindable=false,Timeout=TimeSpan.FromSeconds(3) };
                using(var query=new ManagementObjectSearcher(@"root\cimv2","SELECT Name, PathName FROM Win32_SystemDriver WHERE State='Running'",options))
                using(var results=query.Get()) {
                    bool complete=true;
                    foreach(ManagementObject row in results) using(row) {
                        stop.ThrowIfCancellationRequested();
                        if(running>=1024 || timer.ElapsedMilliseconds>8000) { complete=false; break; }
                        string file=LocalPath(row["PathName"] as string);
                        string label=null;
                        if(references>0) {
                            string digest=null;
                            try { digest=HashLocal(file,stop); }
                            catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
                            if(digest==null) skipped++;
                            else { checkedHashes++; db.TryGetValue(digest,out label); }
                        }
                        Active(report,row["Name"] as string,file,label);
                    }
                    inventoryOk=complete && running>0;
                }
            } catch(OperationCanceledException) { throw; }
            catch(Exception e) { if(e is OutOfMemoryException) throw; }
            defenderOk=ReadLog(report,"Microsoft-Windows-Windows Defender/Operational",1116,stop);
            integrityOk=ReadLog(report,"Microsoft-Windows-CodeIntegrity/Operational",3077,stop);
        }
        bool ReadLog(ScanReport report,string channel,int id,CancellationToken stop) {
            stop.ThrowIfCancellationRequested();
            try {
                var query=new EventLogQuery(channel,PathType.LogName,"*[System[EventID="+id+" and TimeCreated[timediff(@SystemTime) >= 0 and timediff(@SystemTime) <= 86400000]]]");
                query.ReverseDirection=true;
                var clock=Stopwatch.StartNew();
                using(var config=new EventLogConfiguration(channel)) if(!config.IsEnabled) return false;
                bool understood=true;
                using(var reader=new EventLogReader(query)) {
                    for(int i=0;i<=256;i++) {
                        stop.ThrowIfCancellationRequested();
                        if(clock.ElapsedMilliseconds>2500) return false;
                        using(var ev=reader.ReadEvent()) {
                            if(ev==null) return understood;
                            if(i==256) return false;
                            try { ParseEvent(report,id,ev.ToXml()); }
                            catch(InvalidDataException) { understood=false; }
                            catch(XmlException) { understood=false; }
                        }
                    }
                }
            } catch(OperationCanceledException) { throw; }
            catch(Exception e) { if(e is OutOfMemoryException) throw; }
            return false;
        }
        internal void ParseEvent(ScanReport report,int id,string xml) {
            if(id!=1116 && id!=3077) return;
            string path="",threat="";
            using(var reader=XmlReader.Create(new StringReader(xml),new XmlReaderSettings {
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=262144 })) {
                while(reader.Read()) {
                    if(reader.NodeType!=XmlNodeType.Element || reader.LocalName!="Data") continue;
                    string key=reader.GetAttribute("Name");
                    if(key=="Threat Name") threat=reader.ReadString();
                    if((id==1116 && key=="Path") || (id==3077 && (key=="FileName" || key=="File Name"))) path=reader.ReadString();
                }
            }
            if(String.IsNullOrWhiteSpace(path)) throw new InvalidDataException("Нет поля пути события.");
            foreach(Match m in SysPath.Matches(path)) {
                string file=m.Groups[1].Value;
                bool game=id==1116 && CheatTag.IsMatch(threat);
                if(!seen.Add(id+"|"+game+"|"+file)) continue;
                if(id==3077) blocked++; else detected++;
                if(game) cheatAlerts++;
                report.Add(game ? Severity.Suspicious : Severity.Info,Review.Drivers,
                    id==3077 ? "Windows заблокировала файл .sys" : game ? "Defender · игровая метка у .sys" : "Defender · обнаружение .sys",
                    file+" • Событие "+id+" за последние 24 ч. "+(id==3077 ? "Блокировка не доказывает запуск." : "Обнаружение не доказывает связь с Minecraft."));
            }
        }
    }
}
