using System;
using System.IO;

namespace QingXi
{
    // Every read and write uses an explicit test path. Never touch the installed preferences.
    internal static class PreferenceChecks
    {
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("FAIL preferences: " + message);
        }

        private static bool Defaults(Preferences p)
        {
            return p.Threshold == 85 && p.Memory && p.Cpu && p.CpuSets && p.Excluded.Count == 0;
        }

        internal static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "QingXi-check-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "test.xml");
            try
            {
                string warning;
                Preferences p = Preferences.Load(file, out warning);
                Check(Defaults(p) && warning == null && !Directory.Exists(dir), "read missing file without creating it");
                p.Threshold = 95;
                p.Cpu = p.CpuSets = false;
                p.Excluded.Add(@"C:\轻息\A&B\TEST.exe");
                p.Excluded.Add(@"C:\轻息\A&B\test.exe");
                string longPath = @"D:\Fixtures\" + new string('x', 160) + "\\" + new string('y', 150) + @"\app.exe";
                p.Excluded.Add(longPath);
                Check(p.Save(file, out warning) && warning == null, "first save");
                Preferences saved = Preferences.Load(file, out warning);
                Check(warning == null && saved.Memory && !saved.Cpu && !saved.CpuSets && saved.Threshold == 95 &&
                    saved.Excluded.Count == 2 && saved.Excluded.Contains(@"c:\轻息\A&B\test.EXE") &&
                    saved.Excluded.Contains(longPath), "round trip");

                Preferences edit = saved.Copy();
                edit.Threshold = 75;
                edit.Cpu = true;
                edit.Memory = false;
                edit.Excluded.Clear();
                Check(saved.Threshold == 95 && saved.Excluded.Count == 2 && !saved.Cpu, "independent copy");
                Check(edit.Save(file, out warning) && warning == null, "replace existing file");
                p = Preferences.Load(file, out warning);
                Check(warning == null && p.Threshold == 75 && p.Cpu && !p.Memory && p.Excluded.Count == 0, "replacement");

                string original = File.ReadAllText(file);
                p.Cpu = false;
                Check(!p.Save(file, out warning) && warning != null, "both features disabled");
                p.Cpu = true;
                p.Threshold = 74;
                Check(!p.Save(file, out warning) && warning != null, "below lower bound");
                p.Threshold = 96;
                Check(!p.Save(file, out warning) && warning != null, "above upper bound");
                p.Threshold = 85;
                p.Excluded.Add(@"..\invalid.exe");
                Check(!p.Save(file, out warning) && warning != null, "relative exclusion");
                p.Excluded.Clear();
                using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Check(!p.Save(file, out warning) && warning != null, "locked write");
                    Check(Defaults(Preferences.Load(file, out warning)) && warning != null, "locked read");
                }
                Check(File.ReadAllText(file) == original && Directory.GetFiles(dir).Length == 1,
                    "failed writes preserve old file and remove temporary files");

                foreach (string invalid in new[] {
                    "<incomplete>", original.Replace("75", "70"), original.Replace("cpu=\"true\"", "cpu=\"false\""),
                    original.Replace("version=\"1\"", "version=\"2\""),
                    original.Replace("<preferences", "<!DOCTYPE preferences [<!ENTITY x 'test'>]><preferences")
                })
                {
                    File.WriteAllText(file, invalid);
                    Check(Defaults(Preferences.Load(file, out warning)) && warning != null &&
                        File.ReadAllText(file) == invalid, "invalid data must warn without rewriting the input");
                }
            }
            finally
            {
                if (File.Exists(file)) File.Delete(file);
                if (Directory.Exists(dir)) Directory.Delete(dir);
            }
            Console.WriteLine("PASS isolated preferences, validation, atomic replacement and failure recovery");
        }
    }
}
