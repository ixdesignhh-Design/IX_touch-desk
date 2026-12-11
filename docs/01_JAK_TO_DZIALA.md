# Jak działa IX TouchDesk V4.0

Opis dotyczy kodu na gałęzi `main` (V4.0). Odwołania `MainForm.cs:NNN` wskazują linie w `src/MainForm.cs` **na gałęzi `main`**.

> Na gałęzi `v5.0-beta` ten plik został zastąpiony nową architekturą (`src/Core`, `src/UI`). Opis V5.0: [06_V5_0_BETA.md](06_V5_0_BETA.md).

![Schemat stanowiska](img/01_setup_side_view.svg)

## 1. Start programu

`Program.Main` (`src/Program.cs`) najpierw pokazuje animowany splash (`SplashForm`, ok. 1,4 s), a potem uruchamia okno główne `MainForm`.

W zdarzeniu `Shown` okna głównego wywoływane jest `Start()` (`MainForm.cs:327`):

- wybiera pierwszy Kinect o stanie `Connected`,
- włącza strumień kolorowy `RgbResolution640x480Fps30` i strumień głębi `Resolution320x240Fps30`,
- podpina `ColorReady` i `DepthReady`, uruchamia sensor,
- od razu zaczyna **automatyczny skan stołu** (`StartCalibration()`).

> **Ważne:** Kinect SDK 1.8 zapamiętuje kontekst wątku, w którym podpięto zdarzenie, i wywołuje obsługę przez `SynchronizationContext.Post`. Ponieważ podpięcie następuje w oknie, **`ColorReady` i `DepthReady` wykonują się na wątku interfejsu**. To źródło zawieszania, patrz [02_ANALIZA_V4_0.md](02_ANALIZA_V4_0.md).

## 2. Obraz RGB (`ColorReady`, `MainForm.cs:356`)

Każda klatka 640×480 BGRA jest kopiowana do `colorRaw`, a następnie przepisywana piksel po pikselu do `colorDisplay` z uwzględnieniem orientacji (`TransformPoint`: mirror X/Y, obrót 180°). Z bufora powstaje nowa `Bitmap`, wstawiana do `PictureBox` (poprzednia jest zwalniana).

Obraz RGB służy **tylko do podglądu**. Cień projektora i podwójny obraz nie wpływają na sterowanie.

## 3. Głębia i mapa stołu (`DepthReady`, `MainForm.cs:372`)

Dla każdego z 76 800 pikseli głębi:

1. **Odczyt:** `mm = depthRaw >> 3` (SDK 1.x trzyma w dolnych 3 bitach indeks gracza).
2. **Wygładzanie:** `depthFiltered = 0,7·poprzednie + 0,3·nowe` (filtr wykładniczy).
3. **Trwałość:** licznik `validPersistence` (0–10). Piksel uznawany jest za pewny, gdy był ważny przez ≥ 3 klatki.
4. **Skan stołu:** przez pierwsze 90 klatek (`CAL_FRAMES`) sumowane są odczyty. Mapa `table[i]` to średnia z pikseli ważnych w ≥ 2/3 klatek. Stół jest „gotowy”, gdy taką wartość ma ponad 1/3 pikseli.
5. **Wysokość nad stołem:** `delta = table[i] − depthFiltered[i]`, w mm wzdłuż osi Z kamery (Kinect podaje głębię jako odległość od płaszczyzny sensora). Kinect wisi pod sufitem obok projektora i patrzy w dół na blat, więc przy lekkim pochyleniu to przybliżenie wysokości nad blatem.
6. **Maska dłoni:** piksel trafia do `handMask`, gdy stół jest gotowy, piksel jest pewny, leży w TOUCH AREA i poza wykluczeniami, nie przy krawędzi (8 px) i `18 ≤ delta ≤ 220 mm`.
7. **Podgląd:** odcień szarości z odległości (650–1550 mm). Poza obszarem roboczym obraz jest przyciemniony.

## 4. Wykrywanie dłoni (`FindHandsAndContacts`, `MainForm.cs:462`)

- Przeszukiwanie wszerz po masce łączy sąsiednie piksele w plamy.
- Dla każdej plamy liczone są: środek ciężkości, prostokąt otaczający, liczba pikseli, średnia i maksymalna wysokość (`HeightMm`, `MaxHeightMm`).
- Dodatkowo szukany jest „punkt kontaktu”, czyli najniższy piksel blisko stołu z dobrym wsparciem sąsiadów. Jest to pozostałość po trybie dotykowym V3.x. **W V4.0 wynik nie jest używany do sterowania**, a kosztuje najwięcej obliczeń.
- Plamy mniejsze niż 55 pikseli albo węższe niż 5 px są odrzucane. Zostają **dwie największe**.
- Na podglądzie głębi dłoń 1 dostaje niebieską ramkę, a dłoń 2 purpurową.

## 5. Sterowanie (`ProcessInteraction`, `MainForm.cs:533`)

![Sterowanie](img/05_controls.svg)

Pod uwagę brane są tylko dłonie o średniej wysokości **28–210 mm** (`SPATIAL_MIN/MAX_HEIGHT_MM`).

**Dwie dłonie → zoom**
- Liczona jest odległość między środkami dłoni. Zmiany ≥ 2,2 px trafiają do akumulatora.
- Za każde 8 px akumulatora program wysyła kółko myszy ±120 (`InjectWheel`).
- Kąt i środek pary dłoni są liczone, ale nie są używane (pan i twist zostały wyłączone w V4.0).

**Jedna dłoń → orbit**
- Gdy dłoń się pojawia, program wciska przycisk orbitu (`BeginSpatialDrag`). Przycisk zależy od profilu: prawy dla Tinkercad/Orca/Bambu, środkowy dla Windows/Fusion.
- Ruch środka dłoni o > 1,3 px przesuwa kursor względnie o `ruch × 2,35` (`InjectSpatialDrag`). Kursor nie „skacze” do pozycji dłoni.

**Brak dłoni** → `ReleaseMouse()`: program wysyła zwolnienie lewego, prawego i środkowego przycisku.

Wejście do Windows jest wysyłane tylko przy zaznaczonym **ENABLE WINDOWS INPUT** (`mouse_event`, `SetCursorPos`).

## 6. Okno Projector Surface i kalibracja 4-punktowa

`ProjectorSurfaceForm` to zwykłe okno, które przesuwa się na drugi ekran (projektor), rozciąga i blokuje (**LOCK SURFACE**). Jego położenie (`surfaceX/Y/W/H`) jest zapamiętywane.

**PROJECTOR CAL 4PT** (`StartProjectorCalibration`, `ProcessCalibrationTouch`, `SolveProjectorMap`):

1. Okno pokazuje pulsujący punkt w rogu (prawy dół → prawy góra → lewy góra → lewy dół).
2. Program czeka na dłoń 35–190 mm nad blatem, której środek jest stabilny przez 18 klatek (ok. 0,6 s).
3. Po każdym punkcie czeka, aż dłoń zniknie na 6 klatek.
4. Z 4 par (punkt głębi ↔ róg okna) liczona jest **homografia** 3×3 (układ 8 równań, eliminacja Gaussa), sprawdzana z tolerancją 8%.

W V4.0 wynik ustawia tylko flagę `projectorCalibrationReady` i status. **Sterowanie orbit/zoom działa względnie i z homografii nie korzysta.**

## 7. Interfejs

- Pasek górny z logo IX i stanem systemu.
- Duży podgląd RGB (700×525) i mniejszy podgląd głębi (350×263), na którym rysuje się obszary.
- Panel boczny *IX CONTROL MATRIX*: kalibracja, orientacja, filtr, profil, tryby, kalibracja projektora, About, informacje o Projector Surface, diagnostyka (FPS, % ważnych pikseli, stabilność stołu, min/max mm).
- Przyciski `IxButton` mają ścięte narożniki i gradient.
- Wszystko jest ustawione na stałych współrzędnych (okno 1480×960, minimum 1250×760).

## 8. Gdzie jest co w kodzie

| Funkcja | Linie w `MainForm.cs` |
|---|---|
| Pola, stałe, progi | 13–86 |
| Budowa interfejsu | 113–200 |
| Kalibracja projektora | 202–325 |
| Start/stop Kinecta | 327–345 |
| Transformacja orientacji | 347–354 |
| Obsługa RGB | 356–370 |
| Obsługa głębi, mapa stołu, maska | 372–460 |
| Wykrywanie dłoni | 462–523 |
| Sterowanie gestami | 533–647 |
| Martwy kod trybu dotykowego (V3.x) | 649–703 |
| Mysz, kalibracja stołu, Projector Surface | 704–746 |
| Edytor obszarów i rysowanie po podglądzie | 748–801 |
| Status, FPS, bitmapy | 803–825 |
| Typy pomocnicze, `IxButton` | 828–861 |
