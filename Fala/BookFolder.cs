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
        return Library.Expand(folder, sorted: false).OrderBy(path => path, Library.Natural)
            .ThenBy(path => path, StringComparer.Ordinal).Select(path => new Track(path).Read()).ToArray();
    }

    bool BookMode => current != null && prefs.IsBook(current.Location);
    double ResumePosition(string path)
    {
        double seconds = prefs.Positions.GetValueOrDefault(path);
        if (!prefs.SmartResume || !prefs.PositionDates.TryGetValue(path, out var saved))
            return seconds;
        var gap = DateTime.UtcNow - saved;
        return Math.Max(0, seconds - (gap.TotalDays >= 1 ? 15 : gap.TotalMinutes >= 10 ? 5 : 0));
    }
    void RememberBook()
    {
        if (!BookMode || current == null || reader == null)
            return;
        var path = current.Location;
        double position = seekTarget ?? reader.CurrentTime.TotalSeconds;
        position = reader.TotalTime.TotalSeconds - position < 1 ? 0 : position;
        if (prefs.Positions.GetValueOrDefault(path) != position)
        {
            prefs.Positions[path] = position;
            prefs.PositionDates[path] = DateTime.UtcNow;
        }
        if (prefs.BookOf(current.Location) is not BookInfo book)
            return;
        prefs.BookFiles[book.Folder] = current.Location;
        var chapters = tracks.Where(x => Preferences.Under(x.Location, book.Folder)).ToList();
        if (chapters.Count >= book.Chapters)
        {
            book.Chapters = chapters.Count;
            book.Chapter = chapters.IndexOf(current) + 1;
        }
    }

    internal async Task PlayBook(string folder, Track[] chapters, double speed)
    {
        if (chapters.Length == 0 || closed)
            return;
        importVersion++;
        Stop();
        prefs.LastBookFolder = folder;
        var book = prefs.Shelf.Find(x => x.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
        if (book == null)
            prefs.Shelf.Add(book = new()
            {
                Folder = folder
            });
        book.Speed = Math.Clamp(speed, .5, 3);
        book.Chapters = chapters.Length;
        book.Opened = DateTime.UtcNow;
        book.Finished = false;
        shuffle = repeat = repeatOne = false;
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

    string Describe(BookInfo book)
    {
        var text = Path.GetFileName(Path.TrimEndingDirectorySeparator(book.Folder));
        text = (text.Length > 0 ? text : book.Folder) + $"   •   {book.Speed:0.##}×";
        if (book.Finished)
            return text + "   •   ✓ " + L("Przesłuchana", "Finished");
        if (book.Chapters > 0)
            text += "   •   " + L("Rozdział ", "Chapter ") + book.Chapter + "/" + book.Chapters;
        if (prefs.BookFiles.TryGetValue(book.Folder, out var file) && prefs.Positions.GetValueOrDefault(file) is > 0 and var position)
            text += "   •   " + Track.Time(position);
        return text;
    }

    void BookPicker(DockPanel root, Window w, ComboBox rate)
    {
        var row = Row(root);
        var recent = prefs.LastBookFolder;
        async void OpenFolder(string folder, double? own = null)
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
                var speed = own ?? (rate.SelectedItem is double value ? value : 1);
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
        var shelf = Rows();
        shelf.Height = 150;
        void Fill() => shelf.ItemsSource = prefs.Shelf.OrderByDescending(x => x.Opened).Select(x => new ListBoxItem { Tag = x, Content = Describe(x), ToolTip = x.Folder }).ToList();
        BookInfo? Chosen() => (shelf.SelectedItem as ListBoxItem)?.Tag as BookInfo;
        void Resume()
        {
            if ((Chosen() ?? prefs.Shelf.MaxBy(x => x.Opened)) is BookInfo book)
                OpenFolder(book.Folder, book.Speed);
        }
        shelf.MouseDoubleClick += (_, _) => { if (Chosen() != null) Resume(); };
        Btn(row, "\uE768", L("Wznów", "Resume"), L("Zaznaczona lub ostatnia książka", "Selected or latest book"), Resume);
        Btn(row, "", L("Zdejmij z półki", "Remove from shelf"), L("Pliki zostają na dysku", "Files stay on the disk"), () =>
        {
            if (Chosen() is not BookInfo book || MessageBox.Show(w, L("Zdjąć książkę z półki i zapomnieć postęp? Pliki zostaną na dysku.", "Remove this book and forget its progress? The files stay on the disk."),
                "Fala", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            prefs.RemoveBook(book);
            Fill();
            UpdateInfo();
        });
        Fill();
        DockPanel.SetDock(shelf, Dock.Top);
        root.Children.Add(shelf);
        Row(root).Children.Add(new TextBlock
        {
            Text = L("Folder zastąpi kolejkę. Rozdziały z podfolderów też zostaną odtworzone.",
            "The folder replaces the queue and includes chapters in subfolders.")
        });
    }
}
