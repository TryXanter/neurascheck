using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Diagnostics;
using System.Reflection;

[assembly: AssemblyTitle("NeurasCheck")]
[assembly: AssemblyCompany("Neuras SMP")]
[assembly: AssemblyProduct("NeurasCheck")]
[assembly: AssemblyVersion("2.6.3.0")]
[assembly: AssemblyFileVersion("2.6.3.0")]
[assembly: AssemblyInformationalVersion("2.6.3")]

namespace NeurasSS
{
    internal sealed class ReviewOptions
    {
        public bool FolderOnly = true;
        public bool PythonOnly;
        public string[] PythonFiles;
        public string PythonText;
        public string Folder = "";
        public string Player = "";
        public string Reviewer = "";
        public bool KeepHistory=false;
        public static bool ValidName(string input)
        {
            return input != null && Regex.IsMatch(input, @"\A[a-zA-Zа-яА-ЯёЁ0-9._-]{0,24}\z");
        }
    }

    // Only these fixed labels may be transferred to a shared summary.
    // Finding titles, details and paths may all contain user-controlled personal data.
    internal static class Review
    {
        public const string Drivers = "Драйверы";
        public const string Live = "System DLC · запуск";
        public const string Python = "System DLC · Python";
        public const string PythonError = "Чтение Python";
        public const string Context = "Контекст";
        public const string Limit = "Ограничение";
        public const string Archives = "Архивы модов";
        public const string Game = "Игровые файлы";
        public const string Runtime = "Запущенная игра";
        public const string External = "Другие приложения";

        public static string Group(Finding f)
        {
            string c = f.Category ?? "";
            if(c==Drivers) return f.Level==Severity.Info ? Context : Drivers;
            if(c==Live) return Live;
            if(c==PythonError) return Limit;
            if(c==Python) return f.Level==Severity.Info ? Context : Python;
            if (c == "Чтение" || c == "Память JVM" ||
                (c == "DLL Инспектор" && (f.Title ?? "").StartsWith("Ошибка чтения"))) return Limit;
            if (f.Level == Severity.Info) return Context;
            if (c == "Чит-мод (.jar)" || c == "Мод JAR") return Archives;
            if (c == "Ресурспак" || c == "Чит-версия" || c == "Лог Minecraft") return Game;
            if (c == "DLL Инспектор" || c == "Инжект DLL" || c == "Manual-Map Инжект" ||
                c == "Память MC (Self-Destruct)" || c.StartsWith("JVM ",StringComparison.Ordinal)) return Runtime;
            if (c == "Внешний софт" || c.StartsWith("Чит-файл (",StringComparison.Ordinal) ||
                c == "Папка чита" || c == "Переименованный EXE") return External;
            return Context;
        }

        public static string Explain(Finding f)
        {
            if(f.Category==Drivers) return "Сопоставьте источник драйвера с локальными данными. Даже активный драйвер или обнаружение Defender не доказывают использование чита в Minecraft.";
            if(f.Category==Live) return "В аргументах активного Python есть похожее название. Оно может встретиться в справочном тексте или примере. Это не доказывает запуск клиента или использование в игре.";
            if(f.Category==Python) return f.Level==Severity.Info
                ? "Только совпадение имени или строки. По нему нельзя судить об использовании System DLC."
                : "Проверьте указанную строку в исходном коде. Название может относиться к другому проекту. Это не подтверждает запуск клиента.";
            if (f.Category=="Правила сервера") return "Сопоставьте назначение мода с правилами вашего сервера. Это справочная отметка, она не увеличивает число подозрительных находок.";
            switch (Group(f))
            {
                case Limit: return "Часть данных недоступна. Этот результат говорит о полноте проверки.";
                case Archives: return "Сверьте мод с правилами сервера и списком разрешённых версий. Совпадение имени само по себе не доказывает запуск мода.";
                case Game: return "Проверьте, относится ли находка к текущей сборке и игровой сессии. Упоминание в логе может относиться к другому моду.";
                case Runtime: return "Уточните назначение компонента и источник установки. Лаунчеры и оверлеи тоже меняют окружение игры.";
                case External: return "Сопоставьте назначение программы с правилами сервера. Наличие файла на диске не подтверждает использование в игре.";
                default: return "Справочная запись. Время запуска, недавние файлы, настройки системы и история устройств сами по себе не подтверждают нарушение.";
            }
        }

        public static string Heading(Finding f)
        {
            if (f.Category==PythonError) return f.Title;
            if (Group(f) == Limit) return "Не удалось проверить источник";
            if (Group(f) == Context && f.Category == "Minecraft" && (f.Title ?? "").Contains("не найден")) return "Игра не обнаружена";
            return f.Title ?? "";
        }
    }

    internal sealed partial class ScanReport
    {
        public readonly string CaseId = Guid.NewGuid().ToString("N").Substring(0, 12).ToUpperInvariant();
        public ReviewOptions Options = new ReviewOptions();
        public int Unreadable;
        public int Skipped;
        public bool Completed;

        public string Scope { get { return Options.PythonOnly ? (PythonPasted ? "Python · код" : "Python · файлы") : Options.FolderOnly ? "Папка модов" : "Расширенная"; } }
        public string PlayerLabel { get { return string.IsNullOrEmpty(Options.Player) ? "Без ника" : Options.Player; } }
        public List<string> Limitations()
        {
            var issues = new List<string>();
            if (!Completed) issues.Add("Проверка прервана");
            if(Options.PythonOnly) {
                if(PythonRead<PythonTotal || PythonTotal==0) issues.Add("Не удалось прочитать все источники Python.");
                return issues;
            }
            if (Options.FolderOnly)
            {
                if (ModsScanned == 0) issues.Add("В папке не найдено доступных JAR");
            }
            else
            {
                Drivers.Limitations(issues);
                if(LiveUnavailable) issues.Add("Сведения об активных запусках Python недоступны.");
                if(PythonLimited || PythonRead<PythonTotal) issues.Add("Не все скрипты или папки Minecraft удалось проверить.");
                if (!IsAdmin) issues.Add("Часть системных данных может быть недоступна");
                if (MinecraftProcessesFound == 0) issues.Add("Запущенная игра не обнаружена");
                else if (DllsScanned == 0) issues.Add("Нет данных о модулях игры");
                if (BrowsersScanned == 0) issues.Add("Нет данных браузеров");
            }
            if (Unreadable != 0) issues.Add("Не удалось прочитать JAR — " + Unreadable);
            if (Skipped != 0) issues.Add("Пропущено источников — " + Skipped);
            if (Findings.Any(f => Review.Group(f) == Review.Limit && f.Category != "Чтение" && f.Category!=Review.PythonError))
                issues.Add("Ограничен доступ к данным процесса игры");
            return issues;
        }
        public IEnumerable<Finding> ToVerify()
        {
            return Findings.Where(f => Review.Group(f) != Review.Context && Review.Group(f) != Review.Limit);
        }
        public int ReviewCount { get { return ToVerify().Count(); } }
        public int ContextCount { get { return Findings.Count(f => Review.Group(f) == Review.Context); } }
        public string SummaryStatus
        {
            get
            {
                bool limited = Limitations().Count != 0;
                int n = ReviewCount;
                if (limited) return n == 0 ? "Проверка неполная" : "Неполная • Подозрительно";
                if (n == 0) return "Подозрительных совпадений нет";
                return ToVerify().Select(f => Review.Group(f)).Distinct().Count() >= 2
                    ? "Подозрительно • несколько групп" : "Подозрительно";
            }
        }
        public string BuildSharedSummary(bool discord)
        {
            var s = new StringBuilder();
            s.AppendLine((discord ? "## " : "") + "NeurasCheck 2.6.3  •  #" + CaseId);
            s.AppendLine(Timestamp.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
                + "  •  " + Scope);
            s.AppendLine(discord ? "**" + SummaryStatus + "**" : SummaryStatus);
            s.AppendLine("Подозрительные — " + ReviewCount + "  •  Контекст — " + ContextCount);
            foreach (var group in ToVerify().GroupBy(Review.Group).OrderBy(g => g.Key))
                s.AppendLine("• " + group.Key + " — " + group.Count());
            if(Options.PythonOnly) { AppendPython(s); return s.ToString(); }
            s.AppendLine("Подозрительные архивы — "+Mods.Count(m=>m.Status=="Подозрительно")+"  •  По правилам сервера — "+Mods.Count(m=>m.Status=="ПРАВИЛА"));
            s.AppendLine(HashSummary);
            s.AppendLine("Прочитано JAR — " + Math.Max(0, ModsScanned - Unreadable) + " из " + ModsScanned);
            if (!Options.FolderOnly) {
                s.AppendLine(Drivers.Summary);
                s.AppendLine("Проверено DLL — " + DllsScanned);
                s.AppendLine("Python в папках Minecraft — прочитано "+PythonRead+" из "+PythonTotal);
                if(LiveMatches.HasValue) s.AppendLine("System DLC · совпадений в активных запусках Python — "+LiveMatches.Value);
                if(LiveMatches.GetValueOrDefault()>0) s.AppendLine("Совпадение названия в команде требует ручной проверки.");
                if(PythonRead>0) s.AppendLine("System DLC в Python · импорт — "+PythonImports+"  •  название — "+PythonLabels+"  •  адрес — "+PythonReferences+"  •  контекст — "+PythonHints);
            }
            foreach (string issue in Limitations()) s.AppendLine("• " + issue);
            s.AppendLine();
            s.AppendLine(Options.FolderOnly
                ? "Проверены только JAR в выбранной папке. Вложенные папки исключены."
                : "Сводка относится только к доступным данным на момент проверки.");
            s.AppendLine("Решение о нарушении принимает модератор после проверки.");
            return s.ToString();
        }
        public string BuildDiscordSummary() { return BuildSharedSummary(true); }
        public string BuildTextReport() { return BuildSharedSummary(false); }

    }

    internal sealed class CaseEntry
    {
        public string Id, Player, Reviewer, Status, Mode, Summary;
        public DateTime Utc;
        public bool Matches(string query)
        {
            return (Player + " " + Reviewer + " #" + Id).IndexOf((query ?? "").Trim(),StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    internal sealed class CaseHistory
    {
        private readonly string directory;
        public CaseHistory(string directory) { this.directory = directory; }
        public static CaseHistory Local()
        {
            return new CaseHistory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "NeurasCheck", "History"));
        }

        private string CasePath(string id)
        {
            if (!Regex.IsMatch(id,@"\A[0-9A-F]{12}\z")) throw new ArgumentException("Некорректный номер");
            return Path.Combine(directory,id+".txt");
        }

        public void Save(ScanReport report)
        {
            var options=report.Options;
            if (!options.KeepHistory || !report.Completed) return;
            if (!ReviewOptions.ValidName(options.Player) || !ReviewOptions.ValidName(options.Reviewer))
                throw new ArgumentException("Проверьте имена.");
            Directory.CreateDirectory(directory);
            string file=CasePath(report.CaseId);
            string header=string.Join("\t", "NC13",report.CaseId,report.Timestamp.ToUniversalTime().ToString("O",CultureInfo.InvariantCulture),
                options.Player,options.Reviewer,report.SummaryStatus,report.Scope);
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,header+Environment.NewLine+report.BuildTextReport(),new UTF8Encoding(false));
                File.Move(temp,file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public List<CaseEntry> Load(out int skipped)
        {
            skipped=0;
            var results = new List<CaseEntry>();
            if (!Directory.Exists(directory)) return results;
            foreach (string file in Directory.EnumerateFiles(directory,"*.txt"))
            {
                try
                {
                    var info=new FileInfo(file);
                    if (info.Length>16384 || (info.Attributes & FileAttributes.ReparsePoint)!=0) { skipped++; continue; }
                    using (var rd = new StreamReader(file,Encoding.UTF8))
                    {
                        var f=(rd.ReadLine() ?? "").Split('\t');
                        DateTime date;
                        if (f.Length!=7 || f[0]!="NC13" || !string.Equals(CasePath(f[1]),file,StringComparison.OrdinalIgnoreCase)
                            || !ReviewOptions.ValidName(f[3]) || !ReviewOptions.ValidName(f[4])
                            || !DateTime.TryParseExact(f[2],"O",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out date))
                        { skipped++; continue; }
                        results.Add(new CaseEntry { Id=f[1], Utc=date.ToUniversalTime(), Player=f[3],Reviewer=f[4],
                            Status=f[5],Mode=f[6],Summary=rd.ReadToEnd() });
                    }
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)) throw;
                    skipped++;
                }
            }
            return results.OrderByDescending(c => c.Utc).ToList();
        }
        public void Remove(CaseEntry item) { File.Delete(CasePath(item.Id)); }
    }

    internal sealed partial class CheatScanner
    {
        public ScanReport RunScan(ReviewOptions options, Action<int,string> progress, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            Action<int,string> publish = (pct, label) => {
                stop.ThrowIfCancellationRequested();
                progress(pct,label);
            };
            if (options.PythonOnly) return PythonReview.Run(options,publish,stop);
            if (!options.FolderOnly) return RunFull(publish,options,stop);

            var sw=Stopwatch.StartNew();
            var report = new ScanReport { Options=options };
            if (!Directory.Exists(options.Folder)) throw new DirectoryNotFoundException("Выберите доступную папку.");
            publish(5,"Получение списка архивов…");
            stop.ThrowIfCancellationRequested();
            string[] files=Directory.GetFiles(options.Folder,"*.jar",SearchOption.TopDirectoryOnly);
            object gate=new object();
            for (int i=0;i<files.Length;i++)
            {
                stop.ThrowIfCancellationRequested();
                string path=files[i];
                if (!String.Equals(Path.GetExtension(path),".jar",StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint)!=0)
                    {
                        report.Skipped++;
                        continue;
                    }
                }
                catch (IOException) { report.Skipped++; continue; }
                catch (UnauthorizedAccessException) { report.Skipped++; continue; }
                report.ModsScanned++;
                InspectModJarThreadSafe(path,options.Folder,report,gate,stop);
                if (i%10==0) publish(5+(int)(90L*(i+1)/files.Length),"Проверка JAR • "+(i+1)+" из "+files.Length);
            }
            stop.ThrowIfCancellationRequested();
            report.ScanDurationSec=sw.Elapsed.TotalSeconds;
            report.ReleaseCatalog();
            report.Completed=true;
            publish(100,"Проверка завершена");
            return report;
        }
    }
}