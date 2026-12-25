using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace NeurasSS
{
    internal sealed partial class MainForm
    {
        private static JarReview Archive(string root,string file,params string[] pairs)
        {
            string path=Path.Combine(root,file+".jar");
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
            {
                for(int i=0;i<pairs.Length;i+=2)
                    using(var w=new StreamWriter(zip.CreateEntry(pairs[i]).Open()))
                        w.Write(pairs[i+1]);
            }
            return JarReview.Inspect(path);
        }
        private static void CatalogTests(string root)
        {
            var dir=Directory.CreateDirectory(Path.Combine(root,"fixtures")).FullName;
            Console.WriteLine("Rules "+ModCatalog.Rules.Count+" aliases incl. main names "+ModCatalog.NameCount);
            Check(ModCatalog.Rules.Count==521 && ModCatalog.NameCount==703,"catalog loaded");
            Check(ModCatalog.Rules.All(r=>ModCatalog.Match(r.Name)==r),"all canonical names match");
            Check(ModCatalog.Rules.All(r=>r.Aliases.Split(';').Where(x=>x!="").All(a=>ModCatalog.Match(a)==r)),"all aliases match");
            Console.WriteLine("Binary labels "+Signatures.BinaryLabels.Count);
            foreach(string k in Signatures.BinaryLabels) if(ModCatalog.Match(k)==null) throw new Exception("Missing binary label "+k);
            Check(Signatures.BinaryLabels.All(k=>Signatures.BinaryMatch(k+".dll")==ModCatalog.Match(k).Name && Signatures.BinaryMatch(k+".exe")==ModCatalog.Match(k).Name),"DLL and EXE names");
            Check(Signatures.BinaryMatch("System-DLC-Loader_x64.dll")=="System DLC" && Signatures.BinaryMatch("VapeV4-4.1-x86.dll")=="Vape" && Signatures.BinaryMatch("Raven_B+.exe")=="Raven B","versions and architectures");
            Check(new[]{"imgui","minhook","detours","kiero","gameoverlayrenderer64","Dripstone","Enhanced-Celestials","System","Meteorology","hackathon","jvm","Litematica","InventorySorter","opengl32","vulkan-1","lwjgl","OpenAL","licenseinject","discord_game_sdk","D3DCompiler_47"}.All(k=>Signatures.BinaryMatch(k+".dll")==null),"ordinary DLL negative controls");
            Check(ModCatalog.FileMatch("Meteor_Packet_Fly_Addon-1.21.11").Kind=="A" && ModCatalog.FileMatch("Better-Auto-Totem-fabric-1.21.11").Kind=="S","addon and PvP mod");
            Check(ModCatalog.FileMatch("Litematica-Printer-1.21.11").Kind=="M" && ModCatalog.FileMatch("anti-autototem")==null && ModCatalog.FileMatch("Sodium")==null && ModCatalog.FileMatch("Lithium")==null,"policy and common mods");
            Check(Signatures.MatchCheatFileOrFolderName("Enhanced-Celestials.jar","Enhanced-Celestials.jar")==null &&
                  Signatures.MatchCheatFileOrFolderName("AutoSprint.jar","AutoSprint.jar")==null &&
                  Signatures.MatchCheatFileOrFolderName("Numby-Hack-1.21.jar","Numby-Hack-1.21.jar")=="Numby Hack","JAR name and policy consistency");
            Check(Signatures.BinaryLabels.Count==127 && Signatures.BinaryLabels.All(k=>ModCatalog.Match(k).Kind!="M"),"policy labels excluded from binary list");
            Check(ModCatalog.FileMatch("FABRIC_Meteor-client-1.21.11").Name=="Meteor Client","version and separators");
            Check(ModCatalog.FileMatch("Enhanced-Celestials-1.21.11")==null && ModCatalog.FileMatch("lithium-fabric-1.21.11")==null,"avoid unrelated filenames");
            Check(ModCatalog.FileMatch("Wurst+3").Name=="Wurst Plus Three","plus sign");
            var system=Archive(dir,"renamed","fabric.mod.json","{\"id\":\"system_dlc\",\"name\":\"SystemDLC\"}");
            Check(system.Names=="System DLC" && system.NeedsReview && ModCatalog.FileMatch("system-dlc-1.21.11")!=null,"System DLC JAR name and metadata");
            var fabric=Archive(dir,"sample1","fabric.mod.json","{\"id\":\"meteor-client\",\"name\":\"Meteor Client\"}");
            Check(fabric.Names=="Meteor Client" && fabric.Matches.Count()==1 && fabric.Evidence.Contains("ID") && fabric.Evidence.Contains("название"),"merge evidence for one client");
            var compat=Archive(dir,"sample2","fabric.mod.json","{\"id\":\"test\",\"name\":\"Utility\",\"description\":\"Meteor Client\",\"depends\":{\"wurst\":\"*\"}}");
            Check(!compat.HasMatch,"ignore prose and suggested mods");
            var quilt=Archive(dir,"sample3","quilt.mod.json","{\"quilt_loader\":{\"id\":\"example\",\"metadata\":{\"name\":\"Meteor Rejects\"}}}");
            Check(quilt.Names=="Meteor Rejects","Quilt display name");
            var forge=Archive(dir,"sample4","META-INF/mods.toml","[[mods]]\nmodId = 'example'\n[[dependencies.example]]\nmodId='wurst'\n[[mods]]\nmodId=\"liquidbounce\"");
            Check(forge.Names=="LiquidBounce" && forge.Ids.Count==2,"Forge multiple blocks");
            var neo=Archive(dir,"sample5","META-INF/neoforge.mods.toml","[[mods]]\nmodId=\"example\"\ndisplayName='ThunderHack Recode'\n");
            Check(neo.Names=="ThunderHack","NeoForge");
            var old=Archive(dir,"sample6","mcmod.info","[{\"modid\":\"wurst\"}]");
            Check(old.Names=="Wurst","legacy MC mod list");
            var mf=Archive(dir,"sample7","META-INF/MANIFEST.MF","Manifest-Version: 1.0\r\nImplementation-Title: Liquid\r\n Bounce\r\n");
            Check(mf.Names=="LiquidBounce","manifest title");
            var cls=Archive(dir,"sample8","net/wurstclient/A.class","","net/wurstclient/B.class","","net/wurstclient/C.class","");
            Check(cls.Names=="Wurst","Java package");
            var legal=Archive(dir,"sample9","fabric.mod.json","{\"id\":\"litematica\"}");
            Check(legal.HasMatch && !legal.NeedsReview,"conditional mods as context");
            var bad=Archive(dir,"sample10","fabric.mod.json","{\"id\":");
            Check(bad.Issues.Count>0 && !bad.HasMatch,"malformed metadata");
            var auto=Archive(dir,"sample11","quilt.mod.json","{\"quilt_loader\":{\"id\":\"Auto_Totem\"}}");
            Check(auto.NeedsReview && auto.Names=="AutoTotem","combat module for review");
            var oversized=Archive(dir,"sample12","fabric.mod.json",new string('a',550000));
            Check(oversized.Issues.Count==1,"oversized descriptors");
            var report=new CheatScanner().RunScan(new ReviewOptions{Folder=dir},(n,msg)=>{},CancellationToken.None);
            Check(report.ModsScanned==13 && report.ReviewCount==9 && report.Mods.Any(m=>m.Match!=null && m.Match.Contains("System DLC")) && report.Skipped==2 && report.Mods.Count(m=>m.Status=="ПРАВИЛА")==1,"integration with scan");
            Check(!report.BuildDiscordSummary().Contains("sample") && !report.BuildDiscordSummary().Contains(dir),"private file information stays local");
        }
    }
}
