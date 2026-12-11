# Analiza kodu V4.0 (oraz V4.2 i V4.5)

Wszystkie odwołania `MainForm.cs:NNN` dotyczą **V4.0** — pliku `src/MainForm.cs` na gałęzi `main` (na gałęzi `v5.0-beta` już go nie ma, patrz [06_V5_0_BETA.md](06_V5_0_BETA.md)).

![Problem wątków w V4.0](img/02_v4_0_threading_problem.svg)

## 0. Co zostało faktycznie sprawdzone

- Rozpakowane i przeczytane źródła wszystkich trzech wersji.
- **Kompilacja**: wszystkie trzy wersje (V4.0, V4.2, V4.5) kompilują się bez błędów (.NET SDK 8, target net48, Linux; `UseWindowsForms` zastąpione w kopii csproj jawnymi referencjami `System.Windows.Forms`/`System.Drawing`, bo linuksowe SDK nie ma targetów WinForms). Ostrzeżenia dotyczą tylko nieużywanych pól. **Nie uruchamiano** aplikacji — brak Windows i Kinecta.
- **Dekompilacja `Microsoft.Kinect.dll` (SDK 1.8)**: `ContextEventHandler` przy podpięciu zdarzenia zapamiętuje `SynchronizationContext.Current` i domyślnie wywołuje handler przez `Post`. Ponieważ `ColorFrameReady`/`DepthFrameReady` są podpinane w `Shown` (wątek UI), **cały kod przetwarzania klatek wykonuje się na wątku UI**.

## 1. Przyczyna zawieszania V4.0 — najbardziej prawdopodobna

1. **Całe przetwarzanie RGB+Depth działa na wątku UI** (`MainForm.cs:335`, handlery `ColorReady` 356–370, `DepthReady` 372–460). Gałęzie `InvokeRequired/BeginInvoke` w `SetImage` (823) i `SetStatusText` (806) praktycznie się nie wykonują — hipoteza z notatki o „kolejce BeginInvoke" jest więc tylko częściowo trafna: kolejka narasta, ale to Kinect SDK wrzuca `Post` z każdą klatką (2×30/s) do kolejki UI.
2. Gdy przetwarzanie klatki trwa dłużej niż ~16 ms (dwa strumienie po 30 FPS), kolejka komunikatów rośnie szybciej, niż jest opróżniana; malowanie i obsługa myszy/klawiatury głodują → okno „nie odpowiada", podgląd przestaje się odświeżać. To pasuje do objawu „po kilku minutach".
3. **Najdroższe miejsce**: `FindHandsAndContacts` (462–508) — dla każdego piksela plamy sprawdzane jest 5×5 sąsiadów, a dla każdego z nich `ContactSupport` liczy znowu 5×5 → do ~625 operacji na piksel. Wynik „contact” nie jest nigdzie używany w sterowaniu V4.0 (`Touching` nie jest czytane). Duża plama (przedramię, rękaw, przedmiot położony po kalibracji) = dziesiątki milionów operacji na klatkę.
4. Dodatkowo co klatkę: pętla 307 200 pikseli RGB z `TransformPoint`, test `PointInPolygon` dla obszaru i każdej strefy wykluczenia na każdym pikselu głębi, nowy `Bitmap` 1,2 MB + 0,3 MB, skalowanie `PictureBox Zoom` 640×480→700×525.
5. **Brak `try/catch` w handlerach** — wyjątek w handlerze na wątku UI pokazuje okno „Unhandled exception" (aplikacja wygląda na zawieszoną).
6. **Brak `KinectSensor.KinectSensors.StatusChanged`** — jeśli Kinect zgubi połączenie USB/zasilanie (częsty problem Kinecta v1 na kontrolerach USB 3.0), podgląd znika na zawsze, bez komunikatu i bez ponownego startu strumienia. **Hipoteza do sprawdzenia** na sprzęcie (Podgląd zdarzeń Windows / Kinect Developer Toolkit / obserwacja, czy FPS spada do 0 przed zawieszeniem).

### Naprawa (kolejność)
- Odpiąć przetwarzanie od UI: podpiąć handlery z wątku bez `SynchronizationContext` albo (prościej i pewniej) w handlerze tylko `CopyPixelDataTo` do bufora + sygnał, a przetwarzanie w osobnym wątku roboczym („latest frame wins", stare klatki odrzucane).
- UI odświeżane timerem (15–30 FPS) z podwójnego bufora; jedna reużywana `Bitmap` na strumień (bez nowej bitmapy co klatkę, bez `Clone()` 1,2 MB → LOH).
- `ContactSupport` usunąć z pętli lub liczyć tylko dla kilku kandydatów; maskę ROI/wykluczeń przeliczać raz przy zmianie wielokątów (bitmapa maski), nie per piksel per klatka.
- `try/catch` + log w handlerach; obsługa `StatusChanged` i ponowne uruchomienie strumieni.
- Telemetria: czas przetwarzania klatki, długość kolejki/odrzucone klatki, RAM, liczba obiektów GDI (`GetGuiResources`) — zapisywane do pliku, żeby test 30+ min był mierzalny.

## 2. Inne błędy logiczne w V4.0

| # | Miejsce | Problem |
|---|---|---|
| 1 | 551–580 | Przejście z 1 dłoni na 2 dłonie **nie zwalnia** wciśniętego prawego/środkowego przycisku z orbit → kółko (zoom) wysyłane przy wciśniętym przycisku. Trzeba `ReleaseMouse()` na wejściu w tryb dwóch dłoni. |
| 2 | 158–163, 191–200 | Przyciski SELECT / ROTATE / PAN / ZOOM tylko zmieniają kolor — `interactionMode` nie jest czytany w `ProcessInteraction`. Martwy interfejs. |
| 3 | 267–284, 317–325 | Kalibracja projektora 4 pkt liczy homografię, ale sterowanie jej **nie używa** (orbit jest względny). Używa jej tylko martwy `InjectRelativeDrag`. Na dodatek udana kalibracja **czyści TOUCH AREA** (254). |
| 4 | 147–150 | Pole „Min hand height [mm]" zmienia tylko próg kontaktu (nieużywany). Rzeczywiste progi 28–210 mm są stałymi (65–66). |
| 5 | 347–354, 383–400 | Mapa stołu zapisywana jest we współrzędnych **po** obrocie/odbiciu. Zmiana ORIENTATION / MIRROR po skanie stołu rozjeżdża mapę → cały stół „wygląda jak dłoń". Mapę trzymać w surowych współrzędnych sensora, transformować tylko obraz. |
| 6 | 400, 475, 502 | Wysokość = `table − depth` wzdłuż osi Z kamery, uśredniona po całej plamie (z przedramieniem). Kinect wisi pod sufitem i patrzy w dół, ale jest lekko pochylony; bez kalibracji płaszczyzny to nie jest dokładna wysokość prostopadła, a błąd rośnie ku brzegom kadru. |
| 7 | 409–414, 505–506 | Każdy obiekt 18–220 mm nad blatem (kubek, telefon) jest „dłonią"; wybierane są 2 największe plamy → przedmiot na biurku może uruchomić orbit. Brak rozróżnienia dłoń/przedmiot i śledzenia tożsamości dłoni między klatkami. |
| 8 | 336, 715–720 | Automatyczny skan stołu od razu po starcie — jeśli ręka/przedmiot jest wtedy nad blatem, mapa jest zła (brak walidacji skanu). |
| 9 | 704–713 | `ReleaseMouse` wysyła LEFT/RIGHT/MIDDLE UP zawsze, także dla przycisków, które nie były wciśnięte przez program. `mouse_event` jest przestarzałe — `SendInput`. |
| 10 | brak manifestu | Aplikacja nie jest DPI-aware → przy skalowaniu Windows 125%/150% współrzędne `SetCursorPos` i `surface.Bounds` mogą się rozjeżdżać. |
| 11 | ProjectorSurfaceForm `DrawHud` | HUD reklamuje „2 HAND PAN" i „TWIST ROTATE", które w V4.0 są wyłączone (komentarz w 573). |
| 12 | 649–703 | Martwy kod: `InjectRelativeDrag`, `ProcessContact`, `ProcessHover`, `ProcessNoContact`, pola `mapAx…mapCy`, `rotateAccumulator`. |
| 13 | 842–849 | `IxButton.UpdateRegion` nie zwalnia poprzedniego `Region` (drobny wyciek GDI przy zmianie rozmiaru). |
| 14 | 91–182 | Layout na sztywnych współrzędnych, `MinimumSize` 1250×760, a panel boczny kończy się ok. y=950 → na ekranach < ~1000 px wysokości diagnostyka jest ucięta. |
| 15 | `setup_and_run.bat`, `README_PL.txt` | Tytuły/opis nadal „V3.2"; skrypt kasuje `bin/obj` przy każdym starcie (pełny rebuild za każdym razem). |

## 3. Co jest zrobione (działa w kodzie V4.0)

- Strumienie RGB 640×480 i Depth 320×240 @30, podgląd obu, obrót 180° / mirror X/Y.
- Automatyczny skan pustego blatu (90 klatek, średnia per piksel), filtr wygładzający głębię i „persistence" ważnych pikseli.
- Segmentacja dłoni (maska + flood fill), do 2 dłoni, ramki/krzyże na podglądzie głębi.
- Sterowanie: 1 dłoń = orbit (drag prawym/środkowym przyciskiem wg profilu), 2 dłonie = zoom kółkiem z akumulatorem i martwą strefą.
- Profile Windows / Tinkercad / Fusion 360 / OrcaSlicer / Bambu Studio (różne przyciski dragu).
- Edytor obszaru roboczego i stref wykluczeń (wielokąty na podglądzie głębi).
- Okno Projector Surface (przesuwanie, blokada, animowana kalibracja 4 pkt), splash, okno About, styl przycisków IX ze ściętymi rogami.

## 4. V4.2 SOURCE TEST — ocena

- Dodaje tylko `GestureForm.cs`: miernik wysokości 2 dłoni, wykres ~5 s, prędkość Z, wykrywanie PUSH/PULL/SWIPE — **tylko podgląd, bez akcji w Windows**.
- „Nauka 5 powtórzeń" jest kosmetyczna: zebrane próbki (`learn`) nigdy nie zmieniają progów.
- Śledzi `hands[0]` = największą plamę (może przeskakiwać między dłońmi), wysokość = średnia z plamy z przedramieniem → gesty Z będą zaszumione.
- Kod nie zmienia sterowania V4.0 — bezpieczny do przeniesienia, ale jako narzędzie diagnostyczne.

## 5. V4.5 SOURCE PREVIEW — ocena

- **Ważne: V4.5 nie zawiera zmian z V4.2** (brak `GestureForm`). Obie wersje rozgałęziają się od V4.0.
- Bufor „latest frame" + timer 66 ms dla podglądu i statusu — dobry kierunek, ale **nie usuwa przyczyny**: przetwarzanie nadal działa na wątku UI (pkt 1). Dodatkowo `pixels.Clone()` alokuje 1,2 MB na każdą klatkę RGB w stercie dużych obiektów (presja GC).
- Vector Trace: plama największego obiektu 20–350 mm nad blatem → **otoczka wypukła**, skala mm/piksel wpisywana ręcznie (przez perspektywę i pochylenie Kinecta skala nie jest stała w kadrze i zależy od wysokości obiektu — wymiary niewiarygodne), dłoń też liczy się jako obiekt, eksport tylko SVG, brak DXF, brak wysokości obiektu, brak otworów. `GetLargestOutline` jest wołane w `Paint` co 250 ms na wątku UI.
- Layout: `rgb` zakotwiczony do 4 krawędzi, a etykiety pod nim i obok nie → przy zmianie rozmiaru elementy na siebie nachodzą; to nie jest jeszcze responsywny UI.

## 6. Plansze kalibracyjne (PDF)

- 4 strony A4 (TL/TR/…), markery **ArUco DICT_4X4_100, bok 35 mm**, ID 0–15, linie kontrolne 100 mm i 50 mm.
- **Aplikacja nie ma żadnego detektora ArUco** — PDF nie jest zintegrowany. Potrzebna biblioteka (np. OpenCvSharp4 z modułem aruco) albo własny detektor.
- 35 mm przy kamerze RGB 640×480 z odległości > 1 m to ok. 15–20 px na marker — na granicy wykrywalności. Warto rozważyć markery 60–80 mm.
- Strony nie mają wspólnego układu współrzędnych sam z siebie (to, co zauważono w notatce) — trzeba albo zmierzyć położenie arkuszy, albo traktować każdy arkusz jako lokalny wzorzec i łączyć je przez płaszczyznę z głębi.

## 7. Co trzeba jeszcze zrobić (kolejność)

1. **Stabilność** (pkt 1) + log telemetrii + test ciągły ≥ 30 min na sprzęcie.
2. Poprawki logiczne z tabeli (zwalnianie przycisku 1→2 dłonie, mapa stołu w surowych współrzędnych, martwe kontrolki UI podpiąć lub usunąć).
3. Kalibracja płaszczyzny blatu w 3D (`MapDepthPointToSkeletonPoint` / dopasowanie płaszczyzny RANSAC) → prawdziwa wysokość prostopadła, osobno L/P dłoń.
4. Przełączane tryby sterowania (3D Orbit, Air Mouse, Touch Surface, Gesture Commands, Custom) z bezpiecznym zwalnianiem przycisków, histerezą i cooldownem; włączyć moduł gestów z V4.2 jako źródło zdarzeń.
5. Nowy, responsywny UI (TableLayoutPanel/Dock zamiast sztywnych współrzędnych), panele RGB / Depth / Hand Mask / Height Map.
6. Kalibracja ArUco + homografia RGB→płaszczyzna→projektor, walidacja błędu w mm, zapis profilu.
7. Vector Trace na skalibrowanej płaszczyźnie: kontur (nie hull), wymiary, wysokość, SVG/DXF, rzut obrysu na biurko.
