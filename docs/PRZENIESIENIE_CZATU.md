# IX TouchDesk — przeniesienie projektu do nowego czatu (2)

**Data:** 11.12.2026
**Projekt:** IX TouchDesk / IX AI Software · właściciel: Irek Halk
**Repozytorium:** https://github.com/ixdesignhh-Design/IX_touch-desk (gałąź `main`)
**Poprzednia notatka (historyczna):** [historia/PRZENIESIENIE_CZATU_IX_TOUCHDESK.md](historia/PRZENIESIENIE_CZATU_IX_TOUCHDESK.md). Część jej opisu sprzętu była błędna (patrz pkt 3).

> Ta notatka rozdziela **fakty sprawdzone** od **hipotez** i **decyzji**. W nowym czacie najpierw sklonuj repozytorium i czytaj kod, a nie tylko tę notatkę.

## 1. Cel projektu (bez zmian)

Interaktywne biurko: projektor rzutuje obraz komputera na blat, a Kinect v1 śledzi dłonie nad blatem. Gesty w powietrzu sterują programami 3D (Tinkercad, Fusion 360, OrcaSlicer, Bambu Studio). Docelowo system ma też mierzyć przedmioty na biurku (Vector Trace) i eksportować obrys do SVG/DXF.

## 2. Stan repozytorium

| Gałąź | Zawartość |
|---|---|
| `main` | kod **V4.0** bez zmian + dokumentacja, schematy (EN), zdjęcia, filmy demo |
| `archiwum/v4.2-test` | V4.0 + `GestureForm.cs` (miernik wysokości, PUSH/PULL/SWIPE tylko do podglądu) |
| `archiwum/v4.5-preview` | V4.0 + bufor podglądu z timerem + `VectorTraceForm.cs` (otoczka wypukła, SVG) |

V4.2 i V4.5 to **osobne odgałęzienia od V4.0**: V4.5 nie zawiera V4.2. Żadna z nich nie była testowana na sprzęcie.

Najważniejsze pliki:
- `README.md` (EN, główne) i `README.pl.md` (PL),
- `docs/01_JAK_TO_DZIALA.md`: działanie V4.0 z numerami linii,
- `docs/02_ANALIZA_V4_0.md`: błędy i przyczyna zawieszania,
- `docs/03_MAGIC_SAND_CO_PRZENOSIMY.md`: metody z piaskownicy AR,
- `docs/04_ROADMAPA.md`: 7 etapów z kryteriami ukończenia,
- `docs/GALERIA.md`, `docs/img/` (5 schematów SVG po angielsku), `docs/media/` (zdjęcia, 2 filmy bez dźwięku, GIF).

**Microsoft.Kinect.dll nie jest w repozytorium**: `setup_and_run.bat` kopiuje go z instalacji Kinect SDK 1.8.

## 3. Sprzęt — stan sprawdzony na zdjęciach użytkownika

- **Kinect v1 (Xbox 360)** wisi **pod sufitem, bezpośrednio obok projektora**, skierowany w dół na blat, **lekko pochylony**. Dokładny kąt jest nieznany. Poprzednia notatka mówiła „wysoko nad monitorem, pod kątem” i to było **błędne**.
- **Projektor nad biurkiem: BenQ MP620P** (natywnie 1024×768), pod sufitem. **Vivitek D795WT** należy do zestawu tablicy interaktywnej, który dopiero jest rozważany; producent i model tablicy są nadal nieznane.
- **Odległość Kinect–blat ≈ 0,85–1,0 m** (diagnostyka aplikacji: MIN/MAX 801–998 mm, RAW VALID 72–81%, TABLE STABLE 98,6–99,9%, RGB i Depth ok. 30 FPS).
- Windows 10 x64, Kinect SDK 1.8, .NET Framework 4.8 (x64), praca w **VS Code** (nie Visual Studio). Ścieżka projektu u użytkownika: `D:\IXAI\touchbeamer\...`.
- Użytkownik wcześniej uruchamiał na Windows piaskownicę AR **Magic Sand** i działała dobrze.

## 4. Fakty sprawdzone w tym czacie

1. **Kompilacja:** V4.0, V4.2 i V4.5 kompilują się bez błędów (.NET SDK 8 na Linuksie, net48). W kopii csproj `UseWindowsForms` zastąpiono jawnymi referencjami `System.Windows.Forms` i `System.Drawing`, bo linuksowe SDK nie ma targetów WinForms. Są tylko ostrzeżenia o nieużywanych polach. **Na sprzęcie nic nie było uruchamiane.**
2. **Przyczyna zawieszania V4.0 (potwierdzona dekompilacją `Microsoft.Kinect.dll`):** `ContextEventHandler` zapamiętuje `SynchronizationContext` w chwili podpięcia zdarzenia i woła handler przez `Post`. Handlery są podpinane w `Shown`, więc `ColorReady` i `DepthReady` wykonują się **na wątku UI**. Cała obróbka (307 200 px RGB, filtr głębi, `PointInPolygon` per piksel, wykrywanie dłoni z `ContactSupport` ≈ 625 operacji na piksel dłoni, nowa `Bitmap` co klatkę) blokuje interfejs, a kolejka komunikatów rośnie. Gałęzie `InvokeRequired/BeginInvoke` praktycznie się nie wykonują.
3. **V4.5 tego nie naprawia:** timer podglądu to dobry kierunek, ale obróbka nadal jest na wątku UI.
4. **Magic Sand (GPL v2)**, plik `KinectGrabber`: osobny `ofThread` wysyła klatkę dopiero wtedy, gdy odbiorca odebrał poprzednią (licznik `storedframes`). To wzorzec „liczy się tylko najnowsza klatka”, czyli lekarstwo na zawieszanie. Kalibracja: płaszczyzna bazowa z punktów 3D, szachownica z projektora (5 pozycji nisko i 5 wysoko), macierz 3×4 z 11 parametrów (DLT/QR), błąd reprojekcji.
5. **Wysokość dłoni w V4.0** to `table − depth` w tym samym pikselu, czyli różnica wzdłuż osi Z kamery (głębia Kinecta to odległość od płaszczyzny sensora). Jest dokładna przy patrzeniu pionowo w dół; przy pochyleniu błąd rośnie ku brzegom kadru.

## 5. Inne znane błędy V4.0 (szczegóły w docs/02)

- przejście z 1 na 2 dłonie nie zwalnia przycisku orbitu;
- SELECT/ROTATE/PAN/ZOOM i „Min hand height” nie mają wpływu na sterowanie;
- homografia projektora nie jest używana w sterowaniu, a udana kalibracja czyści TOUCH AREA;
- mapa stołu zapisywana po obrocie/odbiciu (zmiana orientacji psuje mapę);
- przedmioty na biurku mogą być wzięte za dłoń;
- brak `try/catch`, brak `StatusChanged`, brak DPI-awareness;
- sztywny layout; martwy kod trybu dotykowego.

## 6. Decyzje użytkownika

- Bazą jest **V4.0**; nie usuwać działających funkcji.
- **Najpierw stabilność**, potem kalibracja 3D, tryby sterowania, nowe UI, plansze A4/ArUco i Vector Trace (kolejność z `docs/04_ROADMAPA.md`).
- Bierzemy **najlepsze metody z piaskownicy AR (Magic Sand / SARndbox)**, ale **nie kopiujemy kodu GPL**: implementujemy je samodzielnie w C#.
- Zostajemy przy C# + oficjalnym Kinect SDK 1.8 (nie libfreenect).
- **README główne po angielsku**, polska wersja jako `README.pl.md`. **Wszystkie ilustracje po angielsku.** Szczegółowe `docs/` są po polsku.
- Poprawki trafiają do repozytorium na GitHubie.

## 7. Zasady pracy z użytkownikiem

- Odpowiadać po polsku.
- Użytkownik chce działających, kompletnych wydań (ZIP / commit), a nie fragmentów kodu.
- Nie twierdzić, że coś przetestowano na sprzęcie, jeśli nie było testu. Sama kompilacja to nie test.
- Sprawdzać zdjęcia i kod, a nie powielać założeń z notatek (lekcja z błędnego opisu montażu).
- Nie mylić wersji eksperymentalnych z wydaniami.
- Pracować na osobnej gałęzi i wypychać do repozytorium. Wersję tagować dopiero po teście użytkownika.

## 8. Następny krok: etap 1, stabilność

Na nowej gałęzi z `main`:
1. Handler Kinecta tylko kopiuje piksele (`CopyPixelDataTo`) do bufora i ustawia `AutoResetEvent`. Przetwarzanie odbywa się w osobnym `Thread`, a wynik jest publikowany jako niezmienna migawka (`Interlocked.Exchange`). Liczy się tylko najnowsza klatka.
2. UI: `System.Windows.Forms.Timer` 33–66 ms, jedna reużywana `Bitmap` na panel, `LockBits` + kopiowanie.
3. Zmiany ustawień z UI (orientacja, próg, wielokąty) trafiają do kolejki poleceń wątku przetwarzania.
4. `ContactSupport` usunąć z pętli wykrywania dłoni; maskę ROI/wykluczeń liczyć raz po zmianie wielokątów.
5. `try/catch` + log do pliku; obsługa `KinectSensor.KinectSensors.StatusChanged` z ponownym startem strumieni.
6. Telemetria (FPS, czas klatki, odrzucone klatki, RAM, liczba obiektów GDI/USER) na ekranie i w CSV.
7. Przy okazji: zwolnienie przycisku przy przejściu 1 → 2 dłonie.

**Kryterium:** ≥ 30 min pracy z ruchem dłoni na sprzęcie użytkownika, bez „Nie odpowiada”, FPS głębi ≥ 25, RAM i GDI bez trendu wzrostowego w logu.

## 9. Otwarte sprawy

- **Test porównawczy:** uruchomić Magic Sand na tym samym komputerze na 30+ min. Jeśli działa stabilnie, to potwierdza, że winny jest kod IX TouchDesk, a nie USB.
- **Sterownik Kinecta:** jeśli instalowano Magic Sand przez Zadig, sprawdzić w Menedżerze urządzeń, czy Kinect nadal ma sterownik Microsoftu (a nie WinUSB/libusb).
- **Licencja** IX TouchDesk nie jest wybrana (obecnie: wszystkie prawa zastrzeżone).
- **Widoczność repozytorium** (publiczne czy prywatne) nie jest potwierdzona. Zawiera zdjęcia stanowiska.
- W filmach demo obracany jest model Eddiego (maskotka Iron Maiden). Do publicznych materiałów lepiej użyć własnego modelu.
- Tablica interaktywna: model, technologia dotyku i sterowniki nadal nieznane.
- Plansze A4/ArUco (`calibration/`): niezintegrowane; markery 35 mm mogą być za małe przy ~0,9 m.

## 10. Jak sprawdzić kompilację bez Windows (dla nowego czatu)

```bash
apt-get install -y dotnet-sdk-8.0
# w kopii projektu: zastąpić <UseWindowsForms>true</UseWindowsForms> referencjami:
#   <Reference Include="System.Windows.Forms"/><Reference Include="System.Drawing"/>
# i wgrać Microsoft.Kinect.dll do lib/ (z Kinect SDK 1.8 albo z source_archives/ w paczce przekazania)
dotnet build IXTouchDesk.csproj -c Release -p:Platform=x64
```

`Microsoft.Kinect.dll` nie ma w repozytorium. Jest w paczce przekazania (`source_archives/`) albo w instalacji Kinect SDK 1.8.
