using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Panny;

/// <summary>A question or a message in the look of the dock instead of the standard Windows box.</summary>
public sealed class Dialog : Window
{
    Dialog(Window? owner, string title, string text, string yes, string? no)
    {
        Ui.Dress(this);
        Title = "zeithub.panny";
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight;
        // in the middle of the screen: the owner may be a thin dock or a small panel at the edge
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (owner is { IsVisible: true }) Owner = owner;
        var t = Ui.Text(title, false, 15); t.FontWeight = FontWeights.SemiBold;
        var n = Ui.Text(text, true); n.Margin = new Thickness(0, 6, 0, 18);
        var ok = Ui.Button(yes, () => DialogResult = true, true);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok } };
        if (no != null)
        {
            var cancel = Ui.Button(no, () => DialogResult = false);
            cancel.IsCancel = true; cancel.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(cancel);
            Loaded += (_, _) => cancel.Focus(); // Enter by accident must not agree
        }
        else { ok.IsDefault = ok.IsCancel = true; }
        var body = new StackPanel { Width = 340 };
        if (title != "") body.Children.Add(t);
        body.Children.Add(n); body.Children.Add(row);
        Content = new Border { Child = body, Background = Ui.Res("Card"), BorderBrush = Ui.Res("Stroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(20, 18, 20, 18) };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    public static bool Ask(Window? owner, string title, string text, string yes) =>
        new Dialog(owner, title, text, yes, Loc.T("Отмена", "Cancel")).ShowDialog() == true;

    public static void Tell(string text) => new Dialog(null, "", text, Loc.T("Понятно", "OK"), null).ShowDialog();
}
