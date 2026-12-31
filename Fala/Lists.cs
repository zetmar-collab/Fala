using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace Fala;

public record Rule(string Genre, bool Favorite, bool Unplayed, string Expression = "")
{
    public bool Includes(Entry e) => !e.Missing && (!Favorite || e.Star) && (!Unplayed || e.Plays == 0) && e.Genre.Contains(Genre ?? "", StringComparison.CurrentCultureIgnoreCase) && SmartRule.Matches(e, Expression);
}
public partial class MainWindow
{
    void Reorder(Track[] selection, int at)
    {
        var set = selection.ToHashSet();
        var ordered = tracks.Where(set.Contains).ToList();
        at -= tracks.Take(at).Count(set.Contains);
        foreach (var t in ordered)
            tracks.Remove(t);
        foreach (var t in ordered)
            tracks.Insert(at++, t);
        Queue.SelectedItems.Clear();
        foreach (var t in ordered)
            Queue.SelectedItems.Add(t);
        history.Clear();
        PrepareNext();
        UpdateInfo();
    }
    void SetupQueue()
    {
        Point origin = default;
        Track? dragging = null;
        Track? Under(object o) => (ItemsControl.ContainerFromElement(Queue, (DependencyObject)o) as ListBoxItem)?.Content as Track;
        Queue.PreviewMouseLeftButtonDown += (_, e) => { origin = e.GetPosition(Queue); dragging = Under(e.OriginalSource); };
        Queue.PreviewMouseMove += (_, e) =>
        {
            if (dragging == null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(Queue) - origin).Length < 7)
                return;
            var t = dragging;
            dragging = null;
            DragDrop.DoDragDrop(Queue, new DataObject("Fala.Queue", Queue.SelectedItems.Contains(t) ? Queue.SelectedItems.Cast<Track>().ToArray() : new[] { t }), DragDropEffects.Move);
        };
        Queue.Drop += (_, e) => { if (e.Data.GetData("Fala.Queue") is Track[] items) { e.Handled = true; Reorder(items, Under(e.OriginalSource) is Track t ? tracks.IndexOf(t) : tracks.Count); } };
        Queue.ContextMenu = new ContextMenu();
        Queue.ContextMenuOpening += (_, _) =>
        {
            var menu = Queue.ContextMenu;
            menu.Items.Clear();
            Option(menu, L("Odtwórz jako następne", "Play next"), () =>
            {
                if (shuffle)
                {
                    shuffle = false;
                    RefreshUI();
                }
                Reorder(Queue.SelectedItems.Cast<Track>().Where(x => x != current).ToArray(), current == null ? 0 : tracks.IndexOf(current) + 1);
            });
            Option(menu, L("Usuń duplikaty", "Remove duplicates"), () =>
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (current != null)
                    seen.Add(current.Location);
                foreach (var t in tracks.ToArray())
                    if (t != current && !seen.Add(t.Location))
                    {
                        tracks.Remove(t);
                        failed.Remove(t);
                    }
                history.Clear();
                PrepareNext();
                UpdateInfo();
            });
            Option(menu, L("Usuń zaznaczone", "Remove selection"), Remove);
            Option(menu, L("Edytuj tagi", "Edit tags"), EditTags);
        };
    }
    void Lists()
    {
        var root = new DockPanel { Margin = new(20) };
        var w = Dialog(L("Kolejka i listy", "Queue and playlists"), 735, 535, root);
        var find = Row(root);
        var query = Input();
        query.Width = 315;
        find.Children.Add(query);
        var matches = new ListBox { Background = Background, Foreground = Foreground };
        void Search() => matches.ItemsSource = tracks.Where(t => (t.Title + " " + t.Artist + " " + t.Album).Contains(query.Text, StringComparison.CurrentCultureIgnoreCase)).Select(t => new { Item = t, Name = t.Artist + "  •  " + t.Title }).ToList();
        matches.DisplayMemberPath = "Name";
        matches.SelectedValuePath = "Item";
        query.TextChanged += (_, _) => Search();
        Search();
        void Play()
        {
            if (matches.SelectedValue is Track t && tracks.Contains(t))
            {
                w.Close();
                Start(t);
            }
        }
        Btn(find, "", L("Odtwórz z kolejki", "Play from queue"), "▶", Play, true);
        matches.MouseDoubleClick += (_, _) => Play();
        var saved = Row(root, Dock.Bottom);
        var combo = new ComboBox { Width = 215, Padding = new(6), VerticalAlignment = VerticalAlignment.Center };
        saved.Children.Add(combo);
        void Refresh()
        {
            combo.ItemsSource = prefs.Lists.Keys.Union(prefs.Rules.Keys).Order().ToList();
            combo.SelectedIndex = 0;
        }
        Refresh();
        async void Use(bool replace)
        {
            if (combo.SelectedItem is not string key)
                return;
            try
            {
                var paths = prefs.Rules.TryGetValue(key, out var rule) ? await Task.Run(() => Catalog.All().Where(rule.Includes).Select(x => x.Path).ToArray()) : prefs.Lists[key];
                if (paths.Length == 0)
                {
                    Error(L("Lista jest pusta.", "Empty playlist."));
                    return;
                }
                if (replace && !paths.Any(System.IO.File.Exists))
                {
                    Error(L("Pliki są niedostępne.", "Files are unavailable."));
                    return;
                }
                if (replace)
                {
                    importVersion++;
                    Stop();
                    tracks.Clear();
                    history.Clear();
                    failed.Clear();
                }
                w.Close();
                await Import(paths, replace);
            }
            catch (Exception e) { Error(e.Message); }
        }
        Btn(saved, "", L("Zastąp kolejkę", "Replace queue"), "▶", () => Use(true));
        Btn(saved, "", L("Dodaj", "Append"), "+", () => Use(false));
        Btn(saved, "", L("Usuń listę", "Delete list"), "−", () => { if (combo.SelectedItem is string key && MessageBox.Show(w, key + "?", "Fala", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { prefs.Lists.Remove(key); prefs.Rules.Remove(key); Refresh(); } });
        var rules = Row(root, Dock.Bottom);
        var genre = Input();
        var star = new CheckBox { Content = L("Ulubione", "Favorites"), Foreground = Foreground };
        var fresh = new CheckBox { Content = L("Niegrane", "Unplayed"), Foreground = Foreground };
        rules.Children.Add(new Label { Content = L("Gatunek", "Genre"), Foreground = Foreground });
        rules.Children.Add(genre);
        foreach (var check in new[] { star, fresh })
        {
            check.Margin = new(8);
            rules.Children.Add(check);
        }
        var advanced = Row(root, Dock.Bottom);
        var expression = Input();
        expression.Width = 380;
        expression.ToolTip = "artist=Anna & year>=2000 | last<=30 & duration<=360 & bitrate>=192";
        advanced.Children.Add(new Label { Content = L("Warunki", "Conditions"), Foreground = Foreground });
        advanced.Children.Add(expression);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is string key && prefs.Rules.TryGetValue(key, out var savedRule))
            {
                genre.Text = savedRule.Genre;
                star.IsChecked = savedRule.Favorite;
                fresh.IsChecked = savedRule.Unplayed;
                expression.Text = savedRule.Expression;
            }
        };
        var bar = Row(root, Dock.Bottom);
        bar.Children.Add(new Label { Content = L("Nazwa listy", "List name"), Foreground = Foreground });
        var name = Input();
        bar.Children.Add(name);
        void SaveList(bool smart)
        {
            var key = name.Text.Trim();
            if (key == "")
                return;
            if ((prefs.Lists.ContainsKey(key) || prefs.Rules.ContainsKey(key)) && MessageBox.Show(w, L("Nadpisać?", "Overwrite?"), key, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return;
            if (smart && !SmartRule.Valid(expression.Text))
            {
                Error(L("Sprawdź warunki listy. Przykład w podpowiedzi pola.", "Check the playlist conditions. See the field tooltip for an example."));
                return;
            }
            prefs.Lists.Remove(key);
            prefs.Rules.Remove(key);
            if (smart)
                prefs.Rules[key] = new(genre.Text.Trim(), star.IsChecked == true, fresh.IsChecked == true, expression.Text.Trim());
            else
                prefs.Lists[key] = tracks.Select(x => x.Location).ToArray();
            Refresh();
            combo.SelectedItem = key;
        }
        Btn(bar, "", L("Zapisz kolejkę", "Save queue"), "+", () => SaveList(false));
        Btn(bar, "", L("Zapisz reguły", "Save smart list"), "+", () => SaveList(true));
        root.Children.Add(matches);
        w.Loaded += (_, _) => query.Focus();
        w.ShowDialog();
    }
}
