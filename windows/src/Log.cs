// What went wrong, in %LOCALAPPDATA%\CliPeg\log.txt (kept under 1 MB), for when something does not work.
using System;
using System.IO;

namespace CliPeg
{
    static class Log
    {
        static readonly object gate = new object();
        static string File => Path.Combine(App.Home, "log.txt");

        public static void Write(string where, object what)
        {
            try
            {
                lock (gate)
                {
                    var f = new FileInfo(File);
                    if (f.Exists && f.Length > 1_000_000) f.Delete();
                    System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {what}\r\n");
                }
            }
            catch { }
        }
    }
}
