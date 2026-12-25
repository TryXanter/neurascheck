using System;
using System.IO;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace NeurasSS
{
    internal static class Signatures
    {
        // Known Minecraft cheat clients, loaders, ghost clients & RU/CIS clients (case-insensitive)
        // NOTE: "xray" is intentionally NOT here because xray.exe is a common VPN/proxy tool;
        // Minecraft X-Ray is checked exclusively inside mods/ and resourcepacks/.
        public static readonly string[] CheatKeywords =
        {
            // Popular RU / CIS Minecraft clients & loaders
            "zenithclient", "zenith_client", "zenith-client", "zenith",
            "cortexlegit", "cortexclient", "cortex-legit", "cortex",
            "nursultan", "nurik", "celestial", "expensive", "deadcode",
            "akrien", "excellent", "rockstar", "catlavan", "wexside",
            "richclient", "minced", "evaware", "deltaclient", "delta-client",
            "delta_client", "wildclient", "harukaclient", "thunderhack",
            "dimasik", "monoton", "newcode", "venusclient", "aegisclient",
            "nightclient", "nightware", "exosware", "calipso", "troxill",
            "furiousclient", "expensiveclient", "arbuzclient", "neverlose",
            // Ghost / Injectable clients
            "vape", "vapelite", "vapev4", "slinky", "driplite", "dripclient",
            "doomsday", "prestige", "dreamclient", "koid", "entropy",
            "breezeclient", "whiteout", "icetea", "yukio", "cryptclient",
            "ravenb", "raven+", "phantomclient", "lithiumclient", "augustus",
            "riseclient", "novoline", "grimclient",
            // Fabric / Forge / Standalone hacked clients & combat mods
            "wurst", "meteorclient", "meteordevelopment", "baritone", "liquidbounce",
            "aristois", "impactclient", "rusherhack", "futureclient", "kami-blue",
            "bleachhack", "coffeeclient", "mathax", "boze", "mio-client",
            "shoreline", "konas", "phobos", "salhack", "inertia", "sigmaclient",
            "killaura", "triggerbot", "aimassist", "crystalaura", "autototem",
            "autocrystal", "hitboxes", "reachmod", "velocitymod", "freecam",
            "seedcracker", "chestesp", "playeresp", "wallhack", "espmod",
            "elytraswap", "macekill", "fastcrystal", "anchormacro", "anchor-macro",
            "marlowcrystal", "cw-crystal", "walksy", "francium", "virginsclient",
            "argonclient", "kryptonclient", "donutclient", "glacierclient"
        };

        // Exact-word / boundary keywords (avoid matching random words like "deltachat" or "dripstone",
        // while catching "Delta.exe", "Delta Client", "Drip.exe", "Sigma.exe")
        public static readonly string[] ExactNameCheatTokens =
        {
            "delta", "drip", "sigma", "zenith", "cortex", "vape", "slinky", "nursultan",
            "celestial", "expensive", "catlavan", "rockstar", "excellent",
            "akrien", "deadcode", "wexside", "minced", "evaware", "doomsday",
            "wurst", "meteor", "baritone", "aristois", "thunderhack", "liquidbounce",
            "prestige", "koid", "entropy", "hitbox", "hitboxes"
        };

        // Minecraft-only keywords (checked ONLY inside mods/ and resourcepacks/)
        public static readonly string[] MinecraftOnlyKeywords =
        {
            "xray", "x-ray", "x_ray", "orefinder", "fullbright", "freecam",
            "hitbox", "hitboxes", "killaura", "triggerbot", "aimassist",
            "autototem", "crystalaura", "seedcracker", "chestesp", "playeresp"
        };

        // JAR-specific names and aliases live in the embedded rules.txt catalog.

        // High-precision strings for Self-Destruct Memory Scanner inside javaw.exe & PE binary body scan
        // (zero false positives on vanilla/Lunar/Forge/Fabric JVM memory)
        public static readonly string[] MemoryCheatStrings =
        {
            "vape.gg", "vapeclient", "vapelite", "slinky.gg", "slinkyclient",
            "cortexlegit", "cortexclient", "cortex.gg", "cortex.fun",
            "doomsdayclient", "nursultan.fun", "nursultan.cc", "nursultanclient",
            "zenithclient", "zenith-launcher", "zenith.su", "celestialclient",
            "celestial.pub", "expensiveclient", "expensive.su", "catlavan",
            "thunderhack", "liquidbounce", "meteorclient", "meteordevelopment",
            "wurstclient", "aristois", "rusherhack", "futureclient", "akrien",
            "wexside", "deadcode", "evaware", "deltaclient", "prestigeclient",
            "koidclient", "entropy.club", "whiteout.lol", "killaura",
            "crystalaura", "triggerbot", "aimassist", "autoclicker",
            "opautoclicker", "marlowcrystal", "walksy"
        };

        // Known external cheat / injector / autoclicker / macro tools
        public static readonly string[] SuspiciousProcesses =
        {
            "vape", "slinky", "doomsday", "prestige", "entropy", "koid",
            "zenith", "nursultan", "celestial", "expensive", "catlavan",
            "akrien", "deadcode", "wexside", "evaware", "rockstar",
            "xenos", "extremeinjector", "ghinjector", "dllinjector",
            "processhacker", "systeminformer", "cheatengine", "artmoney",
            "opautoclicker", "gsautoclicker", "autoclicker", "murgee",
            "speedautoclicker", "fastclicker", "tinytask", "autohotkey",
            "macrogamer", "keyran", "botmek"
        };

        // A filename is a review hint, not a file fingerprint. No generic hook/library substrings.
        internal static readonly HashSet<string> BinaryLabels=new HashSet<string>(StringComparer.Ordinal) {
            "doomsday","koid","systemdlc","systemdlcclient","systemdlcloader","vape","vapelite","vapeclient","vapev2","vapev3","vapev4",
            "slinky","slinkyclient","driplite","dripclient","dripxclient","whiteoutclient","dreamclient","koidclient",
            "breezeclient","cryptclient","phantomclient","prestigeclient","entropyclient","yukioclient","iceteaclient",
            "itami","itamiclient","yagamiclient","foodbyte","juulclient","explicitclient","mynoclient","slappclient",
            "cortexlegit","cortexclient","nursultan","nursultanclient","nurikclient","catlavan","catlean","evaware",
            "deadcode","wexside","akrien","exosware","troxill","zamorozka","relake","projectwing","melonity",
            "doomsdayclient","excellentclient","deltaclient","zenithclient","celestialclient","expensiveclient","rockstarclient",
            "richclient","arbuzclient","mincedclient","monotonclient","newcodeclient","veristclient","calipsoclient",
            "nightware","wildclient","harukaclient","eternityclient","venusclient","virginsclient","donutclient",
            "meteorclient","wurstclient","liquidbounce","liquidbounceclient","aristois","thunderhack","thunderhackrecode",
            "rusherhack","futureclient","bleachhack","mathax","bozeclient","konasclient","salhack","3arthh4ck",
            "forgehax","skidbounce","fdpclient","liquidsense","novoline","ravenb","ravenbplus","ravenb4","ravenxd",
            "augustusclient","riseclient","zerodayclient","sigmaclient","astolfoclient","vestigeclient","bluezenith",
            "pandaware","dortware","rektsky","neverhook","cloverhook","azureware","asyncware","thunderware",
            "aimassist","triggerbot","killaura","crystalaura","autototem","autocrystal","playeresp","chestesp",
            "wallhack","autoclicker","hitboxexpander","silentaim","bowaimbot","entityesp","storageesp","macebot"
        };
        private static readonly Regex Architecture=new Regex(@"(?i)(?:[ ._-]+(?:x64|x86|win64|win32|amd64|64bit|32bit))+$");
        internal static string BinaryMatch(string file)
        {
            if(string.IsNullOrEmpty(file) || file.Length>240) return null;
            string stem=Path.GetFileName(file);
            if(stem.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) || stem.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                stem=stem.Substring(0,stem.Length-4);
            stem=Architecture.Replace(stem,"");
            string key=ModCatalog.Key(stem);
            if(BinaryLabels.Contains(key)) {
                var known=ModCatalog.Match(key);
                return known==null ? null : known.Name;
            }
            if(stem.IndexOfAny(BinarySeparators)<0 || !HasVersion(stem)) return null;
            var rule=ModCatalog.FileMatch(stem);
            return rule!=null && BinaryLabels.Contains(ModCatalog.Key(rule.Name)) ? rule.Name : null;
        }
        private static bool HasVersion(string name)
        {
            foreach(char c in name) if(c>='0' && c<='9') return true;
            return false;
        }
        private static readonly char[] BinarySeparators={' ','-','_'};

        // Curated Minecraft cheat URLs, sites & client names for browser history inspection
        // (avoids generic words so normal browsing is never false-flagged)
        public static readonly string[] BrowserCheatKeywords =
        {
            "vape.gg", "slinky.gg", "drip.gg", "doomsdayclient", "nursultan.fun",
            "cortexlegit", "cortexclient", "cortex.gg", "cortex.fun", "cortex legit",
            "nursultan.cc", "celestial.pub", "celestialclient", "expensive.su",
            "expensiveclient", "catlavan", "zenithclient", "zenith-launcher",
            "zenith.su", "zenith.fun", "deltamc", "deltaclient", "delta-client",
            "akrien", "deadcode", "wexside", "evaware", "excellentclient",
            "rockstarclient", "rockstar-client", "mincedclient", "harukaclient",
            "meteorclient", "wurstclient", "liquidbounce", "aristois.net",
            "thunderhack", "futureclient", "rusherhack", "baritone", "prestigeclient",
            "koidclient", "entropy.club", "dreamclient", "whiteout.lol", "killaura",
            "crystalaura", "autototem", "triggerbot", "aimassist", "opautoclicker",
            "gsautoclicker", "autoclicker", "extremeinjector", "xenos-injector",
            "cheatengine.org", "chit-na-minecraft", "chity-na-minecraft",
            "читы на майнкрафт", "скачать чит", "скачать нурсултан", "скачать зенит",
            "скачать целестиал", "скачать дельта", "скачать думсдей", "скачать метеор",
            "nursultan", "doomsday", "zenith-robrun"
        };

        // Legitimate VPN / system / dev apps to NEVER false-flag
        public static readonly string[] WhitelistedApps =
        {
            "xray", "v2ray", "v2rayn", "nekoray", "nekobox", "hiddify", "sing-box",
            "clash", "amnezia", "wireguard", "openvpn", "outline", "happ",
            "neurasss", "neurascheck", "antigravity", "vscode", "rockstar games", "rockstarxboxhelper",
            "rockstarservice", "rockstarlauncher", "social club", "am_delta", "softwaredistribution",
            "windows\\winsxs", "windows\\servicing", "windows\\installer",
            "grand theft auto", "gta5", "gtav", "rdr2", "delta force", "deltaforce",
            "deltachat", "adobe", "nvidia", "amd", "intel", "microsoft", "discord",
            "telegram", "steam", "epicgames", "riot", "obs-studio", "overwolf"
        };

        // Safe / legitimate DLL path prefixes (lowercase)
        public static readonly string[] TrustedDllFolders =
        {
            @"c:\windows\system32\",
            @"c:\windows\syswow64\",
            @"c:\windows\winsxs\",
            @"c:\program files\java\",
            @"c:\program files\eclipse adoptium\",
            @"c:\program files\bellsoft\",
            @"c:\program files\zulu\",
            @"c:\program files\microsoft\jdk",
            @"c:\program files\common files\",
            @"c:\program files (x86)\common files\",
            @"c:\program files\nvidia corporation\",
            @"c:\program files\amd\",
            @"c:\program files\intel\",
            @"\runtime\java-runtime",
            @"\.lunarclient\jre\",
            @"\.tlauncher\jvms\",
            @"\curseforge\minecraft\install\runtime\",
            @"\modrinthapp\meta\java_versions\",
            @"\prism",
            @"\natives\",
            @"\bin\lwjgl",
            @"\openal",
            @"\discord\",
            @"\obs-studio\",
            @"\overwolf\",
            @"\rivatuner",
            @"\msi afterburner\"
        };

        public static readonly string[] HighRiskDllFolders =
        {
            @"\appdata\local\temp\",
            @"\windows\temp\",
            @"\downloads\",
            @"\desktop\",
            @"\$recycle.bin\",
            @"\users\public\"
        };

        public static readonly string[] KnownMinecraftTempDlls =
        {
            "lwjgl", "glfw", "jemalloc", "openal", "openal32", "openal64",
            "libopus4j", "librnnoise4j", "libspeex4j", "liblame4j", "libconcentus4j",
            "sapiwrapper", "text2speech", "jna", "jnidispatch", "jinput", "netty_",
            "sqlite-", "zstd-jni", "libwebp", "discord_game_sdk", "freetype",
            "shaderc", "tinyfd", "rpmalloc", "nfd", "jcef", "chrome_elf",
            "libegl", "libglesv2"
        };

        public static bool IsWhitelistedAppOrPath(string input)
        {
            if (string.IsNullOrEmpty(input)) return false;
            string low = input.ToLowerInvariant();
            foreach (string w in WhitelistedApps)
            {
                if (low.Contains(w)) return true;
            }
            return false;
        }

        public static string MatchKeyword(string input, string[] keywords)
        {
            if (string.IsNullOrEmpty(input)) return null;
            if (IsWhitelistedAppOrPath(input)) return null;
            string low = input.ToLowerInvariant();
            foreach (string kw in keywords)
            {
                if (low.Contains(kw)) return kw;
            }
            return null;
        }

        /// <summary>
        /// Matches standalone tokens like "Delta.exe", "Zenith Client", "Nursultan_1.21.exe"
        /// by splitting on separators (space, _, -, ., \, /) so "Delta" matches "Delta.exe"
        /// or "Delta Client", without false-flagging unrelated words.
        /// </summary>
        public static string MatchCheatFileOrFolderName(string name, string fullPath)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (IsWhitelistedAppOrPath(fullPath) || IsWhitelistedAppOrPath(name)) return null;

            if(name.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)) return BinaryMatch(name);
            if(name.EndsWith(".jar",StringComparison.OrdinalIgnoreCase)) {
                var entry=ModCatalog.FileMatch(Path.GetFileNameWithoutExtension(name));
                if(entry!=null) return entry.Kind=="M" ? null : entry.Name;
                return null;
            }
            if(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) {
                string exactLabel=BinaryMatch(name);
                if(exactLabel!=null) return exactLabel;
            }
            string kw = MatchKeyword(name, CheatKeywords);
            if (kw != null) return kw;

            string baseName = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
            string[] tokens = baseName.Split(new[] { ' ', '_', '-', '.', '(', ')', '[', ']' },
                StringSplitOptions.RemoveEmptyEntries);
            foreach (string tok in tokens)
            {
                foreach (string exact in ExactNameCheatTokens)
                {
                    if (tok == exact) return exact;
                }
            }
            return null;
        }

        public static bool IsKnownMinecraftNativeDll(string fileName, string fullPath)
        {
            string lowName = (fileName ?? "").ToLowerInvariant();
            string lowPath = (fullPath ?? "").ToLowerInvariant();
            if (lowPath.Contains(@"\temp\lwjgl") || lowPath.Contains(@"\.lunarclient\")
                || lowPath.Contains(@"\.tlauncher\") || lowPath.Contains(@"\.minecraft\bin\"))
            {
                foreach (string k in KnownMinecraftTempDlls)
                {
                    if (lowName.StartsWith(k) || lowName.Contains(k)) return true;
                }
            }
            foreach (string k in KnownMinecraftTempDlls)
            {
                if (lowName.StartsWith(k)) return true;
            }
            return false;
        }

        public static bool IsWindowsSystemDll(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return false;
            string low = fullPath.ToLowerInvariant();
            return low.StartsWith(@"c:\windows\system32\")
                || low.StartsWith(@"c:\windows\syswow64\")
                || low.StartsWith(@"c:\windows\winsxs\");
        }

        public static bool IsTrustedDllPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string low = path.ToLowerInvariant();
            foreach (string prefix in TrustedDllFolders)
            {
                if (low.Contains(prefix)) return true;
            }
            return false;
        }

        public static bool IsHighRiskPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string low = path.ToLowerInvariant();
            foreach (string risk in HighRiskDllFolders)
            {
                if (low.Contains(risk)) return true;
            }
            if (low.Length >= 3 && low[1] == ':' && low[2] == '\\')
            {
                try
                {
                    var di = new DriveInfo(low.Substring(0, 1));
                    if (di.DriveType == DriveType.Removable) return true;
                }
                catch { }
            }
            return false;
        }
    }
}
