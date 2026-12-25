using System;
using System.IO;
using System.Windows.Forms;

namespace NeurasSS
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // Optional CLI for a consented extended check.
            if (args != null && args.Length > 0 && args[0].Equals("--cli", StringComparison.OrdinalIgnoreCase))
            {
                // The original CLI runs an extended local scan. Require explicit acknowledgement.
                if (Array.IndexOf(args, "--consent") < 0)
                {
                    Console.Error.WriteLine("Расширенная проверка. Необходимо явное согласие владельца устройства.");
                    Environment.ExitCode = 2;
                    return;
                }
                var report = new CheatScanner().RunScan(new ReviewOptions { FolderOnly=false },
                    (pct, msg) => { }, System.Threading.CancellationToken.None);
                string text = report.BuildTextReport();
                args = Array.FindAll(args, a => a != "--consent");
                if (args.Length >= 2)
                {
                    File.WriteAllText(args[1], text);
                }
                else
                {
                    Console.OutputEncoding = System.Text.Encoding.UTF8;
                    Console.WriteLine(text);
                }
                return;
            }

            // Keep the 96-DPI WinForms layout and let Windows scale the full window.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var launch=new Launch()) launch.ShowDialog();
            Application.Run(new MainForm());
        }
    }
}
