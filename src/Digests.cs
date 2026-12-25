using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Collections.Generic;
namespace NeurasSS {
    internal sealed partial class ScanReport {
        internal Lazy<Dictionary<string,string>> Hashes;
        private string catalogId;
        private bool fallback;
        public ScanReport() {
            Hashes=new Lazy<Dictionary<string,string>>(()=>{
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sha256.txt");
                return SelectCatalog(path,out catalogId,out fallback);
            });
        }
        internal static Dictionary<string,string> SelectCatalog(string path,out string id,out bool recovered) {
            recovered=false;
            if(File.Exists(path)) {
                var external=ReadCatalog(path,out id);
                if(external.Count>0) return external;
                recovered=true;
            }
            return ReadCatalog(null,out id);
        }
        int compared, matches;
        int? finalCount;
        internal void ReleaseCatalog() {
            finalCount=Hashes.Value.Count;
            Hashes=null;
        }
        internal static Dictionary<string,string> ReadCatalog(string path) {
            string ignored;
            return ReadCatalog(path,out ignored);
        }
        static Dictionary<string,string> ReadCatalog(string path,out string id) {
            id=null;
            var data=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            try {
                using(Stream fs=path==null ? typeof(ScanReport).Assembly.GetManifestResourceStream("NeurasCheck.sha256") : File.OpenRead(path))
                using(var input=new StreamReader(fs,new UTF8Encoding(false,true))) {
                    if(fs.Length>2097152) return data;
                    using(var sha=SHA256.Create()) id=BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","");
                    fs.Position=0;
                    string item;
                    while((item=input.ReadLine())!=null) {
                        item=item.Trim();
                        if(item.Length==0 || item.StartsWith("#")) continue;
                        if(item.Length<66 || item.Length>180 || !char.IsWhiteSpace(item[64])) throw new InvalidDataException();
                        for(int i=0;i<64;i++) if(!Uri.IsHexDigit(item[i])) throw new InvalidDataException();
                        string key=item.Substring(0,64);
                        if(data.ContainsKey(key)) throw new InvalidDataException();
                        data.Add(key,item.Substring(65).Trim());
                    }
                }
            } catch(Exception ex) {
                if(ex is OutOfMemoryException) throw;
                data.Clear();
            }
            return data;
        }
        [ThreadStatic] static byte[] hashBuffer;
        internal string CheckDigest(Stream stream,CancellationToken cancel=default(CancellationToken)) {
            string label;
            using(var sha=new SHA256Cng()) {
                cancel.ThrowIfCancellationRequested();
                byte[] block=hashBuffer ?? (hashBuffer=new byte[65536]);
                int read;
                while((read=stream.Read(block,0,block.Length))>0) {
                    cancel.ThrowIfCancellationRequested();
                    sha.TransformBlock(block,0,read,null,0);
                }
                sha.TransformFinalBlock(block,0,0);
                cancel.ThrowIfCancellationRequested();
                string key=BitConverter.ToString(sha.Hash).Replace("-","");
                Interlocked.Increment(ref compared);
                if(!Hashes.Value.TryGetValue(key,out label)) return null;
                Interlocked.Increment(ref matches);
                return label;
            }
        }
        internal string HashSummary {
            get { int count=finalCount ?? Hashes.Value.Count; return count==0 ? "SHA-256 · эталоны не загружены, проверка не выполнена" :
                "SHA-256 · эталонов — "+count+"  •  сверено JAR — "+compared+" из "+ModsScanned+"  •  совпадений — "+matches+Environment.NewLine+"SHA-256 базы · "+catalogId+(fallback ? Environment.NewLine+"Внешняя база пуста или недоступна. Применена встроенная база." : ""); }
        }
    }
}
