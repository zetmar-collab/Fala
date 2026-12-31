# 3.3.0

- **Sterowanie z telefonu** otwiera panel z kodu QR. Logowanie akceptuje spacje i małe litery, ma przycisk **Pokaż kod** i rozróżnia błędny kod od braku odpowiedzi.
- **Biblioteka** zachowuje historię i ulubione po przywróceniu z kosza. Dodano oceny, etykiety, porównanie duplikatów i rozbudowane reguły playlist.
- **Audiobooki i podcasty** otrzymały poprawki zapisu postępu i odświeżania RSS. Dodano inteligentne wznawianie, wyłącznik po nagraniu i automatyczne pobieranie.
- **Radio** ma bufor transmisji, harmonogram nagrań i budzik. Dodano historię odsłuchu i wykresy.
- **Ustawienia** obejmują automatyczne kopie, synchronizację przez folder, profile urządzeń, wymianę profili korektora, diagnostykę i tryb samochodowy.

# 3.2.0

Nowości

- **Panel multimediów Windows** pokazuje tytuł, okładkę i postęp oraz obsługuje klawisze i słuchawki.
- **Powtarzanie utworu**. Przycisk przełącza kolejno: wyłączone, cała lista, jeden utwór.
- **Tempo bez zmiany wysokości głosu** w audiobookach i podcastach.
- **Podcasty**: stan odcinka, filtry, odświeżanie wszystkich kanałów, samo pobieranie i usuwanie pobranych plików.
- **Półka audiobooków** z postępem i osobnym tempem każdej książki.
- **Nagrywanie radia** bez ponownej kompresji, z podziałem na utwory dla MP3 i AAC.
- **Statystyki słuchania** za miesiąc, rok i cały okres.
- **Porządki w bibliotece**: usuwanie wpisów, możliwe duplikaty, pokazywanie pliku w Eksploratorze.
- **Okładki z folderu**, gdy plik nie ma własnej.

Poprawki

- Ustawienia zapisują się w trakcie pracy, a nie tylko przy zamknięciu. Nieoczekiwany błąd jest zapisywany w dzienniku i nie zamyka od razu programu.
- Po przenikaniu nie wraca już fragment poprzedniego utworu.
- Uszkodzony plik nie zmienia wybranego wyjścia dźwięku i nie przerywa kolejki.
- Wskazanie przeniesionego pliku łączy historię zamiast zgłaszać błąd.
- Tempo i pozycja audiobooka nie przechodzą na muzykę.
- Radio obsługuje stare serwery SHOUTcast. Tytuły i teksty w Windows-1250 mają polskie znaki.
- Nieudany odczyt tagów nie zastępuje danych w bibliotece. Pliki OneDrive dostępne tylko online są widoczne i nie są pobierane przy skanowaniu.
- Kilka plików otwartych naraz z Eksploratora tworzy jedną kolejkę.
- Listy z plikami na serwerze sieciowym działają po wyrażeniu zgody.
- Kanały RSS do 40 MB i czytelne komunikaty błędów. Serwery Radio Browser są wyszukiwane przez DNS.
- Utwór liczy się jako odtworzony po 30 sekundach lub połowie nagrania. Czas uśpienia komputera nie jest wliczany.
- Biblioteka otwiera się od razu z zapisanymi danymi i śledzi zmiany w folderach.
- Historia tytułów radiowych i odcinków jest szyfrowana. Podpisana Fala przyjmuje tylko aktualizacje tego samego wydawcy.
- Bezpieczeństwo: listy odtwarzania nie mogą łączyć się z serwerem sieciowym bez zgody przez nietypowe ścieżki `\??\`.

Windows 10/11 x64. Wybierz Fala.exe lub instalator MSI. Pliki nie mają podpisu cyfrowego. Sumy kontrolne zawiera SHA256.txt. Przed aktualizacją zamknij odtwarzacz i skopiuj katalog %LOCALAPPDATA%\Fala, bo baza biblioteki dostaje dwie nowe tabele.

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
