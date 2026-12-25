using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Reflection;

namespace NeurasSS
{
    internal sealed class ModRule
    {
        public string Kind, Name, Aliases, Roots;
        public string Label { get { return Kind=="C" ? "Клиент" : Kind=="A" ? "Дополнение" : Kind=="S" ? "Подозрительный мод" : "По правилам сервера"; } }
    }

    internal static class ModCatalog
    {
        public static readonly List<ModRule> Rules=new List<ModRule>();
        private static readonly Dictionary<string,ModRule> Names=new Dictionary<string,ModRule>();
        internal static readonly Dictionary<string,ModRule> Roots=new Dictionary<string,ModRule>(StringComparer.OrdinalIgnoreCase);
        static ModCatalog()
        {
            using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("NeurasCheck.rules"))
            using(var reader=new StreamReader(src,Encoding.UTF8))
            {
                string line;
                while((line=reader.ReadLine())!=null)
                {
                    if(line.StartsWith("#") || String.IsNullOrWhiteSpace(line)) continue;
                    string[] f=line.Split('|');
                    if(f.Length!=4 || !new[]{"C","A","S","M"}.Contains(f[0])) throw new InvalidDataException("Строка справочника");
                    var rule=new ModRule{Kind=f[0],Name=f[1],Aliases=f[2],Roots=f[3]};
                    foreach(var alias in (f[1]+";"+f[2]).Split(';'))
                    {
                        string key=Key(alias);
                        if(key=="") continue;
                        if(Names.ContainsKey(key) && Names[key]!=rule) throw new InvalidDataException("Повтор в справочнике "+key);
                        Names[key]=rule;
                    }
                    foreach(string root in f[3].Split(';')) if(root.Length>0) Roots.Add(root,rule);
                    Rules.Add(rule);
                }
            }
        }
        public static int NameCount { get { return Names.Count; } }
        public static string Key(string value)
        {
            if(String.IsNullOrWhiteSpace(value) || value.Length>256) return "";
            return Regex.Replace(value.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Replace("+","plus"),@"[\s_.\-]+","");
        }
        public static ModRule Match(string text)
        {
            ModRule r;
            return Names.TryGetValue(Key(text),out r) ? r : null;
        }
        public static ModRule FileMatch(string name)
        {
            if (name.Length>240) return null;
            var exact=Match(name);
            if(exact!=null) return exact;
            var parts=Regex.Split(name.ToLowerInvariant(),@"[\s_\-]+").Where(s=>s!="").ToList();
            while(parts.Count>1 && Suffix(parts[0])) parts.RemoveAt(0);
            while(parts.Count>1 && Suffix(parts[parts.Count-1]))
            {
                var r=Match(String.Join("-",parts));
                if(r!=null) return r;
                parts.RemoveAt(parts.Count-1);
            }
            return Match(String.Join("-",parts));
        }
        private static bool Suffix(string s)
        {
            return Regex.IsMatch(s,@"^(fabric|neoforge|forge|quilt|beta|alpha|release|dev|snapshot|universal|all|final|stable|(?:v|mc|build|rc)?\d[\d.]*[a-z]?(?:\+[\w.]+)?|\(\d+\))$");
        }
    }

    [DataContract]
    internal class Descriptor
    {
        [DataMember] public string id { get; set; }
        [DataMember] public string modid { get; set; }
        [DataMember] public string name { get; set; }
        [DataMember] public Descriptor quilt_loader { get; set; }
        [DataMember] public Descriptor metadata { get; set; }
        [DataMember] public Descriptor[] modList { get; set; }
    }

    internal sealed class JarReview
    {
        public readonly List<string> Ids=new List<string>();
        public readonly List<string> Issues=new List<string>();
        private readonly Dictionary<ModRule,HashSet<string>> matches=new Dictionary<ModRule,HashSet<string>>();
        public IEnumerable<ModRule> Matches { get { return matches.Keys.OrderBy(x=>x.Kind=="M").ThenBy(x=>x.Name); } }
        public bool NeedsReview { get { return matches.Keys.Any(x=>x.Kind!="M"); } }
        public bool HasMatch { get { return matches.Count>0; } }
        public string Names { get { return string.Join(", ",Matches.Select(r=>r.Name)); } }
        public string Evidence { get { return string.Join("  •  ", Matches.Select(r=>r.Name+" — "+string.Join(", ",matches[r].OrderBy(s=>s)))); } }
        private void Note(ModRule rule,string reason)
        {
            if(rule==null) return;
            if(!matches.ContainsKey(rule)) matches.Add(rule,new HashSet<string>());
            matches[rule].Add(reason);
        }
        private void Identity(string id,string name,string source)
        {
            if(!String.IsNullOrWhiteSpace(id) && Regex.IsMatch(id,@"\A[\w.+\-]{1,100}\z") && !Ids.Contains(id)) Ids.Add(id);
            Note(ModCatalog.Match(id),source+" · ID");
            Note(ModCatalog.Match(name),source+" · название");
        }
        private static T Json<T>(string text)
        {
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(text)))
                return (T)new DataContractJsonSerializer(typeof(T),new DataContractJsonSerializerSettings{MaxItemsInObjectGraph=10000}).ReadObject(stream);
        }
        private void Parse(string path,string text)
        {
            if(path=="fabric.mod.json" || path=="quilt.mod.json" || path=="mcmod.info")
            {
                var items=text.TrimStart().StartsWith("[") ? Json<Descriptor[]>(text) : new[]{Json<Descriptor>(text)};
                if(items==null || items.Length==0) throw new InvalidDataException();
                foreach(var root in items)
                {
                    if(root==null) throw new InvalidDataException();
                    foreach(var m in root.modList ?? new[]{root})
                    {
                        var mod=m.quilt_loader ?? m;
                        Identity(mod.id ?? mod.modid,mod.metadata==null ? mod.name : mod.metadata.name,path);
                    }
                }
            }
            else if(path.EndsWith(".toml"))
            {
                bool inside=false;
                string multiline=null;
                foreach(string raw in text.Split('\n'))
                {
                    string line=raw.Trim();
                    if(multiline!=null) { if(line.Contains(multiline)) multiline=null; continue; }
                    if(line.StartsWith("#")) continue;
                    if(line.StartsWith("[")) inside=Regex.IsMatch(line,@"^\[\[\s*mods\s*\]\]\s*(?:#.*)?$");
                    if(!inside) continue;
                    foreach(string quote in new[]{"\"\"\"","'''"})
                    {
                        int start=line.IndexOf(quote,StringComparison.Ordinal);
                        if(start>=0 && line.IndexOf(quote,start+3,StringComparison.Ordinal)<0) multiline=quote;
                    }
                    var match=Regex.Match(line,"^(modId|displayName)\\s*=\\s*['\"]([^'\"]{1,160})['\"]\\s*(?:#.*)?$");
                    if(match.Success)
                    {
                        bool id=match.Groups[1].Value=="modId";
                        Identity(id ? match.Groups[2].Value : null,id ? null : match.Groups[2].Value,path);
                    }
                }
            }
            else
            {
                foreach(string line in text.Replace("\r\n","\n").Replace("\n ","").Split('\n'))
                {
                    if(line.Length==0) break;
                    int colon=line.IndexOf(':');
                    if(colon<=0) continue;
                    string key=line.Substring(0,colon).Trim().ToLowerInvariant();
                    if(key=="implementation-title" || key=="specification-title" || key=="automatic-module-name")
                        Note(ModCatalog.Match(line.Substring(colon+1).Trim()),"MANIFEST · "+key);
                }
            }
        }

        private static string BoundedRead(ZipArchiveEntry entry)
        {
            const int limit=512*1024;
            if(entry.Length>limit) throw new InvalidDataException();
            using(var stream=entry.Open())
            using(var result=new MemoryStream())
            {
                byte[] buffer=new byte[4096];
                int n;
                while((n=stream.Read(buffer,0,buffer.Length))>0)
                {
                    if(result.Length+n>limit) throw new InvalidDataException();
                    result.Write(buffer,0,n);
                }
                return new UTF8Encoding(false,true).GetString(result.ToArray()).TrimStart('\uFEFF');
            }
        }
        public static JarReview Inspect(string path)
        {
            var review=new JarReview();
            review.Note(ModCatalog.FileMatch(Path.GetFileNameWithoutExtension(path)),"имя файла");
            using(var zip=ZipFile.OpenRead(path))
            {
                var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
                    "fabric.mod.json","quilt.mod.json","mcmod.info","META-INF/mods.toml","META-INF/neoforge.mods.toml","META-INF/MANIFEST.MF" };
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var classes=new Dictionary<ModRule,HashSet<string>>();
                foreach(var entry in zip.Entries)
                {
                    string p=entry.FullName.Replace('\\','/');
                    if(known.Contains(p))
                    {
                        if(!seen.Add(p)) { if(!review.Issues.Contains(p)) review.Issues.Add(p); continue; }
                        try { review.Parse(p.ToLowerInvariant(),BoundedRead(entry)); }
                        catch(Exception ex)
                        {
                            if(ex is OutOfMemoryException) throw;
                            review.Issues.Add(p);
                        }
                    }
                    else if(p.EndsWith(".class",StringComparison.Ordinal) && p.Length<=500 && !p.Contains("/compat/") && !p.Contains("/integration/"))
                    {
                        int slash=-1;
                        for(int depth=0;depth<5;depth++)
                        {
                            slash=p.IndexOf('/',slash+1);
                            if(slash<0) break;
                            ModRule rule;
                            if(!ModCatalog.Roots.TryGetValue(p.Substring(0,slash),out rule)) continue;
                            if(!classes.ContainsKey(rule)) classes[rule]=new HashSet<string>();
                            if(classes[rule].Count<3) classes[rule].Add(p);
                            break;
                        }
                    }
                }
                foreach(var pair in classes) if(pair.Value.Count>=3) review.Note(pair.Key,"структура пакетов Java");
            }
            return review;
        }
    }
}
