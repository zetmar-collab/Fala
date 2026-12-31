# Fala 3.3.0 dla Windows x64

Odtwarzacz muzyki i radia internetowego z biblioteką SQLite, 10-pasmowym korektorem, płynnymi przejściami i katalogiem Radio Browser. Interfejs po polsku i angielsku, z jasnym i ciemnym motywem.

**[Pobierz Fala.exe](https://github.com/zetmar-collab/Fala/releases/download/v3.3.0/Fala.exe)** · [Instalator MSI](https://github.com/zetmar-collab/Fala/releases/download/v3.3.0/Fala-3.3.0-x64.msi) · [Sumy SHA-256](https://github.com/zetmar-collab/Fala/releases/download/v3.3.0/SHA256.txt)

![Fala – odtwarzacz i korektor](docs/screenshots/preview.png)

[Radio Browser](docs/screenshots/Radio.png) · [Jasny motyw](docs/screenshots/light.png) · [Miniodtwarzacz](docs/screenshots/Mini.png) · [Dźwięk](docs/screenshots/Studio.png)

## Uruchamianie i aktualizacja

Wybierz jeden sposób uruchamiania. Wersja przenośna to `dist/Fala.exe`. Instalator `dist/Fala-<wersja>-x64.msi` umieszcza aplikację w katalogu użytkownika i dodaje skrót w menu Start. Obie wersje zawierają środowisko .NET i korzystają z tych samych ustawień. Wymagany jest Windows 10 lub 11 x64 z dostępnymi składnikami multimedialnymi i systemowym SQLite.

Przed aktualizacją zamknij Falę także w zasobniku. Uruchom nowszy pakiet MSI, aby zastąpić poprzednią instalację MSI. Wersję przenośną aktualizuje się przez podmianę EXE. W ⚙ możesz sprawdzić wydanie na GitHubie lub włączyć sprawdzanie przy starcie. Pobieranie MSI wymaga potwierdzenia. Program porównuje SHA-256 z metadanymi GitHuba i weryfikuje podpis w Windows. Przy braku zaufanego podpisu domyślnie odrzuca plik. Instalację uruchamiasz samodzielnie. Pliki nie mają podpisu cyfrowego. Sumy SHA-256 są w `dist/SHA256.txt`.

W ustawieniach ⚙ wybierz **Zarejestruj Falę w Windows**, a w systemowym oknie aplikacji domyślnych wybierz rozszerzenia. Rejestracja dotyczy bieżącego użytkownika. Przed przeniesieniem programu, przejściem z wersji przenośnej na MSI lub odinstalowaniem wybierz inny domyślny odtwarzacz i użyj **Wyrejestruj Falę**. Po przeniesieniu zarejestruj ponownie.

## Nowości w 3.2

- **Panel multimediów Windows** pokazuje utwór i okładkę oraz obsługuje klawisze multimedialne i słuchawki. Gdy panel jest niedostępny, działają skróty globalne.
- **Powtarzanie** ma trzy stany: wyłączone, lista, jeden utwór.
- **Półka audiobooków** pokazuje rozdział, czas i tempo każdej książki. Dwuklik wznawia. **Zdejmij z półki** usuwa postęp, ale nie pliki.
- **Podcasty** oznaczają odcinki jako nowe ●, rozpoczęte ◐ i przesłuchane ✓. Strzałka ↓ oznacza pobrany plik. **Odśwież wszystkie** zbiera do 50 najnowszych odcinków z każdego kanału.
- **Nagrywanie radia**. Podczas słuchania pojawia się przycisk nagrywania. Dane trafiają bez zmian do `Muzyka\Fala\nazwa stacji`. MP3 i AAC są dzielone według tytułów nadawanych przez stację, więc granice utworów są przybliżone. Ogg i HLS tworzą jeden plik. Nagranie kończy się przy pauzie, zmianie stacji, 4 GB lub gdy na dysku zostanie mniej niż 1 GB. Nagrywaj tylko na własny użytek i zgodnie z prawem.
- [Statystyki](docs/screenshots/Statistics.png) pokazują czas słuchania i najczęściej odtwarzane pozycje. Miesiąc i rok liczą się od wersji 3.2. Radio nie jest wliczane.
- **Biblioteka** pozwala usuwać wpisy bez usuwania plików, przywracać je, znajdować możliwe duplikaty i pokazywać plik w Eksploratorze.

## Nowości w 3.1

- [Audiobooki](docs/screenshots/Books.png) → **Wybierz folder audiobooka**. Po wybraniu niepustego folderu Fala zastępuje kolejkę rozdziałami, stawia książkę na półce i odtwarza je kolejno bez losowania i powtarzania. Uwzględnia podfoldery i kolejność liczbową nazw. **Wznów** otwiera zaznaczoną lub ostatnią książkę. Po ponownym wybraniu innej książki wrócisz do zapamiętanego rozdziału i czasu.
- [Podcasty](docs/screenshots/Podcasts.png) → **Importuj OPML**. Wybierz plik OPML lub XML. Program łączy subskrypcje z istniejącymi, pomija powtórzenia i wczytuje kanały z grup jako jedną listę. Wybierz kanał i kliknij **Subskrybuj / odśwież**, aby pobrać odcinki.
- **Eksportuj OPML** zapisuje nazwy i adresy kanałów w OPML 2.0 bez pobranych nagrań. Adresy są jawne i mogą zawierać prywatne tokeny. Przechowuj plik w bezpiecznym miejscu.

## Funkcje odtwarzacza

- **Moje listy** (Ctrl+F) wyszukuje w kolejce. Wpisz nazwę i zapisz kolejkę albo reguły oparte na gatunku, ulubionych i liczbie odtworzeń. Reguły są przeliczane przy otwieraniu listy. Zaznacz pliki z Ctrl lub Shift, przeciągnij je albo użyj menu pod prawym przyciskiem, żeby ustawić następny utwór lub usunąć duplikaty.
- **Teraz gram** (F11) wyświetla okładkę, tytuł, parametry toru audio i wizualizację. Ruch myszą przywraca przyciski. Esc zamyka okno.
- **Tekst** otwiera plik LRC o tej samej nazwie co utwór lub tekst z tagu. Dwuklik w zsynchronizowany wiersz przewija nagranie.
- **Audiobooki** zapisują pozycję osobno dla każdego pliku. Tempo od 0,5 do 3× nie zmienia wysokości głosu i dotyczy tylko książek, podcastów i kolejek oznaczonych jako audiobook. Aby oznaczyć bieżącą kolejkę, zaznacz opcję, wybierz tempo i kliknij Zastosuj. Audiobooki nie używają przenikania. Dwuklik wybiera zakładkę lub rozdział.
- **Podcasty** przyjmują adres kanału RSS z elementami enclosure. Wybierz odcinek i kliknij Odtwórz lub Tylko pobierz. Fala pamięta pozycję i przechowuje odcinki do 512 MiB każdy w podkatalogu Podcasts. Pobieraj materiały, do których masz prawa.
- **Wyjście** pozwala wybrać urządzenie WASAPI lub ustawienie domyślne. W razie problemu aplikacja może przejść na WaveOut. Wyrównanie poziomu używa ReplayGain utworu lub szacuje głośność z okien 400 ms. Jest to przybliżony poziom LUFS. Funkcja jest domyślnie wyłączona.
- **Biblioteka** sortuje albumy według wykonawcy albumu, płyty i numeru utworu. Gdy w skanowanych folderach wykryje jednoznaczną zgodność rozmiaru i czasu zmiany z brakującym wpisem, przenosi historię. Ten mechanizm nie porównuje zawartości. W filtrze Brakujące użyj Wskaż plik, by poprawić ścieżkę ręcznie.
- **Kopia danych** w ⚙ obejmuje ustawienia, kolejkę, profile, stacje, zakładki, subskrypcje, listy i dane biblioteki. Nie zawiera plików multimedialnych. Zachowaj hasło do pliku .fala. Przywracaj wyłącznie własne kopie. Przed zastąpieniem danych program tworzy kopię undo w katalogu Fali z tym samym hasłem. Następnie otwórz program ponownie.
- **Opcjonalne dekodery**. Umieść zaufane ffmpeg.exe i ffprobe.exe obok Fala.exe lub w PATH, a następnie uruchom Falę ponownie. Dodatkowe formaty obejmują Ogg Vorbis, Opus, APE, ALAC, M4B, radio AAC/AAC+, Ogg, Opus i nieszyfrowane HLS z segmentami MPEG-TS. Obsługa zależy od kompilacji FFmpeg. W przypadku ręcznych adresów HLS użyj końcówki .m3u8. Kontenery fMP4 i szyfrowane HLS nie są obsługiwane.

## Nowości w 3.3

- W ustawieniach ⚙ znajdziesz inteligentne wznawianie, wyłącznik po 1, 3 lub 5 nagraniach, pobieranie podcastów, harmonogram radia i budzik. Harmonogramy działają, gdy Fala jest uruchomiona. Bufor radia przechowuje do dwóch minut bieżącej transmisji.
- Biblioteka ma kosz z indywidualnym przywracaniem, porównanie identycznych plików i parametrów możliwych duplikatów oraz oceny i etykiety. W edytorze tagów możesz uzupełnić puste pola danymi z nazwy pliku, sąsiednich nagrań i okładki z folderu. Przed zapisem sprawdź sugestie w formularzu.
- W regułach list możesz używać warunków takich jak `artist=Anna & duration<=360 | year>=2020 & bitrate>=192`. `&` łączy warunki w grupie, a `|` rozdziela grupy. Długość podawaj w sekundach, bitrate w kb/s, a `last` oznacza liczbę dni od ostatniego odsłuchu.
- W menu wyjścia WASAPI można zapisać ustawienia bieżącego urządzenia. Panel **Dźwięk** importuje i eksportuje pasma korektora jako JSON. Historia i wykresy zbierają szczegółowe dane od tej kompilacji, w tym czas słuchania radia.
- Automatyczną kopię ustawisz w ⚙. Hasło jest chronione przez konto Windows, a Fala sprawdza poprawność nowego archiwum przed rotacją starszych kopii.
- Sterowanie z telefonu korzysta z lokalnej sieci IPv4 i protokołu HTTP na porcie TCP 49620. Po włączeniu zeskanuj aktualny kod QR aparatem telefonu w tej samej sieci. W panelu wpisz osobny kod dostępu z Fali i wybierz **Połącz**. Przycisk **Pokaż kod** pozwala sprawdzić wpisane znaki. Jeśli aplikacja nadal czeka na połączenie, sprawdź Wi-Fi telefonu i zezwolenie dla uruchomionej Fali w zaporze Windows dla sieci prywatnej. Używaj go w zaufanej sieci. W tym samym menu są tryb samochodowy i diagnostyka.
- Synchronizacja wymienia postęp, zakładki i zapisane listy przez zaufany folder. Ścieżki pod systemowym folderem **Muzyka** i katalogiem podcastów są dopasowywane do komputera. Pozostałe ścieżki muszą być dostępne pod tym samym adresem. Przy tej samej nazwie listy Fala zachowuje lokalną wersję.

## Odtwarzanie

Przeciągnij pliki, folder lub listę do okna. Pierwszy dostępny utwór odtwarzany jest po odczytaniu jego tagów. Następne pliki dodawane są partiami. Kolejne otwarcie muzyki z Eksploratora przekazuje ją do działającego okna i uruchamia pierwszy dodany utwór. Dwuklik w kolejce odtwarza utwór. Kosz usuwa zaznaczoną pozycję z kolejki, krzyżyk czyści kolejkę po potwierdzeniu.

- Obsługiwane pliki to MP3, WAV, FLAC, M4A, AAC, WMA, AIF i AIFF. Zależą od dostępnych dekoderów Windows. Silnik wyprowadza sygnał stereo 44,1 kHz.
- Import list M3U, M3U8 i PLS obejmuje ścieżki lokalne, także względne. Pliki z serwera sieciowego wymagają zgody, bo Windows może wysłać mu dane logowania. Zgoda nie jest potrzebna dla serwera, z którego pochodzi lista. Limit wynosi 16 MiB. Zapis M3U i M3U8 używa pełnych ścieżek i UTF-8. Błędy odczytu trafiają do lokalnego dziennika.
- Po zamknięciu wraca ostatnia kolejka z pozycją utworu. Domyślnie muzyka czeka na Play. W ⚙ można włączyć automatyczne wznowienie lub wyłączyć przywracanie. Otwarcie nowego pliku z Eksploratora przy starcie rozpoczyna nową sesję.
- Strzałka w dół na górnym pasku otwiera miniaturę. Pinezka przełącza tryb zawsze na wierzchu. W ⚙ włącz minimalizację do zasobnika i używaj prawego przycisku na ikonie Fali.
- Wyłącznik czasowy w ⚙ zatrzymuje muzykę po 15, 30, 45 lub 60 minutach. Można włączyć wyciszanie w ostatniej minucie.
- PL/EN przełącza język. Słońce lub księżyc przełącza motyw.

## Biblioteka, edycja i radio

**Biblioteka** przechowuje zaimportowane pliki oraz indeks folderów dodanych w jej oknie. Fala śledzi zmiany w folderach i odświeża bibliotekę po kilku sekundach. Pełne skanowanie działa co 30 minut, a co 5 minut, gdy folderu nie da się śledzić. Przerwanie skanowania zachowuje wcześniejsze wpisy. Wyszukuj według tytułu, wykonawcy, albumu lub gatunku. Dwuklik odtwarza utwór, gwiazdka oznacza ulubione. Filtr albumów pokazuje okładki, a strzałki zmieniają strony. Kliknięcie karty dodaje album do kolejki i uruchamia pierwszy utwór. Wyniki wyszukiwania oraz automatyczne zestawienia ulubionych, ostatnich i najczęściej odtwarzanych można zapisać jako listy. Licznik godzin dotyczy przefiltrowanych wyników.

**Ołówek** w kolejce otwiera edytor tagów. Wybierz utwór i zmień tytuł, wykonawcę, album, gatunek, rok lub okładkę PNG/JPEG. Wielu wykonawców i gatunki oddziel średnikiem. Zapis zmienia plik źródłowy. Domyślnie pozostaje kopia .bak obok oryginału. Możliwość zapisu zależy od formatu i uprawnień.

**Sterowanie radiem** — Spacja i klawisz Play/Pause wstrzymują radio. Po pauzie lub multimedialnym Stop klawisz Play łączy się z tą samą stacją na żywo. Esc w głównym oknie kończy sesję radiową. Po przerwaniu strumienia Fala podejmuje do trzech prób ponownego połączenia. Brak danych MP3 przez 8 s również uruchamia ponawianie. Fala może spróbować innego adresu stacji o tej samej nazwie i kraju. Next i Previous przełączają ulubione. Ostatnie zawiera do 40 stacji, a ICY do 200 tytułów.

**Radio → Radio Browser** pobiera stacje z [Radio Browser](https://www.radio-browser.info/). Domyślnie pokazuje popularne stacje z Polski. Wybierz inny kraj lub Wszystkie kraje, wpisz nazwę i ewentualnie tag, np. jazz. Kliknij Szukaj lub naciśnij Enter. Strzałki zmieniają strony po maksymalnie 50 stacji. Fala dobiera formaty do dostępnych dekoderów i prosi o stacje oznaczone jako działające. Przy awarii serwera sprawdza inne serwery, a potem ostatni wynik identycznego zapytania. Dostępność może się zmieniać.

Dwuklik albo Słuchaj uruchamia stację. Zapisz dodaje ją do Moich stacji. Ulubione dodaje gwiazdkę i zapisuje stację lokalnie. Ponowne kliknięcie usuwa gwiazdkę. Adresy zapisanych stacji działają niezależnie od dostępności katalogu. Filtry wyszukiwania trafiają do API Radio Browser, odtwarzanie łączy się bezpośrednio z nadawcą.

**Radio → Moje stacje** przyjmuje bezpośredni adres strumienia przez HTTP lub HTTPS. Wpisz nazwę i adres, wybierz Zapisz lub Słuchaj. Gwiazdka oznacza ulubioną stację. Tytuł nagrania wymaga metadanych ICY od nadawcy. Adresy w Moich stacjach, historii oraz subskrypcjach, a także tytuły radiowe i odcinki, są chronione przez Windows DPAPI dla bieżącego konta. Starsze kopie ustawień mogą zawierać jawne adresy. Ręczne adresy mogą prowadzić do sieci lokalnej. Połączenia ze stacjami z katalogu, ich logo i kanałami RSS są ograniczone do adresów publicznych. Logo pochodzi z serwera wskazanego przez stację.

## Dźwięk

Dziesięć pasm 31 Hz–16 kHz, regulacja ±12 dB. Dwuklik zeruje pasmo. Reset zeruje wszystkie. W panelu **Dźwięk** wybierz dodatkowy profil lub wpisz nazwę i zapisz bieżące pasma. Dostępne są przedwzmacniacz, balans, kompensacja podbicia i limiter. Odtwarzanie ciągłe wstępnie otwiera następny plik w kolejności listy. Crossfade ustaw w zakresie 0–15 sekund. Przy krótkich nagraniach przejście ogranicza się do połowy krótszego nagrania. Tryb losowy zmienia utwory bez nakładania. Wizualizator oferuje widmo FFT i oscyloskop. F11 przełącza pełny ekran, Esc zamyka wizualizator.

| Klawisze w głównym oknie | Działanie |
| --- | --- |
| Spacja, Esc | Odtwarzanie lub pauza, zatrzymanie |
| ← / → | Cofnij lub przewiń o 5 s |
| Ctrl + ← / → | Poprzedni lub następny utwór |
| ↑ / ↓, M | Głośność, wyciszenie |
| Enter, Del | Odtwórz zaznaczony, usuń z kolejki |
| Ctrl + O, Ctrl + Shift + O | Otwórz pliki, folder |
| Ctrl + L, Ctrl + S | Wczytaj, zapisz listę |
| Ctrl + B | Biblioteka |

Klawisze multimedialne Play/Pause, Stop, Next i Previous działają także w tle, jeżeli są dostępne. W ⚙ sprawdzisz ich stan i ponowisz rejestrację.

## Dane i budowanie

Katalog `%LOCALAPPDATA%\Fala` zawiera ustawienia i ścieżki sesji w settings.json, bazę library.db oraz opcjonalny dziennik errors.log. Dane pozostają po odinstalowaniu. Przed powrotem do starszej wersji zrób kopię tego katalogu, bo starszy program nie zna nowych ustawień.

W PowerShell z .NET 10 SDK uruchom w katalogu projektu

```powershell
dotnet build Fala -c Release
dotnet test Tests -c Release
dotnet format Fala --verify-no-changes
.\Publish.ps1
```

Opcjonalna zmienna FALA_SIGN_THUMBPRINT wskazuje certyfikat podpisywania w magazynie bieżącego użytkownika. Skrypt pobiera lokalne narzędzie WiX 5.0.2, jeśli go brakuje. Podpisana Fala przyjmuje tylko aktualizacje tego samego wydawcy. Na komputerze bez dźwięku pomiń testy okien i radia: `--filter "Category!=Desktop&Category!=Radio"`. Kolejne wersje MSI wymagają podniesienia wersji w Fala.csproj i zachowania UpgradeCode. Testy korzystają z osobnego katalogu tymczasowego, urządzenia audio przy zerowej głośności i serwera HTTP na pętli zwrotnej. Podglądy okien powstają w katalogu projektu.

Silnik audio znajduje się w AudioEngine.cs, sterowanie w Playback.cs i PlayOrder.cs, odczyt metadanych i list w Music.cs. Catalog.cs odpowiada za bazę SQLite. Funkcje pulpitu, radia i edycji mają osobne moduły Shell, WindowsIntegration, MediaPanel, Radio, RadioReceiver, Recorder i Tags. Tempo.cs zmienia tempo, a FolderWatch.cs śledzi foldery.


## Zależności

Teksty licencji zawiera katalog [ThirdParty](ThirdParty/). Kod biblioteki [TagLibSharp 2.3.0](https://github.com/mono/taglib-sharp) jest dostępny na licencji LGPL 2.1. Aby zbudować program ze zmienioną biblioteką, zastąp odwołanie do pakietu TagLibSharp w Fala/Fala.csproj i ponownie uruchom Publish.ps1.
