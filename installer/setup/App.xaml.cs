using System;
using System.Linq;
using System.Windows;

namespace PannySetup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // "--test DIR": installs into DIR under another name and never touches the real dock
        int t = Array.IndexOf(e.Args, "--test");
        if (t >= 0 && t + 1 < e.Args.Length) Setup.UseTest(e.Args[t + 1]);
        if (e.Args.Contains("--silent"))
        {
            int code = 0;
            try { if (e.Args.Contains("--uninstall")) Setup.Uninstall(false); else Setup.Install(new Options(), (_, _, _) => { }); }
            catch (Exception x) { Console.Error.WriteLine(x.Message); code = 1; }
            // "--start": an update from the dock itself; when it failed, the old one comes back
            if (e.Args.Contains("--start") && Setup.Installed) Setup.Start(Setup.DefaultDir);
            Shutdown(code);
            return;
        }
#if DEBUG
        if (Array.IndexOf(e.Args, "--shots") is >= 0 and var s) { Shots.Run(e.Args[s + 1]); Shutdown(); return; }
#endif
        // the copy in the install folder runs with --uninstall (Installed apps)
        Window w = e.Args.Contains("--uninstall") ? new UninstallWindow() : new SetupWindow();
        w.Show();
    }
}
