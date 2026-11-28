using System.IO.Pipes;

namespace UltimateShare;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "UltimateShare.Single", out bool first);
        if (!first)
        {
            try
            {
                using var c = new NamedPipeClientStream(".", "UltimateShare.pipe", PipeDirection.Out);
                c.Connect(2500);
                using var w = new StreamWriter(c) { AutoFlush = true };
                var files = args.Where(a => !a.StartsWith("--")).ToList();
                if (files.Count == 0) w.WriteLine("SHOW");
                foreach (var a in files) w.WriteLine("SEND|" + a);
            }
            catch { }
            return;
        }
        ApplicationConfiguration.Initialize();
        Hub.Init();
        var form = new MainForm(args.Contains("--tray"));
        Hub.Start();
        Task.Run(() => PipeLoop(form));
        var files0 = args.Where(a => !a.StartsWith("--")).ToList();
        if (files0.Count > 0) form.BeginInvoke(() => form.SendFromOutside(files0));
        Application.Run(form);
    }

    static void PipeLoop(MainForm form)
    {
        while (true)
        {
            try
            {
                using var s = new NamedPipeServerStream("UltimateShare.pipe", PipeDirection.In, 1);
                s.WaitForConnection();
                using var r = new StreamReader(s);
                var files = new List<string>();
                bool show = false;
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line == "SHOW") show = true;
                    else if (line.StartsWith("SEND|")) files.Add(line[5..]);
                }
                form.BeginInvoke(() =>
                {
                    if (files.Count > 0) form.SendFromOutside(files);
                    if (show) form.ShowWindow();
                });
            }
            catch { Thread.Sleep(500); }
        }
    }
}
