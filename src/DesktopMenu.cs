using Microsoft.Win32;

namespace Panny;

/// <summary>"zeithub.panny" in the menu of the desktop. It stays when the docks are closed, so they can be started from there.</summary>
public static class DesktopMenu
{
    const string Key = @"Software\Classes\DesktopBackground\Shell\zeithub.panny";

    public static void Set(bool on)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            if (!on) return;
            var exe = Environment.ProcessPath!;
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("MUIVerb", Loc.T("Доки", "Docks"));
            k.SetValue("Icon", $"\"{exe}\"");
            k.SetValue("SubCommands", ""); // the items are in the "shell" key below
            Add(k, "1show", Loc.T("Показать доки", "Show the docks"), $"\"{exe}\" --show");
            Add(k, "2settings", Loc.T("Настройки", "Settings"), $"\"{exe}\" --settings");
            Add(k, "3quit", Loc.T("Закрыть доки", "Close the docks"), $"\"{exe}\" --quit");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { App.Log(e); }
    }

    static void Add(RegistryKey menu, string id, string text, string command)
    {
        using var k = menu.CreateSubKey($@"shell\{id}");
        k.SetValue("MUIVerb", text);
        using var c = k.CreateSubKey("command");
        c.SetValue("", command);
    }
}
