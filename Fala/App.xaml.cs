using System.Windows;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Security.Principal;
namespace Fala;

public partial class App : Application
{
    readonly string id = "Fala2-" + WindowsIdentity.GetCurrent().User!.Value + "-" + System.Diagnostics.Process.GetCurrentProcess().SessionId;
    Mutex? mutex;
    readonly CancellationTokenSource stop = new();
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        mutex = new Mutex(true, id, out bool first);

        if (!first)
        {
            try
            {
                var files = e.Args.Select(p => Path.GetFullPath(p)).ToArray();
                using var c = new NamedPipeClientStream(".", id, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                c.Connect(10000);
                JsonSerializer.Serialize(c, files);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Fala"); }
            Shutdown();
            return;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, x) => { if (x.ExceptionObject is Exception error) Preferences.Log(error); };
        TaskScheduler.UnobservedTaskException += (_, x) => { Preferences.Log(x.Exception); x.SetObserved(); };
        DispatcherUnhandledException += Rescue;
        var w = new MainWindow();
        MainWindow = w;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        w.Show();
        _ = Listen(w, stop.Token);
    }
    readonly Queue<DateTime> errors = [];
    // Save first, then keep running. Give up when errors repeat, because the window is no longer usable.
    void Rescue(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        Preferences.Log(e.Exception);
        (MainWindow as MainWindow)?.AutoSave();
        errors.Enqueue(DateTime.UtcNow);
        while (errors.Peek() < DateTime.UtcNow.AddSeconds(-10))
            errors.Dequeue();
        e.Handled = errors.Count < 5;
        if (errors.Count == 1)
            MessageBox.Show(e.Exception.Message, "Fala", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    async Task Listen(MainWindow w, CancellationToken cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancel);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(5000);
                var paths = await JsonSerializer.DeserializeAsync<string[]>(pipe, cancellationToken: timeout.Token);
                if (paths != null)
                {
                    w.RestoreWindow();
                    if (paths.Length > 0)
                        w.OpenFiles(paths);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Preferences.Log(ex); await Task.Delay(300); }
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        stop.Cancel();
        mutex?.Dispose();
        base.OnExit(e);
    }
}


