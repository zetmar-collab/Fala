using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Fala;

public partial class MainWindow
{
    internal static Track[] BookTracks(string folder)
    {
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException(folder);
        var order = Comparer<string>.Create((a, b) => CultureInfo.CurrentCulture.CompareInfo.Compare(
            a, b, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering));
        return Library.Expand(folder, sorted: false).OrderBy(path => path, order)
            .ThenBy(path => path, StringComparer.Ordinal).Select(path => new Track(path).Read()).ToArray();
    }

    void RememberBook()
    {
        if (!prefs.Books || current == null || reader == null || prefs.LastBookFolder.Length == 0)
            return;
        var folder = prefs.LastBookFolder;
        if (current.Location.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase))
            prefs.BookFiles[folder] = current.Location;
    }

    internal async Task PlayBook(string folder, Track[] chapters, double speed)
    {
        if (chapters.Length == 0 || closed)
            return;
        importVersion++;
        Stop();
        prefs.LastBookFolder = folder;
        prefs.Books = true;
        prefs.Speed = speed;
        shuffle = repeat = false;
        history.Clear();
        failed.Clear();
        skipped = 0;
        tracks.Clear();
        foreach (var chapter in chapters)
            tracks.Add(chapter);
        var last = prefs.BookFiles.GetValueOrDefault(folder);
        var start = chapters.FirstOrDefault(t => string.Equals(t.Location, last, StringComparison.OrdinalIgnoreCase)) ?? chapters[0];
        RefreshUI();
        _ = Catalog.QueueWrite(() => Catalog.Store(chapters));
        await LoadSong(start, true, -1);
    }

    void BookPicker(DockPanel root, Window w, ComboBox rate)
    {
        var row = Row(root);
        var recent = prefs.LastBookFolder;
        async void OpenFolder(string folder)
        {
            row.IsEnabled = false;
            try
            {
                var files = await Task.Run(() => BookTracks(folder));
                if (!w.IsVisible)
                    return;
                if (files.Length == 0)
                {
                    MessageBox.Show(w, L("W tym folderze nie znaleziono plików audio.", "No audio files found in this folder."), "Fala");
                    return;
                }
                var speed = rate.SelectedItem is double value ? value : 1;
                w.Close();
                await PlayBook(folder, files, speed);
            }
            catch (Exception ex) { Error(ex.Message); }
            finally { row.IsEnabled = true; }
        }
        var label = L("Wybierz folder audiobooka", "Choose audiobook folder");
        Btn(row, "\uE8B7", label, L("Zastąp kolejkę rozdziałami i odtwórz", "Replace queue and play chapters"), () =>
        {
            var picker = new OpenFolderDialog { Title = label };
            if (recent.Length > 0)
                picker.InitialDirectory = recent;
            if (picker.ShowDialog(w) == true)
                OpenFolder(picker.FolderName);
        }, true);
        if (recent.Length > 0)
        {
            Btn(row, "\uE768", L("Wznów", "Resume"), recent, () => OpenFolder(recent));
            row.Children.Add(new TextBlock
            {
                Text = Path.GetFileName(recent),
                ToolTip = recent,
                MaxWidth = 210,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        Row(root).Children.Add(new TextBlock
        {
            Text = L("Folder zastąpi kolejkę. Rozdziały z podfolderów też zostaną odtworzone.",
            "The folder replaces the queue and includes chapters in subfolders.")
        });
    }
}
