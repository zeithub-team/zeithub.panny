#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PannySetup;

/// <summary>"--test DIR --shots OUT": pictures of the windows, and a real test install through the button.</summary>
static class Shots
{
    static void Pump(int ms)
    {
        var f = new DispatcherFrame(); var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; }; t.Start(); Dispatcher.PushFrame(f);
    }

    static void Save(Window w, string file)
    {
        var r = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        r.Render((Visual)w.Content);
        var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r));
        using var s = File.Create(file); e.Save(s);
    }

    public static void Run(string dir)
    {
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        Directory.CreateDirectory(dir);
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var w = new SetupWindow(); w.Show(); Pump(700); Save(w, Path.Combine(dir, "1-options.png"));
        Press(w.MainBtn); Pump(400); Save(w, Path.Combine(dir, "2-work.png"));
        for (int i = 0; i < 60 && !w.MainBtn.IsEnabled; i++) Pump(250);
        Pump(500); Save(w, Path.Combine(dir, "3-done.png")); w.Close();
        var u = new UninstallWindow(); u.Show(); Pump(400); Save(u, Path.Combine(dir, "4-uninstall.png")); u.Close();
    }
}
#endif
