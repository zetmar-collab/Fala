using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.IO;
using System.Text.Json;

namespace Fala;

public class Preferences
{
    public static string Home { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fala");
    static string FileName => Path.Combine(Home, "settings.json");
    public bool EqualizerEnabled { get; set; } = true;
    public static void Log(Exception e)
    {
        try
        {
            Directory.CreateDirectory(Home); var path = Path.Combine(Home, "errors.log");
            if (new FileInfo(path) is { Exists: true, Length: > 1000000 }) File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTime.Now:s} {e.GetType().Name} {e.Message}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public List<Station> Stations { get; set; } = [];
    public List<string> Folders { get; set; } = [];
    public string[] Paths { get; set; } = [];
    public int Index { get; set; } = -1;
    public double Position { get; set; }
    public bool Shuffle { get; set; }
    public bool Repeat { get; set; }
    public bool Restore { get; set; } = true;
    public bool WasPlaying { get; set; }
    public bool AutoResume { get; set; }
    public bool Tray { get; set; }
    public bool Pin { get; set; } = true;
    public bool Fade { get; set; } = true;
    public int Crossfade { get; set; }
    public bool Continuous { get; set; } = true;
    public bool Compensate { get; set; } = true;
    public bool Limiter { get; set; } = true;
    public int Balance { get; set; }
    public int Preamp { get; set; }
    public Dictionary<string, float[]> Profiles { get; set; } = new();
    public bool English { get; set; }
    public bool Light { get; set; }
    public int Volume { get; set; } = 70;
    public float[] Gains { get; set; } = new float[10];
    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName));
            if (p?.Gains is { Length: 10 } && p.Gains.All(v => Math.Abs(v) <= 12)) { p.Stations ??= []; p.Folders ??= []; p.Profiles ??= new(); p.Crossfade = Math.Clamp(p.Crossfade, 0, 15); p.Balance = Math.Clamp(p.Balance, -100, 100); p.Preamp = Math.Clamp(p.Preamp, -12, 12); p.Volume = Math.Clamp(p.Volume, 0, 100); return p; }
        }
        catch { }
        return new();
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        string tmp = FileName + Guid.NewGuid();
        File.WriteAllText(tmp, JsonSerializer.Serialize(this));
        File.Move(tmp, FileName, true);
    }
}

public static class Integration
{
    const string ProgId = "Fala.Audio.1", Caps = @"Software\Fala\Capabilities";
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int id, uint flags, nint a, nint b);
    public static bool Registered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
        return key?.GetValue("Fala") as string == Caps;
    }
    public static void Register(bool enable)
    {
        using var apps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        var root = Registry.CurrentUser;
        string prog = @"Software\Classes\" + ProgId;
        if (!enable)
        {
            apps.DeleteValue("Fala", false);
            root.DeleteSubKeyTree(Caps, false);
            root.DeleteSubKeyTree(prog, false);
        }
        else
        {
            string exe = "\"" + Environment.ProcessPath + "\"";
            using var k = root.CreateSubKey(prog);
            k.SetValue("", "Fala");
            using (var icon = k.CreateSubKey("DefaultIcon")) icon.SetValue("", exe + ",0");
            using (var cmd = k.CreateSubKey(@"shell\open\command")) cmd.SetValue("", exe + " \"%1\"");
            using var cap = root.CreateSubKey(Caps);
            cap.SetValue("ApplicationName", "Fala");
            cap.SetValue("ApplicationDescription", "Fala • Odtwarzacz muzyczny / Music player");
            using var assoc = cap.CreateSubKey("FileAssociations");
            foreach (string ext in Library.Audio.Concat(Library.Lists)) assoc.SetValue(ext, ProgId);
            apps.SetValue("Fala", Caps);
        }
        SHChangeNotify(0x08000000, 0, 0, 0);
    }
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint handle, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint handle, int id);
    public static int[] Missing { get; private set; } = [];
    public static Action Bind(nint handle, Action<int> onKey)
    {
        var source = HwndSource.FromHwnd(handle);
        nint Hook(nint h, int msg, nint id, nint param, ref bool handled)
        {
            if (msg == 0x312 && id >= 176 && id <= 179) { handled = true; onKey((int)id); }
            return 0;
        }
        source.AddHook(Hook);
        var bound = Enumerable.Range(176, 4).Where(i => RegisterHotKey(handle, i, 0x4000, (uint)i)).ToArray();
        Missing = Enumerable.Range(176, 4).Except(bound).ToArray(); return () => { foreach (var key in bound) UnregisterHotKey(handle, key); source.RemoveHook(Hook); };
    }
}










