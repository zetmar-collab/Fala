using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Fala;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Tests;

// Preferences.Home is process-wide, so every test gets its own directory and tests run one at a time.
public sealed class TestHome : IDisposable
{
    public string Folder { get; } = Preferences.Home = Directory.CreateTempSubdirectory("FalaTest").FullName;
    public string File(string name) => Path.Combine(Folder, name);
    public string Sample(string name)
    {
        var target = File(name);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        System.IO.File.Copy("Sample/test.mp3", target, true);
        return target;
    }
    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public static class Desktop
{
    static readonly Lazy<Dispatcher> ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    [ModuleInitializer]
    public static void FindRepository()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "Sample")))
            dir = dir.Parent;
        Directory.SetCurrentDirectory(dir!.FullName);
    }
    public static void Check(bool ok, string name) => Assert.True(ok, name);
    public static Task Run(Func<Task> test) => ui.Value.InvokeAsync(test).Task.Unwrap();
}
