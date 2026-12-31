using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using System.IO;
using System.Windows.Media.Imaging;
namespace Fala;

public record Tags(string Title, string Artist, string Album, string Genre, uint Year, string? Artwork)
{
    public void Write(string path, bool backup, DateTime? expected = null, long? size = null)
    {
        if (!Library.Audio.Contains(Path.GetExtension(path).ToLowerInvariant()))
            throw new InvalidDataException("Audio");
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var tmp = Path.Combine(directory, Guid.NewGuid() + Path.GetExtension(path));
        var original = File.GetLastWriteTimeUtc(path);
        if (expected.HasValue && (expected != original || size != null && new FileInfo(path).Length != size))
            throw new IOException("File changed");
        File.Copy(path, tmp);
        try
        {
            using (var f = TagLib.File.Create(tmp))
            {
                var tag = f.Tag;
                tag.Title = Title;
                tag.Performers = Artist.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                tag.Album = Album;
                tag.Genres = Genre.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                tag.Year = Year;
                if (Artwork != null)
                {
                    if (new FileInfo(Artwork).Length > 24000000)
                        throw new InvalidDataException("24 MB");
                    using var stream = File.OpenRead(Artwork);
                    var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    if (!Track.ValidSize(frame.PixelWidth, frame.PixelHeight))
                        throw new InvalidDataException("Cover");
                    var pic = new TagLib.Picture(Artwork) { Type = TagLib.PictureType.FrontCover };
                    tag.Pictures = [pic, .. tag.Pictures.Where(x => x.Type != TagLib.PictureType.FrontCover)];
                }
                f.Save();
            }
            using (var verify = TagLib.File.Create(tmp))
                if (verify.Properties.Duration <= TimeSpan.Zero)
                    throw new InvalidDataException("Audio");
            if (original != File.GetLastWriteTimeUtc(path))
                throw new IOException("File changed");
            File.Replace(tmp, path, backup ? path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmssfff") + ".bak" : null);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
public partial class MainWindow
{
    void EditTags()
    {
        if (Queue.SelectedItem is not Track track)
        {
            Error(L("Zaznacz utwór.", "Select a track."));
            return;
        }
        var p = track.Location;
        try
        {
            var initial = new FileInfo(p);
            var timestamp = initial.LastWriteTimeUtc;
            var length = initial.Length;
            var root = new DockPanel { Margin = new(20) };
            var w = Dialog(L("Edytor tagów", "Tag editor"), 555, 535, root);
            TextBox Field(string caption, string value)
            {
                var row = Row(root);
                row.Children.Add(new TextBlock { Text = caption, Width = 125, VerticalAlignment = VerticalAlignment.Center });
                var box = Input(value);
                box.Width = 328;
                row.Children.Add(box);
                return box;
            }
            TextBox title, artist, album, genre, year;
            using (var file = TagLib.File.Create(p))
            {
                var tag = file.Tag;
                title = Field(L("Tytuł", "Title"), tag.Title ?? "");
                artist = Field(L("Wykonawca", "Artist"), tag.JoinedPerformers ?? "");
                album = Field("Album", tag.Album ?? "");
                genre = Field(L("Gatunek", "Genre"), tag.JoinedGenres ?? "");
                year = Field(L("Rok", "Year"), tag.Year.ToString());
            }
            bool busy = false;
            w.Closing += (_, e) => e.Cancel = busy;
            string? cover = null;
            var bar = Row(root);
            var label = new TextBlock { MaxWidth = 235, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Btn(bar, "\uEB9F", L("Wybierz okładkę", "Choose cover"), "JPG / PNG", () => { var d = new OpenFileDialog { Filter = "PNG, JPEG|*.jpg;*.jpeg;*.png" }; if (d.ShowDialog(w) == true) { cover = d.FileName; label.Text = Path.GetFileName(cover); } });
            bar.Children.Add(label);
            Btn(Row(root), "", L("Uzupełnij z plików", "Suggest from files"), "", async () =>
            {
                try
                {
                    var suggestion = await Task.Run(() => SuggestTags(p));
                    if (!w.IsVisible)
                        return;
                    if (title.Text.Length == 0)
                        title.Text = suggestion.Title;
                    if (artist.Text.Length == 0)
                        artist.Text = suggestion.Artist;
                    if (album.Text.Length == 0)
                        album.Text = suggestion.Album;
                    if (year.Text == "0" && suggestion.Year > 0)
                        year.Text = suggestion.Year.ToString();
                    if (cover == null && suggestion.Artwork is { } art)
                    {
                        cover = art;
                        label.Text = Path.GetFileName(art);
                    }
                }
                catch (Exception ex) { Error(ex.Message); }
            });
            var copy = new CheckBox { IsChecked = true, Content = L("Zachowaj kopię oryginału (.bak)", "Keep original backup (.bak)"), Foreground = Foreground };
            Row(root).Children.Add(copy);
            Btn(Row(root), "\uE74E", L("Zapisz w pliku", "Save to file"), "TagLib", async () =>
            {
                if (!uint.TryParse(year.Text == "" ? "0" : year.Text, out var y) || y > 9999)
                {
                    Error(L("Sprawdź rok.", "Check the year."));
                    return;
                }
                var now = current;
                bool resume = Playing;
                double pos = Seek.Value;
                bool reopen = now?.Location == p;
                if (reopen)
                    Stop();
                else if (scheduled?.Location == p)
                {
                    scheduled = null;
                    plan++;
                    stream?.Prepare(null, 0);
                }
                try
                {
                    // The whole file is copied first, which takes a while for long recordings.
                    root.IsEnabled = false;
                    busy = true;
                    var tags = new Tags(title.Text, artist.Text, album.Text, genre.Text, y, cover);
                    bool backup = copy.IsChecked == true;
                    var same = tracks.Where(x => x.Location == p).ToArray();
                    await Task.Run(() =>
                    {
                        tags.Write(p, backup, timestamp, length);
                        foreach (var t in same)
                            t.Read();
                    });
                    foreach (var t in same)
                        t.Notify();
                    busy = false;
                    _ = Catalog.QueueWrite(() => Catalog.Store([track], false));
                    w.Close();
                }
                catch (IOException ex) when (ex.Message == "File changed") { busy = false; w.Close(); if (MessageBox.Show(this, L("Plik zmienił się. Wczytać aktualne tagi?", "File changed. Reload tags?"), "Fala", MessageBoxButton.YesNo) == MessageBoxResult.Yes) _ = Dispatcher.InvokeAsync(EditTags); }
                catch (Exception ex) { Error(ex.Message); }
                finally { busy = false; root.IsEnabled = true; if (reopen && current == null && station == null && !closed) Start(now!, resume, pos); else PrepareNext(); }
            }, true);
            w.ShowDialog();
        }
        catch (Exception ex) { Error(ex.Message); }
    }
}
