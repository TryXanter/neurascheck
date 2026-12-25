using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

namespace NeurasSS {
    internal sealed partial class MainForm {
        private bool _english,_skipIntro;
        private int _pace=1;
        private string MotionFile { get { return Path.ChangeExtension(_themeFile,"motion"); } }
        private void LoadMotion() {
            try {
                if(!File.Exists(MotionFile) || new FileInfo(MotionFile).Length>16) return;
                string v=File.ReadAllText(MotionFile);
                if(v.Length==2 && v[0]>='0' && v[0]<='2') {
                    _pace=v[0]-'0';
                    _skipIntro=v[1]=='1';
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        private string LanguageFile { get { return Path.ChangeExtension(_themeFile,"language"); } }
        private Form SettingsDialog() {
            var dlg=Dialog(T("Настройки"),404,442);
            var theme=Caption(T("Оформление"),30,22,180,32,true);
            var selection=Caption("",200,25,172,26);
            selection.TextAlign=ContentAlignment.TopRight;
            var strip=new ThemeStrip { Name="themes",Left=34,Top=61,English=_english,BackColor=BgMain };
            strip.Pick=i=>{
                strip.Selected=i;
                selection.Text=strip.ThemeName(i);
                strip.AccessibleName=selection.Text;
                strip.Invalidate();
            };
            strip.Pick(Palette.Index);
            var language=Caption(T("Язык"),30,125,330,32,true);
            bool en=_english;
            var ru=ButtonAt("Русский",30,163,168,!en);
            var eng=ButtonAt("English",206,163,168,en);
            eng.Name="en"; ru.Name="ru";
            Action<bool> choose=value=>{
                en=value;
                foreach(var b in new[]{(DialogPill)ru,(DialogPill)eng}) {
                    b.Primary=(b==eng)==en;
                    b.BackColor=b.Primary ? Palette.Current.Accent : Palette.Current.Raised;
                    b.ForeColor=b.Primary ? Color.White : TextPrimary;
                    b.Invalidate();
                }
            };
            ru.Click+=(s,e)=>choose(false);
            eng.Click+=(s,e)=>choose(true);
            int pace=_pace;
            var speed=Caption(_english ? "Tab transition speed" : "Скорость переходов",30,220,344,32,true);
            var names=_english ? new[]{"Fast","Normal","Slow"} : new[]{"Быстро","Обычно","Медленно"};
            var options=new DialogPill[3];
            for(int i=0;i<3;i++) {
                int n=i;
                var b=(DialogPill)ButtonAt(names[i],30+i*118,258,108,i==pace);
                b.Name="pace"+i;
                options[i]=b;
                b.Click+=(sender,args)=>{
                    pace=n;
                    foreach(var item in options) {
                        item.Primary=item==b;
                        item.BackColor=item.Primary ? Palette.Current.Accent : Palette.Current.Raised;
                        item.ForeColor=item.Primary ? Color.White : TextPrimary;
                        item.Invalidate();
                    }
                };
            }
            var skip=new CheckBox { Name="skip",Text=_english ? "Skip the scroll screen at startup" : "Пропускать экран прокрутки при запуске",
                Left=34,Top=313,Width=340,Height=36,Checked=_skipIntro,ForeColor=TextPrimary };
            dlg.Controls.Add(speed);
            dlg.Controls.AddRange(options);
            dlg.Controls.Add(skip);
            var cancel=ButtonAt(T("Отмена"),30,379,132);
            var save=ButtonAt(T("Сохранить"),206,379,168,true);
            save.Name="save";
            cancel.DialogResult=DialogResult.Cancel;
            save.Click+=(s,e)=>{
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(_themeFile));
                    File.WriteAllText(MotionFile,pace.ToString()+(skip.Checked ? "1" : "0"));
                    File.WriteAllText(LanguageFile,en ? "en" : "ru");
                } catch(Exception ex) {
                    if(!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    MessageBox.Show(dlg,T("Настройки не сохранены."),"NeurasCheck"); return;
                }
                _pace=pace; _skipIntro=skip.Checked;
                ChangeTheme(strip.Selected);
                ApplyLanguage(en);
                dlg.DialogResult=DialogResult.OK;
            };
            dlg.AcceptButton=save; dlg.CancelButton=cancel;
            dlg.Controls.AddRange(new Control[]{theme,selection,strip,language,ru,eng,cancel,save});
            return dlg;
        }
        private void InitLanguage() {
            LoadMotion();
            bool en=false;
            try { en=File.Exists(LanguageFile) && new FileInfo(LanguageFile).Length<16 && File.ReadAllText(LanguageFile).Trim()=="en"; }
            catch(IOException) {} catch(UnauthorizedAccessException) {}
            ApplyLanguage(en);
        }
        private void ApplyLanguage(bool en) {
            EndPageSlide();
            _english=en;
            SuspendLayout();
            try {
                TranslateControls(this);
                _welcome.English=en;
                _welcome.ReleasePaths();
                _welcome.Invalidate();
                if(_lastReport!=null) {
                    _findings.DropRows(); _mods.DropRows(); _dlls.DropRows();
                    RefreshActiveTableFilter();
                    UpdateTimes(_lastReport);
                }
            } finally { ResumeLayout(true); }
        }
        private void TranslateControls(Control parent) {
            foreach(Control c in parent.Controls) {
                if(c is PillButton || c is Button || c is Label) c.Text=T(c.Text);
                var list=c as ListView;
                if(list!=null) {
                    foreach(ColumnHeader col in list.Columns) col.Text=T(col.Text);
                    if(list.ContextMenuStrip!=null)
                        foreach(ToolStripItem item in list.ContextMenuStrip.Items)
                            if(item is ToolStripMenuItem) item.Text=T(item.Text);
                }
                if(c.HasChildren) TranslateControls(c);
            }
        }
        private string T(string value) {
            if(String.IsNullOrEmpty(value)) return value;
            string result;
            return (_english ? EnglishText : RussianText).TryGetValue(value,out result) ? result : value;
        }
        static readonly Dictionary<string,string> EnglishText=new Dictionary<string,string>();
        static readonly Dictionary<string,string> RussianText=new Dictionary<string,string>();
        static MainForm() {
            foreach(var pair in Labels.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)) {
                int sep=pair.IndexOf('=');
                string ru=pair.Substring(0,sep),en=pair.Substring(sep+1);
                EnglishText[ru]=en;
                RussianText[en]=ru;
            }
        }
        const string Labels=@"Контекст=Context
Нет данных=No data
Подозрительно=Suspicious
Да=Yes
НЕТ=NO
ПРАВИЛА=POLICY
НЕПОЛНО=PARTIAL
НЕ ПРОЧИТАН=UNREADABLE
Архивы модов=Mod archives
Игровые файлы=Game files
Другие приложения=Other apps
Драйверы=Drivers
Запущенная игра=Running game
Ограничение=Limitation
Локальные сведения=Local details
Запуск ПК • =PC boot • 
Запуск MC • =MC launch • 
Режим • папка модов=Mode • mods folder
Прочитано JAR • =JARs read • 
Игрок • =Player • 
Настройки=Settings
Оформление=Theme
Язык=Language
Сохранить=Save
Отмена=Cancel
Настройки не сохранены.=Could not save settings.
Находки=Findings
EXE и ПК=EXE & PC
Браузер=Browser
Моды=Mods
Утилиты=Tools
Сводка=Summary
Запустите от админа=Run as admin
Копировать сводку=Copy summary
Сохранить TXT=Save TXT
Сводка для модератора=Moderator summary
Подтвердить TXT=Verify TXT
Результаты остаются на вашем компьютере.=Results stay on your computer.
Остановить=Stop
Остановка…=Stopping…
Подготовка…=Preparing…
Остановлено=Stopped
Проверка неполная=Incomplete scan
Незавершённый результат не сохранён.=Incomplete results were not saved.
Ожидание окончания текущего этапа…=Waiting for this step to finish…
Дождитесь завершения утилиты.=Wait for the tool to finish.
Проверка не запущена=Scan not started
Поиск:=Search:
Подозрительные • выкл.=Suspicious · Off
Подозрительные • вкл.=Suspicious · On
ПКМ по строке -> Проводник / SHA-256 / VirusTotal=Right-click a row for Explorer / SHA-256 / VirusTotal
Уровень=Level
Категория=Category
Запись=Entry
Подробности=Details
Тип=Type
Имя файла / папки=File or folder
Сигнатура=Signature
Время запуска / изм.=Run / modified
Полный путь=Full path
Совпадение=Match
URL из истории=History URL
Статус=Status
Подпись=Signed
Модуль (DLL)=Module (DLL)
Путь на диске=File path
Файл (.jar)=File (.jar)
Путь (сборка / папка mods)=Path (instance / mods)
Журнал=Journal
USB / Анти-обход=USB / Services
Запустить=Run
Открыть=Open
Найти=Find
Проверить=Check
Время (USN)=Time (USN)
Файл=File
Событие=Event
Том=Volume
Последний визит=Last visit
Папка=Folder
Путь из ShellBags (BagMRU)=ShellBags path (BagMRU)
Изменён=Modified
Размер=Size
Раздел=Section
Объект / Служба / USB=Object / Service / USB
Статус / Время=Status / Time
Подробности / Путь=Details / Path
Введите имя или маску файла=Enter a file name or pattern
JournalTrace (NTFS USN): удалённые/созданные .exe/.dll/.jar (нужен Admin)=JournalTrace (NTFS USN): deleted or created EXE, DLL and JAR files (admin required)
ShellBags: история открытых папок из реестра (работает и без Admin)=ShellBags: folder history from the registry
USB-флешки, службы (SysMain/DPS/BAM/EventLog), очистка логов и макросы=USB devices, services, log clearing and macros
Открыть в Проводнике=Open in Explorer
Скопировать строку=Copy row
Скопировать SHA-256 файла=Copy file SHA-256
Проверить на VirusTotal ↗=Check on VirusTotal ↗
Закрыть=Close
Подтвердить=Verify
Одноразовый код=One-time code
Вставьте ссылку с кодом от модератора.=Paste the link from your moderator.
Сверьте адрес. На сервер уйдут только одноразовый код и SHA-256 сводки. Передайте модератору исходный TXT без правок.=Check the address. Only the code and SHA-256 will be sent. Share the original TXT with the moderator.
Сначала завершите проверку.=Complete a scan first.
Отправка…=Sending…
Не удалось зарегистрировать отчёт.=Could not register the report.
Код неверный, просрочен или уже использован.=The code is invalid, expired or already used.
Нет ответа. Уточните у модератора статус кода.=No response. Check the code status with the moderator.
Нужна полная ссылка с одноразовым кодом.=Enter the full link with the one-time code.
Сервер  ·  =Server  ·  
NeurasCheck  /  Подтверждение TXT=NeurasCheck  /  Verify TXT
Хеш зарегистрирован. Передайте модератору сохранённый TXT.=Hash registered. Share the saved TXT with the moderator.
Скопировано=Copied
Сводка скопирована. Вставьте её в чат модератора.=Summary copied. Paste it into the moderator chat.
Сводка сохранена без личных данных.=Summary saved without personal details.
Сохранить сводку не удалось. Выберите другую папку.=Could not save the summary. Choose another folder.
Сохранить отчёт проверки NeurasCheck=Save NeurasCheck report
Готово за {0:0.0} с   •   Подозрительные {1}   •   Контекст {2}=Done in {0:0.0}s   •   Suspicious {1}   •   Context {2}
Показано {0} из {1}  •  =Showing {0} of {1}  •  
Двойной щелчок для пояснения=Double-click for details
ПКМ для действий=Right-click for actions";
    }
}
