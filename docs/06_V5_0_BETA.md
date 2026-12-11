# V5.0 BETA — co zmieniono i jak to przetestować

Gałąź: `v5.0-beta` (od `main` = V4.0). **Wersja nie była uruchamiana na sprzęcie.** Sprawdzono:

- kompilację całego projektu (net48, x64) bez błędów i ostrzeżeń (.NET SDK 8 na Linuksie, z jawnymi referencjami WinForms w kopii csproj),
- **49 testów syntetycznych** rdzenia (`tests/EngineTests`, uruchamiane na Linuksie): płaszczyzna blatu, kalibracja projektora, wykrywanie dłoni, sterowanie, Vector Trace, zapis ustawień,
- uruchomienie interfejsu pod Mono + Xvfb w trybie `--simulate` (bez Kinecta): wszystkie zakładki, rysowanie obszarów, Vector Trace, 10-minutowy test ciągłej pracy (wynik w pkt 8).

Mono to nie Windows: nie sprawdza `SendInput`, `SetCursorPos`, skrótu Ctrl+Alt+K ani liczników GDI, a tym bardziej Kinecta. **Dopiero test na Twoim stanowisku zdecyduje, czy V5.0 może zastąpić V4.0.** Do tego czasu V4.0 zostaje na `main`.

## 1. Architektura

![Docelowy przepływ](img/03_target_pipeline.svg)

```
Kinect SDK (własny wątek SDK)          wątek „IX depth engine”                      wątek UI (timer 40 ms)
OnDepth/OnColor: tylko kopia   ──►  najnowsza klatka ─► filtr ─► wysokości ─►   TakeLatest() ─► 3 stałe Bitmapy
pikseli + AutoResetEvent             dłonie ─► sterowanie (SendInput)             etykiety, nakładki, Projector Surface
                                     ─► migawka (pula 3 buforów)                  zmiany ustawień ─► kolejka poleceń
```

| Plik | Rola |
|---|---|
| `src/Kinect/KinectSource.cs` | Kinect SDK 1.8. Handlery podpinane z wątku puli (bez `SynchronizationContext`), więc SDK woła je na swoim wątku, a nie na wątku UI. Handler tylko kopiuje dane. `KinectSensors.StatusChanged` + watchdog (brak głębi > 3 s) restartują strumienie. |
| `src/Core/DepthEngine.cs` | wątek obróbki: filtr głębi, skan i mapa stołu, płaszczyzna 3D, maski, dłonie, śledzenie L/P, kalibracja dłonią (legacy), przechwytywanie do kalibracji i Vector Trace, renderowanie podglądów do buforów, statystyki |
| `src/Core/ControlEngine.cs` | tryby sterowania: PREVIEW, 3D ORBIT, AIR MOUSE, TOUCH, GESTURES |
| `src/Core/Geometry.cs` | wektory, płaszczyzna (RANSAC), homografia, macierz 3×4 (DLT), kontur, otoczka, prostokąt minimalny, upraszczanie |
| `src/Core/ProjectorMap.cs` | kalibracja projektora: wykrywanie punktów w RGB, rozwiązanie, mapowanie, zapis |
| `src/Core/VectorTrace.cs` | obrys przedmiotów, wymiary, SVG/DXF |
| `src/Core/Filters.cs` | filtr One Euro, detektor gestów PUSH/PULL/SWIPE |
| `src/Core/Settings.cs`, `Log.cs` | ustawienia (`settings.ini`), log |
| `src/Core/SimulatedSource.cs` | sztuczny Kinect (`--simulate`) |
| `src/Win/WinInput.cs` | `SendInput`, zwalnianie tylko przycisków wciśniętych przez program, WinAPI |
| `src/UI/*` | nowe okno główne, Projector Surface, telemetria, styl IX |
| `tests/EngineTests/` | testy rdzenia na danych syntetycznych (Linux/Windows: `dotnet run -c Release --project tests/EngineTests`) |

Rdzeń (`src/Core`) nie zależy od Kinecta ani WinForms, dlatego da się go testować bez sprzętu.

## 2. Etap 1 — stabilność (przyczyna zawieszania usunięta w kodzie)

| Zadanie z roadmapy | Jak zrobione |
|---|---|
| Handler tylko kopiuje dane, obróbka w osobnym wątku | `KinectSource.OnDepth` kopiuje 76 800 wartości do bufora pod `lock` i ustawia `AutoResetEvent`. Obróbka w wątku „IX depth engine”. |
| Liczy się tylko najnowsza klatka | Silnik pobiera zawsze najnowszą klatkę; jeśli nie nadąża, starsze są pomijane i liczone jako `dropped frames`. Migawki dla UI: pula 3 buforów + `Interlocked.Exchange`. UI nigdy nie dostaje kolejki. |
| Jedna reużywana `Bitmap` na panel | 3 bitmapy `Format32bppRgb` tworzone raz; co tick `LockBits` + `Marshal.Copy`. Brak `new Bitmap` i `Clone()` na klatkę. |
| Punkt kontaktu poza pętlą | `ContactSupport` usunięty. Kontakt liczony tylko w oknie ok. 25 mm przy czubku palca każdej dłoni (maks. 2 × 29×29 pikseli). |
| Maski ROI/wykluczeń liczone raz | `RebuildMasks()` po zmianie wielokątów; w pętli tylko odczyt `roi[i]`. |
| try/catch + log | handlery Kinecta, każda klatka, każde polecenie, tick UI, `Application.ThreadException`, `UnhandledException`. Powtarzające się błędy są zliczane, a nie zapisywane tysiące razy. Log: `%LOCALAPPDATA%\IXTouchDesk\logs\`. |
| `StatusChanged` + restart | Odłączenie / brak zasilania → restart strumieni; watchdog restartuje także przy cichym zaniku klatek (> 3 s). Przyciski myszy są zwalniane po 0,6 s bez klatek. |
| Telemetria | Pasek na dole + `DIAGNOSTICS` + CSV co sekundę (`telemetry_*.csv`): FPS głębi/RGB/UI, czas klatki (średni i maks.), odrzucone klatki, RAM, pamięć zarządzana, obiekty GDI/USER, uchwyty, opóźnienie timera UI, liczba dłoni, tryb, stan Kinecta. Silnik loguje też, gdy UI nie odbiera klatek > 3 s. |

Czas obróbki klatki (z renderowaniem podglądów) w testach: **≈ 1 ms** (Linux, dane syntetyczne), 2,6–4 ms pod Mono w symulacji. Na Windows .NET 4.8 powinno być podobnie lub szybciej. Budżet przy 30 FPS to 33 ms.

## 3. Etap 2 — poprawki logiczne V4.0

| Błąd V4.0 | V5.0 |
|---|---|
| 1 → 2 dłonie nie zwalnia przycisku orbitu | zwalnia przed zoomem (test `1 → 2 hands releases the orbit button`) |
| martwe SELECT/ROTATE/PAN/ZOOM | zastąpione działającymi trybami; PAN = opcja „1 hand = PAN”, ZOOM = 2 dłonie |
| „Min hand height” bez wpływu | pola `Active from / to` i `Touch below` naprawdę sterują progami |
| kalibracja projektora czyści TOUCH AREA, homografia nieużywana | nie czyści; kalibracja jest używana przez AIR MOUSE, TOUCH, obszar roboczy i rzut obrysu |
| HAND 4PT: cele w 10 % od krawędzi, homografia liczona do narożników 0/1 | homografia liczona do rzeczywistych pozycji celów |
| mapa stołu po obrocie/odbiciu | cała obróbka w surowych współrzędnych sensora, orientacja tylko w podglądzie; wielokąty zapisywane w surowych współrzędnych |
| przedmiot na biurku jako dłoń | dłoń musi wchodzić od krawędzi obszaru (ramię); pozostałe plamy to „OBJECT” (pomarańczowe); po ok. 5 s nieruchomy przedmiot staje się tłem (ręka nad nim nie łączy się z nim) |
| skok między plamami | śledzenie tożsamości dłoni (ID), etykiety L/P |
| wysokość = średnia z całej plamy z przedramieniem | wysokość = mediana w promieniu ~75 mm od czubka palca (dłoń bez przedramienia) |
| brak walidacji skanu stołu | skan odrzucany przy ruchu (wariancja) lub < 1/3 ważnych pikseli; automatyczne ponowienie przy starcie; mapa stołu zapisywana i sprawdzana po ponownym uruchomieniu |
| `mouse_event`, zwalnianie wszystkich przycisków | `SendInput`, zwalniane są tylko przyciski i modyfikatory wciśnięte przez program |
| przycisk wciskany od razu po pojawieniu się dłoni (menu kontekstowe w Tinkercadzie) | przycisk wciskany dopiero przy pierwszym ruchu dłoni |
| brak DPI-awareness | `SetProcessDPIAware()` przed pierwszym oknem; rozmiary UI skalowane z DPI |
| wyciek `Region` w `IxButton` | stary `Region` zwalniany |
| HUD reklamuje wyłączone gesty, skrypty „V3.2” | HUD opisuje faktyczne tryby; skrypty V5.0; bez kasowania `bin/obj` przy każdym starcie (`setup_and_run.bat clean`) |
| martwy kod (`InjectRelativeDrag`, `ProcessContact`…) | usunięty |
| dwie instancje programu | blokada drugiej instancji (Kinect obsłuży tylko jedną) |

## 4. Etap 3 — kalibracja 3D

### 4.1 Płaszczyzna blatu (automatycznie przy skanie)

- Każdy piksel głębi → punkt 3D wzorem z Kinect SDK (`NuiTransformDepthImageToSkeleton`, ogniskowa 285,63 px dla 320×240).
- Dopasowanie płaszczyzny: RANSAC (300 prób, próg 8 mm) + 3 rundy najmniejszych kwadratów z odrzuceniem > 3σ. Bierze się środkowe 75 % obrazu albo TOUCH AREA.
- Wynik w zakładce CALIBRATION i w DIAGNOSTICS: **pochylenie Kinecta w stopniach, odległość od blatu, płaskość (RMS)**.
- **Wysokość = odległość prostopadła od blatu**: dla piksela `h = |n·r| · (głębia_stołu − głębia)`. To nie zależy od pochylenia Kinecta. W V4.0 była to różnica wzdłuż osi Z kamery.
- Test syntetyczny: Kinect pochylony o 7°, dłoń 90 mm nad blatem → zmierzone 89 mm.

> **Ograniczenie Kinecta v1:** nie mierzy nic bliżej niż 800 mm. Przy blacie ok. 950 mm dłoń jest widoczna tylko do ok. 150 mm nad blatem (program pokazuje tę granicę w zakładce CALIBRATION). Twoje progi 28–210 mm są więc w praktyce ograniczone do ~150 mm. Podniesienie Kinecta o 10–20 cm zwiększyłoby zakres.

### 4.2 Kalibracja projektora — AUTO (nowa)

Metoda jak w Magic Sand (punkty ↔ 3D), zaimplementowana samodzielnie, bez kodu GPL:

1. Okno Projector Surface zostaje zablokowane i wyczernione.
2. Kolejno 12 białych punktów (siatka 4×3). Dla każdego: zdjęcie RGB bez punktu i z punktem (średnia z 3 klatek) → różnica → środek jasnej plamy (z dokładnością do ułamka piksela).
3. Piksel RGB → piksel głębi przez `CoordinateMapper.MapDepthFrameToColorFrame` (SDK) → punkt 3D (mediana 5×5).
4. Opcjonalnie drugi poziom: płaska płyta 60–150 mm nad blatem, te same punkty.
5. Rozwiązanie:
   - **tylko blat** → homografia z płaszczyzny blatu (mm) do ekranu projektora; dłoń mapowana przez rzut prostopadły na blat,
   - **dwa poziomy (≥ 4 punkty na płycie, różnica > 40 mm)** → **macierz 3×4 (11 parametrów, DLT z normalizacją)**.
6. Błąd reprojekcji w pikselach projektora; odrzucenie, jeśli > max(8 px; 1,2 % szerokości). Wynik i szczegóły każdego punktu trafiają do logu.
7. Jeśli nie ma TOUCH AREA, obszar roboczy jest wyznaczany z kalibracji (rzut okna na blat).

Mapowanie jest zapisywane razem z prostokątem ekranu, na którym je wykonano, więc późniejsze przesunięcie okna nie psuje kalibracji.

**Do sprawdzenia na sprzęcie:** czy kamera RGB widzi wyraźnie białe punkty z projektora (auto-ekspozycja Kinecta), czy cały obszar projekcji mieści się w kadrze RGB.

### 4.3 HAND 4-POINT (legacy V4.0)

Zostaje jako zapasowa metoda (dłoń nad 4 celami). Wynik jest teraz używany przez AIR MOUSE / TOUCH.

## 5. Etap 4 — tryby sterowania

| Tryb | Działanie |
|---|---|
| **PREVIEW** | dłonie i gesty widoczne, nic nie jest wysyłane do Windows |
| **3D ORBIT** | jak V4.0: 1 dłoń = przeciąganie (orbit albo pan), 2 dłonie = kółko (zoom). Przycisk per profil do wyboru: LEFT / RIGHT / MIDDLE / SHIFT+MIDDLE / SHIFT+RIGHT (domyślne = V4.0) |
| **AIR MOUSE** | kursor podąża za czubkiem palca (filtr One Euro); szybki PUSH w dół = klik lewym, w miejscu sprzed ruchu |
| **TOUCH** (eksperymentalny) | palec na blacie (pas 3–22 mm przy czubku) = lewy przycisk w dół, podniesienie = w górę, przeciąganie działa |
| **GESTURES** | PUSH / PULL / SWIPE ← → ↑ ↓ wysyłają klawisze z zakładki CONTROL (np. `CTRL+Z`, `F6`) |

Wspólne: przełączanie bez restartu z bezpiecznym zwalnianiem przycisków, histereza (kilka klatek), cooldown gestów, **Ctrl+Alt+K** = globalne włącz/wyłącz sterowanie (awaryjne).

Uwaga: w Fusion 360 domyślnie orbit = SHIFT + środkowy, pan = środkowy. W OrcaSlicer / Bambu Studio obrót to zwykle lewy przycisk na pustym tle. Domyślne ustawienia w V5.0 zachowują zachowanie V4.0, a zmienia się je w zakładce CONTROL.

## 6. Etap 5 — nowy interfejs

- Układ responsywny (Dock + TableLayoutPanel): duży podgląd (RGB / DEPTH / HEIGHT MAP / HAND MASK), podgląd głębi z obszarami i dłońmi, diagnostyka, pasek telemetrii.
- Zakładki: CONTROL, CALIBRATION, AREAS, VECTOR TRACE, SYSTEM.
- Projector Surface: HUD z aktualnym trybem, pierścień kursora (AIR MOUSE / TOUCH), **tryb nakładki** (przezroczysty, przepuszcza kliknięcia, zawsze na wierzchu), rzut obrysu Vector Trace.
- Ustawienia zapisują się same: `%LOCALAPPDATA%\IXTouchDesk\settings.ini` (czytelny plik tekstowy), mapa stołu w `table_map.bin`.

## 7. Etap 6 i 7 — pomiary

### Vector Trace

1. Skan PUSTEGO stołu, potem przedmioty w obszarze roboczym (nie na jego krawędzi), ręce poza kadrem.
2. CAPTURE: średnia z 20 klatek → piksele 6–400 mm nad zeskanowanym blatem → otwarcie morfologiczne → **prawdziwy kontur zewnętrzny** (śledzenie Moore'a; kształty wklęsłe zostają, to nie otoczka wypukła) → rzut prostopadły na płaszczyznę blatu → mm → wygładzenie, uproszczenie (1,5 mm), korekta krawędzi o pół piksela.
3. Wynik: wymiary prostokąta minimalnego (L × W), wysokość (95. percentyl), pole, obwód; podgląd z siatką 10 mm.
4. Eksport **SVG** (mm, widok z góry) i **DXF R12** (zamknięte POLYLINE, mm).
5. Opcja rzutu obrysu i wymiarów z powrotem na blat (wymaga kalibracji projektora).
6. Ostrzeżenie, jeśli w czasie pomiaru w kadrze była dłoń.

Test syntetyczny: pudełko 150 × 100 × 55 mm → 151,7 × 97,9 mm, wysokość 55,8 mm. **Na prawdziwym Kinekcie będzie gorzej:** jeden piksel głębi to ok. 3,3 mm na blacie, a krawędzie przedmiotów mają cienie IR i „latające” piksele. Czarne, błyszczące i przezroczyste powierzchnie mogą nie być widoczne.

### Walidacja skali (zamiast ArUco na razie)

Zakładka VECTOR TRACE → SCALE VALIDATION: wpisz wymiary pudełka zmierzone suwmiarką, CAPTURE, CHECK LARGEST → błąd w mm i % → APPLY SCALE (dozwolone 0,8–1,2). Skala zapisuje się w ustawieniach.

**Nie zrobione:** detektor ArUco dla plansz A4 (`calibration/`). Wymaga biblioteki OpenCV (np. OpenCvSharp4, ~60 MB DLL natywnych) i testu, czy markery 35 mm są czytelne z ~0,95 m (szacunkowo 15–20 px w RGB 640×480, na granicy). Proponuję najpierw sprawdzić na sprzęcie walidację pudełkiem.

## 8. Wynik testu ciągłej pracy w symulacji (Mono, Linux)

10 minut ciągłej pracy (`--simulate`, symulowane dłonie ciągle w ruchu, 1–2 dłonie, tryb 3D ORBIT, sterowanie Windows wyłączone), telemetria co sekundę, pomijając pierwsze 30 s rozruchu:

| Wielkość | min | średnio | maks. |
|---|---|---|---|
| FPS głębi | 29,1 | 30,3 | 30,9 |
| czas obróbki klatki, średni [ms] | 3,4 | 4,3 | 6,5 |
| czas obróbki klatki, maks. w sekundzie [ms] | 3,7 | 6,9 | 23,6 |
| RAM prywatny [MB] | 83 | 95 | 103 |
| pamięć zarządzana [MB] | 18 | 26 | 34 |
| opóźnienie timera UI [ms] | 12 | 15 | 53 |

- RAM: pierwsza ćwiartka testu średnio 94,0 MB, ostatnia 94,7 MB, czyli **brak trendu wzrostowego** (wahania to normalna praca odśmiecacza pamięci).
- Błędy obróbki: 0. Odrzucone klatki: 1 na ok. 18 000.
- Jedyny błąd w logu to `RegisterHotKey`, a liczniki GDI/USER są niedostępne. Obie rzeczy to funkcje WinAPI, których Mono na Linuksie nie ma; to oczekiwane.
- FPS interfejsu pod Mono/Xvfb ok. 19 (timer 40 ms). Interfejs pobiera tylko najnowszą migawkę, a pominięte podglądy są liczone osobno i nie spowalniają obróbki.

To test kodu programu (pamięć zarządzana, wątki, kolejki), **nie** test Kinecta, sterownika, GDI ani Windows. Te rzeczy sprawdzi dopiero test na stanowisku.

## 9. Test na stanowisku — procedura

1. `git fetch && git checkout v5.0-beta`, potem `START_IX_TOUCHDESK.bat` (albo `START_SIMULATION.bat`, żeby najpierw obejrzeć UI bez Kinecta).
2. W Menedżerze urządzeń sprawdź, czy Kinect ma sterownik Microsoftu (nie WinUSB/libusb po Zadig).
3. Pusty blat → po starcie skan jest automatyczny. W zakładce CALIBRATION odczytaj **pochylenie i odległość**: to pierwszy pomiar kąta Kinecta.
4. SHOW SURFACE → ustaw okno na obszarze projekcji → LOCK SURFACE → **AUTO CALIBRATION**. Jeśli zostanie odrzucona, wyślij mi log (SYSTEM → OPEN LOG FOLDER).
5. Tryb 3D ORBIT, profil Tinkercad, **ENABLE WINDOWS INPUT**. Pracuj 30+ minut z ruchem dłoni.
6. Po teście wyślij plik `telemetry_*.csv` i `ixtouchdesk_*.log`. Kryterium z roadmapy: brak „Nie odpowiada”, DEPTH FPS ≥ 25, `private_mb` i `gdi_objects` bez trendu wzrostowego.
7. Dodatkowo: AIR MOUSE (czy kursor trafia pod palec), Vector Trace pudełka o znanych wymiarach (CHECK LARGEST → błąd w mm).
8. Test odporności: odłącz zasilanie Kinecta na 5 s i podłącz z powrotem. Program powinien sam wznowić obraz (pasek u góry: „reconnected 1x”).

Jeśli coś nie działa: V4.0 jest na `main` bez zmian.
