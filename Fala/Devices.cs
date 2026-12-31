using System.Windows.Controls;
using NAudio.CoreAudioApi;
using NAudio.Wave;
namespace Fala;

public partial class MainWindow
{
    string activeDevice = "", brokenDevice = ""; DateTime nextDevice, failedDevice;
    IWavePlayer OpenDevice(Mixer input)
    {
        activeDevice = "";
        if (!IsTest || Environment.GetEnvironmentVariable("FALA_WASAPI") == "1")
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                using var selected = SelectDevice(enumerator);
                var player = new WasapiOut(selected, AudioClientShareMode.Shared, true, 120);
                try
                {
                    player.Init(input);
                    activeDevice = selected.ID;
                    ApplyDeviceProfile(activeDevice);
                    return player;
                }
                catch { player.Dispose(); throw; }
            }
            catch (Exception e) { Preferences.Log(e); }
        }
        var fallback = new WaveOutEvent { DesiredLatency = 120 };
        try
        {
            fallback.Init(input);
            return fallback;
        }
        catch { fallback.Dispose(); throw; }
    }
    MMDevice SelectDevice(MMDeviceEnumerator en)
    {
        if (prefs.Device != "")
            try
            {
                var d = en.GetDevice(prefs.Device);
                bool active = d.State == DeviceState.Active;
                // Use the default output until a failed device is reconnected or chosen again.
                if (!active)
                    brokenDevice = "";
                if (active && brokenDevice != prefs.Device)
                    return d;
                d.Dispose();
            }
            catch (Exception e) { Preferences.Log(e); }
        return en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }
    void SwitchOutput()
    {
        if (selectedRadio is Station s)
        {
            if (radioCancel != null)
                Tune(s);
        }
        else if (current != null)
            Start(current, output == null ? pendingPlay : Playing, Seek.Value);
    }
    void RecoverDevice(Exception ex, bool resume = true)
    {
        Preferences.Log(ex);
        if (DateTime.UtcNow < failedDevice)
        {
            Stop();
            Error(L("Sprawdź urządzenie audio.", "Check audio output."));
            return;
        }
        failedDevice = DateTime.UtcNow.AddSeconds(6);
        brokenDevice = prefs.Device;
        if (selectedRadio is Station s)
            Tune(s);
        else if (current != null)
            Start(current, resume, reader?.CurrentTime.TotalSeconds ?? Seek.Value);
    }
    void PollDevice()
    {
        if (IsTest || output == null || activeDevice == "" || DateTime.UtcNow < nextDevice)
            return;
        nextDevice = DateTime.UtcNow.AddSeconds(4);
        try
        {
            using var en = new MMDeviceEnumerator();
            using var d = SelectDevice(en);
            if (d.ID != activeDevice)
                SwitchOutput();
        }
        catch (Exception ex) { Preferences.Log(ex); }
    }
    void DeviceMenu(ItemsControl menu)
    {
        var outs = new MenuItem { Header = L("Wyjście dźwięku", "Audio output") + " • WASAPI" };
        menu.Items.Add(outs);
        void Add(string id, string name) => Option(outs, name, () => { prefs.Device = id; brokenDevice = ""; SwitchOutput(); }, prefs.Device == id);
        Add("", L("Domyślne", "Default"));
        try
        {
            using var en = new MMDeviceEnumerator();
            foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                using (d)
                    Add(d.ID, d.FriendlyName);
        }
        catch (Exception e) { Preferences.Log(e); }
        Option(outs, L("Zapisz profil bieżącego wyjścia", "Save profile for current output"), SaveDeviceProfile);
        var norm = new MenuItem { Header = L("Wyrównanie głośności", "Normalization") + " • ReplayGain" };
        menu.Items.Add(norm);
        foreach (var n in new[] { 0, -23, -18, -16, -14 })
            Option(norm, n == 0 ? L("Wyłącz", "Off") : n + " LUFS", () => { prefs.Target = n; ApplyEq(); }, prefs.Target == n);
    }
}
