using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.QrCode;

namespace Fala;

public partial class MainWindow
{
    const int PhonePort = 49620;
    TcpListener? phoneListener;
    CancellationTokenSource? phoneStop;
    string phoneUrl = "", phoneCode = "";
    long lastPhoneRequest;

    void StopPhoneRemote()
    {
        phoneStop?.Cancel();
        phoneStop?.Dispose();
        phoneStop = null;
        phoneListener?.Stop();
        phoneListener = null;
        phoneUrl = phoneCode = "";
        Interlocked.Exchange(ref lastPhoneRequest, 0);
    }

    void PhoneRemote()
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up)
            .Select(x => x.GetIPProperties()).OrderByDescending(x => x.GatewayAddresses.Any(y => y.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(x => x.UnicastAddresses).Select(x => x.Address)
            .Where(x => x.AddressFamily == AddressFamily.InterNetwork && IsPrivateLan(x)).Distinct().ToArray();
        if (interfaces.Length == 0)
        {
            Error(L("Brak lokalnego adresu IPv4.", "No private IPv4 address is available."));
            return;
        }
        var root = new DockPanel { Margin = new(18) };
        var w = Dialog(L("Sterowanie z telefonu", "Phone remote"), 590, 565, root);
        w.MinHeight = 550;
        var addresses = new ComboBox { ItemsSource = interfaces, SelectedIndex = 0, Width = 260 };
        if (phoneListener?.LocalEndpoint is IPEndPoint active)
            addresses.SelectedItem = active.Address;
        Row(root).Children.Add(addresses);
        var info = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Margin = new(5) };
        Row(root).Children.Add(info);
        var controls = Row(root);
        Button start = null!, stop = null!;
        var qr = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center };
        var scan = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var connectionStatus = new TextBlock { TextAlignment = TextAlignment.Center, Margin = new(0, 8, 0, 0) };
        start = Btn(controls, "", L("Włącz w sieci lokalnej", "Enable on local network"), "", () =>
        {
            if (addresses.SelectedItem is not IPAddress address || phoneListener != null)
                return;
            try
            {
                phoneListener = new TcpListener(address, PhonePort);
                phoneListener.Start(16);
                var listener = phoneListener;
                var ct = (phoneStop = new()).Token;
                string secret = phoneCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
                phoneUrl = $"http://{address}:{PhonePort}/";
                RefreshPanel();
                _ = Task.Run(() => ServePhone(listener, secret, ct), ct);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
            {
                StopPhoneRemote();
                RefreshPanel();
                Error(L($"Port {PhonePort} jest zajęty. Zamknij program, który go używa, i spróbuj ponownie.",
                    $"Port {PhonePort} is in use. Close the program using it and try again."));
            }
            catch (Exception ex) { StopPhoneRemote(); RefreshPanel(); Error(ex.Message); }
        });
        stop = Btn(controls, "", L("Zatrzymaj", "Stop"), "", () => { StopPhoneRemote(); RefreshPanel(); });
        RenderOptions.SetBitmapScalingMode(qr, BitmapScalingMode.NearestNeighbor);
        var caption = new TextBlock
        {
            Text = L("Połącz telefon z tą samą siecią lokalną i zeskanuj kod. Jeśli nadal czekasz na połączenie, sprawdź Wi-Fi i dostęp Fali w zaporze Windows dla sieci prywatnej.",
                "Connect your phone to the same local network and scan the code. If no connection arrives, check Wi-Fi and allow Fala through Windows Firewall on private networks."),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new(0, 0, 0, 8)
        };
        scan.Children.Add(caption);
        scan.Children.Add(qr);
        scan.Children.Add(connectionStatus);
        root.Children.Add(scan);

        void RefreshConnection()
        {
            long last = Interlocked.Read(ref lastPhoneRequest);
            connectionStatus.Text = last == 0 ? L("Oczekiwanie na połączenie", "Waiting for a connection") :
                L("Ostatnia odpowiedź panelu: ", "Last panel response: ") + new DateTime(last).ToString("T");
        }

        void RefreshPanel()
        {
            bool running = phoneListener != null;
            scan.Visibility = info.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            addresses.IsEnabled = start.IsEnabled = !running;
            stop.IsEnabled = running;
            info.Text = running ? phoneUrl + "\n" + L("Kod dostępu", "Access code") + " • " +
                string.Join(" ", phoneCode.Chunk(4).Select(group => new string(group))) : "";
            qr.Source = running ? CreatePhoneQr(phoneUrl) : null;
            RefreshConnection();
        }

        var refresh = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        refresh.Tick += (_, _) => RefreshConnection();
        w.Closed += (_, _) => refresh.Stop();
        RefreshPanel();
        refresh.Start();
        w.ShowDialog();
    }

    internal static BitmapSource CreatePhoneQr(string url)
    {
        var matrix = new QRCodeWriter().encode(url, BarcodeFormat.QR_CODE, 0, 0);
        const int moduleSize = 7;
        int size = matrix.Width * moduleSize;
        var pixels = new byte[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = matrix[x / moduleSize, y / moduleSize] ? (byte)0 : (byte)255;
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        bitmap.Freeze();
        return bitmap;
    }

    static bool IsPrivateLan(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168);
    }

    internal async Task ServePhone(TcpListener listener, string secret, CancellationToken ct)
    {
        int clients = 0;
        var bound = ((IPEndPoint)listener.LocalEndpoint).Address;
        async Task Respond(TcpClient client)
        {
            try
            {
                using (client)
                    await HandlePhone(client.GetStream(), secret, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
            catch (Exception ex) { Preferences.Log(ex); }
            finally { Interlocked.Decrement(ref clients); }
        }

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                if (client.Client.RemoteEndPoint is not IPEndPoint peer ||
                    !IsPrivateLan(peer.Address) && !(IPAddress.IsLoopback(bound) && IPAddress.IsLoopback(peer.Address)))
                {
                    client.Dispose();
                    continue;
                }
                if (Interlocked.Increment(ref clients) <= 16)
                    _ = Respond(client);
                else
                {
                    client.Dispose();
                    Interlocked.Decrement(ref clients);
                }
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        catch (Exception ex) { Preferences.Log(ex); }
    }

    async Task HandlePhone(NetworkStream stream, string secret, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));
        var input = new byte[8192];
        int used = 0;
        string header = "";
        while (used < input.Length && !header.Contains("\r\n\r\n"))
        {
            int read = await stream.ReadAsync(input.AsMemory(used), limit.Token).ConfigureAwait(false);
            if (read == 0)
                return;
            used += read;
            header = Encoding.ASCII.GetString(input, 0, used);
        }
        if (!header.Contains("\r\n\r\n"))
            return;
        var lines = header.Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length != 3)
            return;
        string code = "200 OK", body = "", type = "application/json";
        string auth = lines.FirstOrDefault(x => x.StartsWith("X-Fala-Code:", StringComparison.OrdinalIgnoreCase))?[12..].Trim() ?? "";
        string path = request[1].Split('?', 2)[0];
        if (request[0] == "GET" && path == "/")
        {
            type = "text/html";
            body = RemotePage;
        }
        else if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(auth), Encoding.ASCII.GetBytes(secret)))
        {
            code = "403 Forbidden";
            body = """{"error":"invalid_code"}""";
        }
        else if (request[0] == "POST" && path == "/api/pair")
            body = """{"connected":true}""";
        else if (request[0] == "POST" && path.StartsWith("/api/", StringComparison.Ordinal))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            body = await Dispatcher.InvokeAsync(() => ApplyPhoneCommand(path.Split('/'), limit.Token), cancellationToken: limit.Token, priority: System.Windows.Threading.DispatcherPriority.Normal).Task.ConfigureAwait(false);
        }
        else
            code = "404 Not Found";
        byte[] data = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {code}\r\nContent-Type: {type}; charset=utf-8\r\nContent-Length: {data.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n"), limit.Token);
        await stream.WriteAsync(data, limit.Token);
        if (!ct.IsCancellationRequested && code == "200 OK")
            Interlocked.Exchange(ref lastPhoneRequest, DateTime.Now.Ticks);
    }

    string ApplyPhoneCommand(string[] parts, CancellationToken ct)
    {
        if (closed || ct.IsCancellationRequested)
            return "{}";
        var stations = prefs.Stations.ToArray();
        bool index = parts.Length == 4 && int.TryParse(parts[3], out _);
        int n = index ? int.Parse(parts[3]) : -1;
        switch (parts[2])
        {
            case "toggle":
                Toggle();
                break;
            case "next":
                Step(1);
                break;
            case "previous":
                Step(-1);
                break;
            case "volume" when n is >= 0 and <= 100:
                Volume.Value = n;
                break;
            case "station" when n >= 0 && n < stations.Length:
                Tune(stations[n]);
                break;
            case "play" when n >= 0 && n < tracks.Count:
                Start(tracks[n]);
                break;
            case "later" when n >= 0 && n < tracks.Count && tracks[n] != current:
                Reorder([tracks[n]], current == null ? 0 : tracks.IndexOf(current) + 1);
                break;
        }
        return JsonSerializer.Serialize(new
        {
            title = Song.Text,
            volume = Volume.Value,
            stations = stations.Select(x => x.Name),
            queue = tracks.Take(500).Select(x => x.Title)
        });
    }

    const string RemotePage = """
        <!doctype html><html lang="pl"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Fala</title><style>body{font:18px system-ui;background:#17222a;color:#fff;max-width:38rem;margin:auto;padding:1rem}button,select,input{font:inherit;margin:.25rem;padding:.65rem;max-width:95%}select{width:95%}</style>
        <h1>Fala</h1>
        <form id="pairing">
          <label for="code">Kod dostępu z Fali</label>
          <input id="code" type="password" autocomplete="off" autocapitalize="off" spellcheck="false">
          <button id="show-code" type="button" aria-controls="code" aria-pressed="false">Pokaż kod</button>
          <button type="submit">Połącz</button>
        </form>
        <noscript>Włącz JavaScript w przeglądarce, aby sterować Falą.</noscript>
        <p id="status" role="status"></p>
        <fieldset id="controls" disabled aria-label="Odtwarzacz">
        <p id="track"></p><button data-action="previous">⏮</button><button data-action="toggle">▶ / Ⅱ</button><button data-action="next">⏭</button>
        <label>Głośność <input id="volume" type="range" min="0" max="100"></label>
        <p>Stacje <select id="station"></select> <button id="tune">Słuchaj</button></p>
        <p>Kolejka <select id="queue"></select> <button id="play">Odtwórz</button> <button id="later">Przenieś jako następny</button></p>
        </fieldset>
        <script>
        const byId = id => document.getElementById(id);
        const status = byId('status'), codeInput = byId('code'), controls = byId('controls');
        const showCode = byId('show-code');
        showCode.onclick = () => {
          const reveal = codeInput.type === 'password';
          codeInput.type = reveal ? 'text' : 'password';
          showCode.textContent = reveal ? 'Ukryj kod' : 'Pokaż kod';
          showCode.setAttribute('aria-pressed', String(reveal));
        };
        codeInput.addEventListener('input', () => { controls.disabled = true; status.textContent = ''; });
        const fill = (id, values) => {
          const select = byId(id), old = select.selectedIndex;
          select.options.length = 0;
          values.forEach((text, i) => select.add(new Option(text, i)));
          if (old >= 0 && old < values.length) select.selectedIndex = old;
        };
        function normalizedCode() {
          return codeInput.value.replace(/[\s-]/g, '').toUpperCase();
        }
        async function request(action, code) {
          const abort = new AbortController();
          const timer = setTimeout(() => abort.abort(), 10000);
          try {
            const response = await fetch('/api/' + action, {method:'POST', headers:{'X-Fala-Code':code}, signal:abort.signal, cache:'no-store'});
            if (response.status === 403) throw new Error('code');
            if (!response.ok) throw new Error('http');
            return await response.json();
          } finally { clearTimeout(timer); }
        }
        function connectionError(error) {
          controls.disabled = true;
          status.textContent = error.message === 'code'
            ? 'Błędny kod. Porównaj go z aktualnym kodem w Fali.'
            : 'Fala nie odpowiedziała. Sprawdź, czy sterowanie jest nadal włączone, i spróbuj ponownie.';
        }
        async function send(action) {
          const code = normalizedCode();
          try {
            const data = await request(action, code);
            if (code !== normalizedCode()) return;
            byId('track').textContent = data.title || 'Brak odtwarzania';
            byId('volume').value = data.volume;
            fill('station', data.stations); fill('queue', data.queue);
          } catch (error) {
            if (code === normalizedCode()) connectionError(error);
          }
        }
        byId('pairing').onsubmit = async event => {
          event.preventDefault();
          const code = normalizedCode();
          controls.disabled = true;
          if (!/^[0-9A-F]{16}$/.test(code)) {
            status.textContent = 'Wpisz wszystkie 16 znaków kodu z Fali (cyfry 0–9 i litery A–F).';
            return;
          }
          status.textContent = 'Łączenie…';
          try {
            await request('pair', code);
            if (code !== normalizedCode()) return;
            status.textContent = 'Połączono z Falą';
            controls.disabled = false;
            await send('state');
          } catch (error) {
            if (code === normalizedCode()) connectionError(error);
          }
        };
        document.querySelectorAll('[data-action]').forEach(button => button.onclick = () => send(button.dataset.action));
        byId('volume').onchange = e => send('volume/' + e.target.value);
        byId('tune').onclick = () => send('station/' + byId('station').selectedIndex);
        byId('play').onclick = () => send('play/' + byId('queue').selectedIndex);
        byId('later').onclick = () => send('later/' + byId('queue').selectedIndex);
        </script></html>
        """;
}
