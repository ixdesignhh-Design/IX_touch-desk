# IX TouchDesk

[English](README.md) | **Polski**

**Interaktywne biurko z projektorem i Kinectem v1.** Obraz komputera jest rzutowany na blat, a Kinect śledzi dłonie nad blatem. Dzięki temu można gestami w powietrzu obracać i przybliżać modele w programach 3D (Tinkercad, Fusion 360, OrcaSlicer, Bambu Studio). Docelowo system ma też mierzyć przedmioty położone na biurku i eksportować ich obrys do SVG/DXF.

Autor: Irek Halk · IX AI Software

<p align="center">
<img src="docs/media/demo_orbit.gif" width="300" alt="Obracanie modelu 3D w Tinkercadzie dłonią nad blatem">
&nbsp;
<img src="docs/media/setup_top_view.jpg" width="420" alt="Stanowisko z góry: monitory i obraz projektora na blacie">
</p>

<p align="center"><i>Obracanie modelu w Tinkercadzie dłonią w powietrzu nad blatem · stanowisko z góry</i><br>
Filmy w pełnej jakości: <a href="docs/media/demo_orbit_1.mp4">demo 1</a> · <a href="docs/media/demo_orbit_2.mp4">demo 2</a> · więcej zdjęć w <a href="docs/GALERIA.md">galerii</a></p>
> **Stan projektu (12.2026):** ta gałąź, `v5.0-beta`, zawiera **V5.0 BETA**. To przebudowa rdzenia obróbki, która usuwa przyczynę zawieszania V4.0 i dodaje kalibrację 3D, tryby sterowania, nowy interfejs i Vector Trace. **V5.0 BETA nie była jeszcze testowana na sprzęcie.** Do tej pory została skompilowana, sprawdzona 49 testami syntetycznymi i uruchomiona w trybie symulacji. Gałąź `main` nadal zawiera **V4.0**, ostatnią wersję potwierdzoną jako działająca na stanowisku. Procedura testu na sprzęcie: [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md).

---

## Spis treści

1. [Jak to działa — w skrócie](#jak-to-działa--w-skrócie)
2. [Sprzęt i oprogramowanie](#sprzęt-i-oprogramowanie)
3. [Instalacja i uruchomienie](#instalacja-i-uruchomienie)
4. [Pierwsze uruchomienie krok po kroku](#pierwsze-uruchomienie-krok-po-kroku)
5. [Sterowanie](#sterowanie)
6. [Vector Trace](#vector-trace)
7. [Struktura repozytorium](#struktura-repozytorium)
8. [Znane ograniczenia](#znane-ograniczenia)
9. [Plan rozwoju](#plan-rozwoju)
10. [Dokumentacja szczegółowa](#dokumentacja-szczegółowa)
11. [Inspiracje i licencje](#inspiracje-i-licencje)

---

## Jak to działa — w skrócie

![Schemat stanowiska](docs/img/01_setup_side_view.svg)

1. **Kinect v1** podaje dwa strumienie po 30 klatek na sekundę: obraz kolorowy RGB 640×480 i mapę głębi 320×240 (odległość kamery od każdego punktu w mm). Handlery SDK tylko kopiują dane. Cała obróbka działa w osobnym wątku w tle, a okno pokazuje tylko najnowszy wynik, więc wolna obróbka nie może już zawiesić interfejsu.
2. Po starcie program **skanuje pusty blat**. Skan jest odrzucany, jeśli coś się rusza, i automatycznie ponawiany. Do blatu dopasowywana jest **płaszczyzna 3D**, z której wynika pochylenie i odległość Kinecta. Wysokość dłoni jest mierzona **prostopadle do blatu**, a nie wzdłuż osi kamery.
3. Piksele nad blatem są grupowane w plamy. Plama jest **dłonią** tylko wtedy, gdy wchodzi od krawędzi obszaru roboczego (ramię). Pozostałe plamy to **przedmioty**; przedmiot nieruchomy przez ok. 5 s staje się częścią tła. Dłonie zachowują tożsamość między klatkami i mają etykiety L/P.
4. Dla każdej dłoni program wyznacza czubek palca, wysokość dłoni (mediana w promieniu 75 mm od czubka) i kontakt z blatem. Na tej podstawie działa wybrany **tryb sterowania**.
5. **Kalibracja projektora** wyświetla punkty na blacie, znajduje je w obrazie RGB i zamienia na punkty 3D. Wynik to homografia na płaszczyźnie blatu albo pełna macierz rzutowania 3×4, jeśli zmierzono też podniesioną płytę. Kalibracja dłonią w 4 punktach z V4.0 nadal jest dostępna.
6. **Vector Trace** mierzy przedmioty leżące na blacie (obrys, wymiary, wysokość) i eksportuje je do SVG/DXF.

![Docelowa architektura](docs/img/03_target_pipeline.svg)

Architektura i szczegóły: [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md). Jak działa V4.0: [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md).

## Sprzęt i oprogramowanie

| Element | Model / wersja | Uwagi |
|---|---|---|
| Sensor | Kinect v1 (Xbox 360) | z zasilaczem/adapterem USB; najlepiej port USB 2.0 |
| Projektor | BenQ MP620P (natywnie 1024×768) | zawieszony pod sufitem, rzut z góry na blat |
| Montaż | Kinect i projektor obok siebie pod sufitem | oba skierowane w dół na blat; Kinect lekko pochylony |
| Odległość Kinect → blat | ok. 0,85–1,0 m | z diagnostyki: MIN/MAX ≈ 800–998 mm |
| System | Windows 10 x64 | |
| Sterownik i biblioteka | **Kinect for Windows SDK 1.8** | `C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll` |
| Kompilacja | .NET SDK (np. 8.x) + .NET Framework 4.8 Developer Pack | projekt targetuje `net48`, x64 |
| Edytor | VS Code | gotowe zadanie *Build + Run* w `.vscode/tasks.json` |

<p>
<img src="docs/media/kinect_ceiling_mount.jpg" width="32%" alt="Kinect v1 pod sufitem obok projektora, skierowany w dół na blat">
<img src="docs/media/projector_benq_mp620p.jpg" width="32%" alt="Projektor BenQ MP620P zawieszony pod sufitem">
<img src="docs/media/tinkercad_on_desk.jpg" width="32%" alt="Tinkercad wyświetlony na blacie">
</p>

> ⚠️ **Sterowniki:** jeśli na tym samym komputerze instalowana była piaskownica AR **Magic Sand** (libfreenect + Zadig), Zadig mógł podmienić sterownik Kinecta na WinUSB/libusb. Wtedy Kinect SDK 1.8 nie widzi sensora albo działa niestabilnie. W *Menedżerze urządzeń* Kinect powinien być widoczny jako urządzenia „Kinect for Windows” od Microsoftu.

## Instalacja i uruchomienie

```bat
git clone https://github.com/ixdesignhh-Design/IX_touch-desk.git
cd IX_touch-desk
git checkout v5.0-beta
START_IX_TOUCHDESK.bat
```

Skrypt `setup_and_run.bat`:
1. kopiuje `Microsoft.Kinect.dll` z instalacji Kinect SDK 1.8 do `lib\`, jeśli jeszcze go tam nie ma (DLL nie jest przechowywany w repozytorium),
2. buduje projekt: `dotnet build IXTouchDesk.csproj -c Release -p:Platform=x64`. Budowanie jest przyrostowe; `setup_and_run.bat clean` najpierw usuwa `bin\` i `obj\`,
3. uruchamia `bin\x64\Release\net48\IXTouchDesk.exe`.

**`START_SIMULATION.bat`** uruchamia program z symulowanym Kinectem (`--simulate`): pochylony blat, pudełko pojawiające się po kilku sekundach i poruszające się dłonie. Pozwala obejrzeć interfejs bez sprzętu. Sterowanie Windows pozostaje wyłączone, dopóki go nie włączysz.

W VS Code wystarczy `Ctrl+Shift+B` (zadanie *Build + Run IX TouchDesk*).

Ustawienia (`settings.ini`), mapa stołu, logi i telemetria są w `%LOCALAPPDATA%\IXTouchDesk\`.

## Pierwsze uruchomienie krok po kroku

1. Opróżnij blat i trzymaj ręce z daleka. Zaraz po starcie Kinecta program **sam skanuje blat**. Zakładka **CALIBRATION** pokazuje potem pochylenie Kinecta, odległość od blatu i płaskość. Ponowny skan: **SCAN EMPTY TABLE**.
2. **SHOW SURFACE** otwiera okno Projector Surface. Przeciągnij je na ekran projektora, rozciągnij na obszar roboczy i naciśnij **LOCK SURFACE**.
3. **AUTO CALIBRATION (projected dots)**: okno pokazuje kolejno 12 punktów, a kamera RGB Kinecta je odnajduje. Blat musi być pusty. Dla pełnej kalibracji 3D zaznacz też *Also measure on a raised flat board*; program poprosi o położenie płaskiej płyty o wysokości 60–150 mm. Jeśli kamera nie widzi punktów z projektora, użyj **HAND 4-POINT (legacy V4.0)**.
4. Opcjonalnie, zakładka **AREAS**: **DRAW TOUCH AREA** / **+ EXCLUSION ZONE**. Lewy klik dodaje wierzchołki na podglądzie głębi, prawy zamyka wielokąt. Bez narysowanego obszaru obszar roboczy wynika z kalibracji projektora.
5. Zakładka **CONTROL**: wybierz tryb sterowania i profil aplikacji, potem zaznacz **ENABLE WINDOWS INPUT**. **Ctrl+Alt+K** włącza i wyłącza sterowanie z dowolnego programu (wyłącznik awaryjny).

Orientacja i odbicie lustrzane zmieniają tylko podgląd, więc ich zmiana nie wymaga już ponownego skanu blatu.

## Sterowanie

![Sterowanie](docs/img/05_controls.svg)

| Tryb | Działanie |
|---|---|
| **PREVIEW** | dłonie i gesty są widoczne, nic nie jest wysyłane do Windows |
| **3D ORBIT** | jak w V4.0: 1 dłoń w ruchu = przeciąganie (orbit albo pan, jeśli zaznaczono *1 hand = PAN*), 2 dłonie rozsuwane / zsuwane = kółko myszy (zoom). Przycisk wybiera się per profil: LEFT / RIGHT / MIDDLE / SHIFT+MIDDLE / SHIFT+RIGHT (domyślnie jak w V4.0). Przycisk jest wciskany dopiero, gdy dłoń zacznie się ruszać, i zwalniany, gdy pojawi się druga dłoń |
| **AIR MOUSE** | kursor podąża za czubkiem palca: na obraz z projektora, jeśli jest kalibracja projektora, w przeciwnym razie obszar roboczy jest rozciągany na ekran. Szybkie pchnięcie w dół = lewy klik |
| **TOUCH** (eksperymentalny) | palec na blacie = lewy przycisk w dół, podniesienie = w górę; przeciąganie działa |
| **GESTURES** | PUSH / PULL / SWIPE ← → ↑ ↓ wysyłają klawisze ustawione w zakładce CONTROL (np. `CTRL+Z`, `F6`) |

Wysokości wykrywania (zakres aktywny i próg dotyku) ustawia się w zakładce CONTROL. Program zwalnia wyłącznie przyciski i modyfikatory, które sam wcisnął, i zwalnia wszystko, gdy dłonie znikną, przy zmianie trybu albo gdy Kinect przestanie dostarczać klatki.

## Vector Trace

1. Zeskanuj pusty blat, potem połóż przedmioty w obszarze roboczym i zabierz ręce z kadru.
2. **CAPTURE OUTLINE** uśrednia 20 klatek głębi i wyznacza prawdziwy obrys zewnętrzny każdego przedmiotu (kształty wklęsłe zostają), mierzony na płaszczyźnie blatu w mm.
3. Wynik: długość × szerokość (prostokąt o najmniejszym polu), wysokość, pole, obwód, podgląd z siatką 10 mm.
4. **EXPORT SVG** / **EXPORT DXF** (R12, zamknięte polilinie w mm). Obrys można też wyświetlić z powrotem na blacie.
5. **SCALE VALIDATION**: zmierz pudełko suwmiarką, wpisz wymiary, naciśnij **CHECK LARGEST**, a potem **APPLY SCALE**, żeby skorygować skalę (0,8–1,2).

Jeden piksel głębi to ok. 3,3 mm blatu przy ~0,95 m, więc trzeba liczyć się z błędami rzędu kilku milimetrów, a nie z dokładnością suwmiarki. Czarne, błyszczące i przezroczyste powierzchnie mogą być niewidoczne dla Kinecta.

## Struktura repozytorium

```
IX_touch-desk/
├── src/
│   ├── Program.cs              start: DPI, log, jedna instancja, splash → okno główne
│   ├── Core/                   rdzeń obróbki, bez zależności od Kinecta i WinForms
│   │   ├── DepthEngine.cs      wątek w tle: skan blatu, płaszczyzna, maski, dłonie, podglądy
│   │   ├── ControlEngine.cs    tryby sterowania (orbit, air mouse, touch, gesty)
│   │   ├── Geometry.cs         dopasowanie płaszczyzny (RANSAC), homografia, rzut 3×4, kontury
│   │   ├── ProjectorMap.cs     kalibracja projektora
│   │   ├── VectorTrace.cs      obrysy przedmiotów, wymiary, SVG/DXF
│   │   ├── Filters.cs          filtr One Euro, detektor gestów
│   │   ├── Settings.cs, Log.cs settings.ini, logi
│   │   └── SimulatedSource.cs  symulowany Kinect (--simulate)
│   ├── Kinect/KinectSource.cs  Kinect SDK 1.8, ponowne połączenie, watchdog
│   ├── Win/WinInput.cs         SendInput, WinAPI
│   └── UI/                     okno główne, Projector Surface, telemetria, splash, About
├── tests/EngineTests/          testy syntetyczne rdzenia (dotnet run, Windows lub Linux)
├── calibration/                plansze A4 z markerami ArUco (prototyp, jeszcze niezintegrowany)
├── docs/                       dokumentacja, analiza, plan, ilustracje
├── lib/                        tu trafia Microsoft.Kinect.dll (kopiuje skrypt)
├── IXTouchDesk.csproj          projekt SDK-style, net48, x64, WinForms
├── setup_and_run.bat           budowanie + uruchomienie
├── START_IX_TOUCHDESK.bat      skrót do powyższego
└── START_SIMULATION.bat        uruchomienie bez Kinecta
```

Testy rdzenia (wymagają .NET 8 SDK; Kinect niepotrzebny):

```bat
dotnet run -c Release --project tests/EngineTests
```

Gałęzie archiwalne (wcześniejsze eksperymenty, **nie** wydania): `archiwum/v4.2-test` (okno miernika wysokości / podglądu gestów) i `archiwum/v4.5-preview` (bufor podglądu, Vector Trace z otoczką wypukłą). Ich pomysły weszły do V5.0 w przerobionej formie.

## Znane ograniczenia

- **Brak testu na sprzęcie.** V5.0 BETA musi przejść test na stanowisku (30 min bez „Nie odpowiada”, głębia ≥ 25 FPS, brak wzrostu RAM/GDI w pliku CSV telemetrii), zanim zastąpi V4.0 na `main`.
- **Minimalny zasięg Kinecta v1 to 800 mm.** Przy blacie w odległości ~950 mm dłonie są widoczne tylko do ok. 150 mm nad blatem. Wyższe zamocowanie Kinecta zwiększa ten zakres.
- Automatyczna kalibracja projektora wymaga, żeby kamera RGB Kinecta wyraźnie widziała wyświetlane punkty. Na stanowisku nie zostało to jeszcze sprawdzone; zapasową metodą jest kalibracja dłonią w 4 punktach.
- Plansze A4 / ArUco nie są jeszcze zintegrowane (wymaga to OpenCV). Zamiast tego skalę sprawdza się pudełkiem o znanych wymiarach.
- Tryb TOUCH jest eksperymentalny: przy 3,3 mm na piksel głębi próg kontaktu trzeba dostroić na prawdziwym blacie.

Analiza błędów V4.0, które usuwa V5.0: [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md).

## Plan rozwoju

| Etap | Stan |
|---|---|
| 1. Stabilność: osobny wątek, tylko najnowsza klatka, ponowne połączenie, telemetria | w kodzie, czeka na test sprzętowy |
| 2. Poprawki logiczne V4.0 | w kodzie, czeka na test sprzętowy |
| 3. Kalibracja 3D blatu i projektora | w kodzie, czeka na test sprzętowy |
| 4. Tryby sterowania (3D Orbit, Air Mouse, Touch, Gestures) | w kodzie, czeka na test sprzętowy |
| 5. Nowy, responsywny interfejs IX | w kodzie, czeka na test sprzętowy |
| 6. Plansze A4 (ArUco) i walidacja metryczna | częściowo: walidacja skali pudełkiem; ArUco nierozpoczęte |
| 7. Vector Trace PRO | w kodzie, czeka na test sprzętowy |

Szczegóły i kryteria ukończenia: [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md).

## Dokumentacja szczegółowa

| Plik | Zawartość |
|---|---|
| [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md) | **V5.0 BETA**: architektura, zmiany, kalibracja, procedura testu na sprzęcie |
| [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) | jak działa V4.0, krok po kroku, z odwołaniami do kodu |
| [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) | analiza błędów V4.0, ocena V4.2 i V4.5 |
| [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md) | co i jak bierzemy z piaskownicy AR |
| [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) | plan prac z kryteriami ukończenia |
| [docs/05_HISTORIA_WERSJI.md](docs/05_HISTORIA_WERSJI.md) | V3.2 → V4.0 → V4.2 → V4.5 → V5.0 BETA |
| [docs/GALERIA.md](docs/GALERIA.md) | zdjęcia stanowiska, zrzuty programu, filmy |
| [docs/PRZENIESIENIE_CZATU.md](docs/PRZENIESIENIE_CZATU.md) | notatka przekazania projektu do nowego czatu |
| [calibration/README.md](calibration/README.md) | plansze kalibracyjne A4 |

## Inspiracje i licencje

- **Magic Sand** (Thomas Wolf i in., GPL v2) oraz **SARndbox / Augmented Reality Sandbox** (Oliver Kreylos, UC Davis, GPL v2) to wzór dla kalibracji płaszczyzny i projektora oraz filtrowania głębi. **Nie kopiujemy ich kodu**, bo skopiowany kod GPL wymusiłby licencję GPL dla całego IX TouchDesk. Implementujemy opisane metody samodzielnie w C#. Szczegóły: [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md).
- `Microsoft.Kinect.dll` należy do Kinect for Windows SDK 1.8 (Microsoft) i nie jest częścią repozytorium.
- Licencja samego IX TouchDesk: **nie została jeszcze wybrana**. Do tego czasu obowiązują wszystkie prawa zastrzeżone, © IX AI Software.
