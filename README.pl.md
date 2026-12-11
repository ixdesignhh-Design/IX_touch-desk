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

> **Stan projektu (12.2026):** gałąź `main` zawiera kod **V4.0**, czyli ostatnią wersję potwierdzoną jako działająca. Zawiera też dokumentację i plan prac. V4.0 ma znany błąd krytyczny: **zawiesza się po ok. 5 minutach**. Przyczyna jest zdiagnozowana, opis w [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md). Naprawa to pierwsze zadanie na liście ([docs/04_ROADMAPA.md](docs/04_ROADMAPA.md)).

---

## Spis treści

1. [Jak to działa — w skrócie](#jak-to-działa--w-skrócie)
2. [Sprzęt i oprogramowanie](#sprzęt-i-oprogramowanie)
3. [Instalacja i uruchomienie](#instalacja-i-uruchomienie)
4. [Pierwsze uruchomienie krok po kroku](#pierwsze-uruchomienie-krok-po-kroku)
5. [Sterowanie](#sterowanie)
6. [Struktura repozytorium](#struktura-repozytorium)
7. [Znane problemy](#znane-problemy)
8. [Plan rozwoju](#plan-rozwoju)
9. [Dokumentacja szczegółowa](#dokumentacja-szczegółowa)
10. [Inspiracje i licencje](#inspiracje-i-licencje)

---

## Jak to działa — w skrócie

![Schemat stanowiska](docs/img/01_setup_side_view.svg)

1. **Kinect v1** podaje dwa strumienie: kolorowy obraz RGB 640×480 i mapę głębi 320×240, czyli odległość każdego punktu od kamery w mm, po 30 klatek na sekundę.
2. Po starcie program **skanuje pusty blat** przez 90 klatek i zapamiętuje, w jakiej odległości jest stół w każdym pikselu.
3. W każdej kolejnej klatce szuka pikseli **18–220 mm bliżej kamery niż blat**. Tak powstaje maska rzeczy nad stołem. Program łączy sąsiednie piksele w „plamy” i bierze dwie największe jako dłonie.
4. Dłoń 28–210 mm nad blatem jest aktywna:
   - **jedna dłoń** = obracanie widoku 3D (program wciska przycisk myszy i przesuwa kursor),
   - **dwie dłonie** = zoom (rozsuwanie/zsuwanie dłoni generuje kółko myszy).
5. Okno **Projector Surface** wyznacza obszar rzutowany na blat. Kalibracja 4-punktowa wiąże piksele głębi z obrazem projektora.

Szczegóły, z odwołaniami do kodu: [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md).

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
START_IX_TOUCHDESK.bat
```

Skrypt `setup_and_run.bat`:
1. kopiuje `Microsoft.Kinect.dll` z instalacji Kinect SDK 1.8 do `lib\`, jeśli jej tam nie ma (DLL nie jest trzymany w repozytorium),
2. kasuje `bin\` i `obj\` i buduje projekt: `dotnet build IXTouchDesk.csproj -c Release -p:Platform=x64`,
3. uruchamia `bin\x64\Release\net48\IXTouchDesk.exe`.

W VS Code wystarczy `Ctrl+Shift+B` (zadanie *Build + Run IX TouchDesk*).

## Pierwsze uruchomienie krok po kroku

1. Uprzątnij blat i zabierz ręce: zaraz po starcie Kinecta program **automatycznie skanuje stół** (ok. 3 s). Postęp widać w *LIVE DIAGNOSTICS → TABLE MAP*. W razie potrzeby powtórz skan przyciskiem **01 CALIBRATE TABLE**.
2. **02 SHOW SURFACE**: otwiera okno Projector Surface na drugim ekranie (projektorze). Rozciągnij je tak, by pokrywało obszar roboczy na blacie.
3. **LOCK SURFACE**: blokuje rozmiar i położenie tego okna.
4. **03 PROJECTOR CAL 4PT**: trzymaj dłoń **nad** świecącym punktem przez ok. 0,6 s, bez dotykania blatu. Kolejność: prawy dół → prawy góra → lewy góra → lewy dół.
5. Opcjonalnie: **03 TOUCH AREA** / **+ EXCLUSION**. Klikaj lewym przyciskiem wierzchołki wielokąta na podglądzie głębi, a prawym zamknij wielokąt. Wykluczenia przydają się dla przedmiotów stale leżących na biurku.
6. Wybierz profil aplikacji (WINDOWS / TINKERCAD / FUSION 360 / ORCASLICER / BAMBU STUDIO).
7. Zaznacz **ENABLE WINDOWS INPUT**: od tej chwili gesty sterują myszą.

> Zmiana **ORIENTATION / MIRROR** po skanie stołu wymaga ponownego **01 CALIBRATE TABLE** (znany błąd, patrz niżej).

## Sterowanie

![Sterowanie](docs/img/05_controls.svg)

| Gest | Działanie | Jak jest realizowane |
|---|---|---|
| 1 dłoń nad blatem, ruch | obrót widoku (orbit) | wciśnięty prawy lub środkowy przycisk (wg profilu) + ruch kursora × 2,35 |
| 2 dłonie, rozsuwanie | przybliżenie | kółko myszy +120 co 8 px zmiany odległości |
| 2 dłonie, zsuwanie | oddalenie | kółko myszy −120 |
| zabranie dłoni | koniec gestu | zwolnienie przycisków myszy |

## Struktura repozytorium

```
IX_touch-desk/
├── src/
│   ├── Program.cs              start: splash → okno główne
│   ├── MainForm.cs             całe jądro: Kinect, głębia, dłonie, gesty, kalibracja, UI
│   ├── ProjectorSurfaceForm.cs okno rzutowane na blat + animacja kalibracji
│   ├── SplashForm.cs           animowany ekran startowy IX
│   └── AboutForm.cs            okno „O autorze”
├── calibration/                plansze A4 z markerami ArUco (prototyp, niezintegrowane)
├── docs/                       dokumentacja, analiza, plan, ilustracje
│   └── historia/               dawne README i notatka przekazania projektu
├── lib/                        tu trafia Microsoft.Kinect.dll (kopiowany przez skrypt)
├── IXTouchDesk.csproj          projekt SDK-style, net48, x64, WinForms
├── setup_and_run.bat           build + uruchomienie
└── START_IX_TOUCHDESK.bat      skrót do powyższego
```

Gałęzie archiwalne (wcześniejsze eksperymenty, **nie** są wydaniami):

| Gałąź | Zawartość |
|---|---|
| `archiwum/v4.2-test` | V4.0 + okno **GESTURES / HEIGHT METER** (`GestureForm.cs`): wysokość dłoni, wykres, PUSH/PULL/SWIPE tylko do podglądu |
| `archiwum/v4.5-preview` | V4.0 + bufor podglądu „najnowsza klatka” + okno **VECTOR TRACE PRO** (`VectorTraceForm.cs`): otoczka wypukła, eksport SVG |

Obie gałęzie wychodzą z V4.0 niezależnie. **V4.5 nie zawiera zmian z V4.2.**

## Znane problemy

![Problem wątków w V4.0](docs/img/02_v4_0_threading_problem.svg)

- **Zawieszanie po ok. 5 min.** Kinect SDK 1.8 wywołuje obsługę każdej klatki na wątku okna (sprawdzone dekompilacją `Microsoft.Kinect.dll`). Cała ciężka obróbka idzie więc tym samym wątkiem co interfejs, a zadania z klatkami kolejkują się szybciej, niż są wykonywane.
- Przejście z 1 na 2 dłonie nie zwalnia przycisku myszy trzymanego przy obracaniu.
- Przyciski SELECT / ROTATE / PAN / ZOOM i pole „Min hand height” nie mają wpływu na sterowanie.
- Kalibracja projektora nie jest używana przez sterowanie, a jej sukces czyści TOUCH AREA.
- Zmiana orientacji po skanie stołu psuje mapę stołu.
- Przedmioty na biurku mogą zostać uznane za dłoń.
- Wysokość dłoni to różnica głębi wzdłuż osi Z kamery, a nie odległość prostopadła od płaszczyzny blatu. Jest dokładna tylko wtedy, gdy Kinect patrzy idealnie pionowo w dół; przy pochyleniu błąd rośnie ku brzegom kadru.
- Interfejs na sztywnych współrzędnych, bez obsługi skalowania DPI.

Pełna lista z numerami linii: [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md).

## Plan rozwoju

![Docelowa architektura](docs/img/03_target_pipeline.svg)

1. **Stabilność:** osobny wątek przetwarzania, tylko najnowsza klatka, ponowne podłączenie Kinecta, telemetria, test ≥ 30 min.
2. Poprawki logiczne V4.0.
3. **Kalibracja 3D** blatu i projektora (metoda z SARndbox / Magic Sand).
4. Przełączane tryby sterowania (3D Orbit, Air Mouse, Touch Surface, Gesture Commands, Custom).
5. Nowy, responsywny interfejs IX z panelami RGB / Depth / Hand Mask / Height Map.
6. Kalibracja planszami A4 (ArUco) i walidacja błędu w mm.
7. **Vector Trace PRO:** obrys, wymiary, wysokość, SVG/DXF, rzut obrysu na blat.

Szczegóły i kryteria ukończenia: [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md).

## Dokumentacja szczegółowa

| Plik | Treść |
|---|---|
| [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) | dokładny opis działania V4.0 krok po kroku, z odwołaniami do kodu |
| [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) | analiza błędów V4.0, ocena V4.2 i V4.5 |
| [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md) | które rozwiązania z piaskownicy AR przenosimy i jak |
| [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) | plan prac z kryteriami ukończenia |
| [docs/05_HISTORIA_WERSJI.md](docs/05_HISTORIA_WERSJI.md) | V3.2 → V4.0 → V4.2 → V4.5 |
| [docs/GALERIA.md](docs/GALERIA.md) | zdjęcia stanowiska, zrzuty aplikacji, filmy |
| [docs/PRZENIESIENIE_CZATU.md](docs/PRZENIESIENIE_CZATU.md) | notatka przekazania projektu do nowego czatu: fakty, decyzje, następny krok |
| [calibration/README.md](calibration/README.md) | plansze kalibracyjne A4 |

## Inspiracje i licencje

- **Magic Sand** (Thomas Wolf i in., GPL v2) oraz **SARndbox / Augmented Reality Sandbox** (Oliver Kreylos, UC Davis, GPL v2) to wzór dla kalibracji płaszczyzny i projektora oraz filtrowania głębi. **Nie kopiujemy ich kodu**, bo skopiowany kod GPL wymusiłby licencję GPL dla całego IX TouchDesk. Implementujemy opisane metody samodzielnie w C#. Szczegóły: [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md).
- `Microsoft.Kinect.dll` należy do Kinect for Windows SDK 1.8 (Microsoft) i nie jest częścią repozytorium.
- Licencja samego IX TouchDesk: **nie została jeszcze wybrana**. Do tego czasu obowiązują wszystkie prawa zastrzeżone, © IX AI Software.
