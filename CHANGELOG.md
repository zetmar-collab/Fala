# 3.1.0

- **Audiobooki**. Wybierz folder, a Fala odtworzy rozdziały razem z plikami w podfolderach, w kolejności 1, 2, 10. Wznów otwiera ostatni folder w zapamiętanym miejscu.
- **Podcasty**. Importuj OPML dodaje kanały bez powtórzeń, także z zagnieżdżonych grup. Eksportuj OPML zapisuje subskrypcje w formacie OPML 2.0. Plik zawiera jawne adresy kanałów.

Windows 10/11 x64. Wybierz Fala.exe lub instalator MSI. Pliki nie mają podpisu cyfrowego. Sumy kontrolne zawiera SHA256.txt.

# 3.0.0

- Radio wykrywa zamarznięty strumień i ponawia połączenie. Klawisze następny i poprzedni przełączają ulubione stacje. Dodano logo, historię stacji i tytułów ICY, dane bufora, zapasowe serwery katalogu i pamięć ostatniego wyszukiwania.
- Nowe widoki Moje listy, Teraz gram, Tekst, Audiobooki, Podcasty i Wyjście. Obsługa wielu zaznaczeń, porządkowania kolejki i list z regułami.
- Wybór wyjścia WASAPI, ReplayGain i adaptacyjne wyrównanie poziomu. Opcjonalne FFmpeg i FFprobe rozszerzają obsługę plików, radia oraz rozdziałów.
- Biblioteka rozpoznaje przeniesione pliki po rozmiarze i dacie, zachowuje historię i pozwala wskazać brakujący plik. Zapisy statystyk działają w tle.
- Poprawiono przywracanie pauzy po błędzie pliku, zapamiętywanie ścieżek offline, obsługę czasu powyżej doby, edycję tagów, obsługę klawiatury, losowanie i zużycie pamięci wizualizatora.
- Odzyskiwanie ustawień, szyfrowane kopie chronione hasłem, ochrona zapisanych adresów przez Windows oraz sprawdzanie wydań i sum SHA-256.

Windows 10/11 x64. Wybierz Fala.exe lub instalator MSI. Pliki nie mają podpisu cyfrowego. Przed aktualizacją zamknij odtwarzacz i skopiuj katalog %LOCALAPPDATA%\Fala. FFmpeg i FFprobe są opcjonalne i nie wchodzą w skład wydania.

# 2.1.1

- Po pauzie lub klawiszu Stop radio zachowuje stację. Play otwiera bieżącą transmisję. W razie zerwania połączenia Fala ponawia odbiór do trzech razy.

# 2.1.0 — 2026-12-15

- Katalog Radio Browser z filtrowaniem nazwy, kraju i tagu. Odtwarzanie, zapis stacji, ulubione i ręczne adresy MP3.

# 2.0.0 — 2026-12-15

- Bezpieczny zapis playlist, numeracja PLS, obsługa błędów importu, poprawione losowanie i cofanie.
- Jedna instancja, przywracanie sesji, klawisze multimedialne, miniatura, zasobnik i wyłącznik czasowy.
- Biblioteka SQLite, foldery, historia, ulubione i albumy.
- Korektor z profilami, balans, limiter, kompensacja, odtwarzanie ciągłe, crossfade i wizualizator.
- Edytor tagów z kopiami i radio MP3 z metadanymi ICY.
- Wersja przenośna i instalator MSI dla Windows x64.

# 1.0.0 — 2026-12-14

Pierwsza wersja odtwarzacza dla Windows x64.
