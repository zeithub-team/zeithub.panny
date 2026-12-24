using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using static PannySetup.Setup;

namespace PannySetup;

public partial class UninstallWindow : Window
{
    bool _done;

    public UninstallWindow()
    {
        InitializeComponent();
        Ask.Text = T("Удалить ", "Uninstall ");
        Info.Text = T("Программа, её ярлыки и автозапуск будут удалены. Твои файлы и программы останутся на месте.", "The app, its shortcuts and autostart will be removed. Your files and programs stay where they are.");
        DataBox.Content = T("Удалить и настройки доков", "Also remove the settings of the docks");
        CancelBtn.Content = T("Отмена", "Cancel");
        MainBtn.Content = T("Удалить", "Uninstall");
    }

    async void Main_Click(object s, RoutedEventArgs e)
    {
        if (_done) { Close(); return; }
        MainBtn.IsEnabled = CancelBtn.IsEnabled = false;
        bool data = DataBox.IsChecked == true;
        try
        {
            await Task.Run(() => Uninstall(data));
            _done = true;
            Info.Text = T("zeithub.panny удалён.", "zeithub.panny is uninstalled.") + (data ? "" : T(" Настройки доков сохранены.", " The settings of the docks were kept."));
            DataBox.Visibility = CancelBtn.Visibility = Visibility.Collapsed;
            MainBtn.Content = T("Закрыть", "Close");
        }
        catch (Exception x) { Info.Text = T("Не удалось удалить: ", "Could not uninstall: ") + x.Message; CancelBtn.IsEnabled = true; }
        MainBtn.IsEnabled = true;
    }

    void Cancel_Click(object s, RoutedEventArgs e) => Close();

    void Drag(object s, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
}
