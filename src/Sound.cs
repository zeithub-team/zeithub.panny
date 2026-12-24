using System.Runtime.InteropServices;

namespace Panny;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
[ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection list);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out int n);
    [PreserveSig] int Item(int i, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioEndpointVolume
{
    void _0(); void _1(); void _2(); void _3();
    [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr context);
    void _5();
    [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
    void _7(); void _8(); void _9(); void _10();
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, IntPtr context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    void _0(); void _1();
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator list);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int n);
    [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10();
    [PreserveSig] int GetProcessId(out uint pid);
    [PreserveSig] int IsSystemSoundsSession();
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float v, IntPtr context);
    [PreserveSig] int GetMasterVolume(out float v);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool on, IntPtr context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool on);
}

/// <summary>Not documented, but this is what every program that switches the output device uses, from Windows 7 on.</summary>
[ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
}

/// <summary>A volume with a mute: a whole device or one program.</summary>
public interface IVolume { int Level { get; set; } bool Muted { get; set; } }

public static class Sound
{
    public sealed record Device(string Id, string Name, bool Current);

    sealed class Master(IAudioEndpointVolume v) : IVolume
    {
        public int Level { get { v.GetMasterVolumeLevelScalar(out var f); return (int)Math.Round(f * 100); } set => v.SetMasterVolumeLevelScalar(Math.Clamp(value, 0, 100) / 100f, 0); }
        public bool Muted { get { v.GetMute(out var m); return m; } set => v.SetMute(value, 0); }
    }

    /// <summary>A browser has several sessions: they are moved together.</summary>
    public sealed class Program : IVolume
    {
        internal readonly List<ISimpleAudioVolume> All = [];
        public string Exe = "", Name = "";
        public string? AppId;
        public int Level { get { All[0].GetMasterVolume(out var f); return (int)Math.Round(f * 100); } set => All.ForEach(v => v.SetMasterVolume(Math.Clamp(value, 0, 100) / 100f, 0)); }
        public bool Muted { get { All[0].GetMute(out var m); return m; } set => All.ForEach(v => v.SetMute(value, 0)); }
    }

    static IMMDeviceEnumerator All => (IMMDeviceEnumerator)new MMDeviceEnumerator();
    static IMMDevice? Default(bool mic) => All.GetDefaultAudioEndpoint(mic ? 1 : 0, 1, out var d) == 0 ? d : null;
    static T? Get<T>(IMMDevice? d) where T : class { var id = typeof(T).GUID; return d != null && d.Activate(ref id, 23, 0, out var o) == 0 ? o as T : null; }

    /// <summary>Null when there is no such device at all.</summary>
    public static IVolume? Volume(bool mic = false)
    {
        try { return Get<IAudioEndpointVolume>(Default(mic)) is { } v ? new Master(v) : null; }
        catch (COMException) { return null; } // the sound service is stopped
    }

    public static List<Device> Devices(bool mic = false)
    {
        var res = new List<Device>();
        try
        {
            string now = "";
            Default(mic)?.GetId(out now);
            if (All.EnumAudioEndpoints(mic ? 1 : 0, 1, out var l) != 0) return res;
            l.GetCount(out int n);
            for (int i = 0; i < n; i++)
                if (l.Item(i, out var d) == 0 && d.GetId(out var id) == 0) res.Add(new(id, Native.DeviceName(d) ?? id, id == now));
        }
        catch (COMException) { }
        return res;
    }

    /// <summary>For music, games and calls alike.</summary>
    public static void Use(string id)
    {
        try { var p = (IPolicyConfig)new PolicyConfigClient(); for (int role = 0; role < 3; role++) p.SetDefaultEndpoint(id, role); }
        catch (Exception e) when (e is COMException or InvalidCastException) { App.Error(Loc.T("Windows не дала сменить устройство.", "Windows did not let the device be changed.")); }
    }

    public static List<Program> Programs()
    {
        var res = new List<Program>();
        try
        {
            if (Get<IAudioSessionManager2>(Default(false)) is not { } m || m.GetSessionEnumerator(out var l) != 0) return res;
            l.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                if (l.GetSession(i, out var o) != 0 || o is not IAudioSessionControl2 c || o is not ISimpleAudioVolume v) continue;
                if (c.GetState(out int state) != 0 || state == 2 || c.IsSystemSoundsSession() == 0 || c.GetProcessId(out uint pid) != 0 || pid == 0) continue;
                var (exe, app) = Native.Process(pid);
                if (exe == null) continue;
                var p = res.Find(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
                if (p == null) res.Add(p = new() { Exe = exe, AppId = app, Name = TrayPanel.NameOf(exe, app, null) });
                p.All.Add(v);
            }
        }
        catch (COMException) { }
        return [.. res.OrderBy(p => p.Name)];
    }
}
