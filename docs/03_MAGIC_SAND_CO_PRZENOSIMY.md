# Co przenosimy z piaskownicy AR (Magic Sand / SARndbox)

**Magic Sand** ([github.com/thomwolf/Magic-Sand](https://github.com/thomwolf/Magic-Sand)) to piaskownica AR na Windows i macOS. Jest napisana w C++ (openFrameworks, ofxKinect/libfreenect, OpenCV) i stanowi częściowe przeniesienie **SARndbox** Olivera Kreylosa (UC Davis). Kalibrację projektora zaczerpnięto z *ofxKinectProjectorToolkit* Gene'a Kogana. Na tym samym typie sprzętu (Kinect v1 + projektor) działa stabilnie, co pokazuje już zbudowana przez autora piaskownica.

## Licencja — zasada pracy

Magic Sand i SARndbox są na **GPL v2**. Skopiowanie lub przetłumaczenie ich kodu do IX TouchDesk zobowiązywałoby do wydania całego IX TouchDesk na GPL.

**Dlatego przenosimy metody, a nie kod.** Poniższe opisy są wystarczające do samodzielnej implementacji w C#. Implementujemy z tego dokumentu i z literatury (dopasowanie płaszczyzny, DLT, kalibracja kamera–projektor), a nie przepisując pliki źródłowe Magic Sand.

## 1. Wątek akwizycji: liczy się tylko najnowsza klatka

**Jak to robi Magic Sand:** `KinectGrabber` dziedziczy po `ofThread`. W pętli wątku odbiera klatkę, filtruje ją, liczy pole gradientu i dopiero wtedy wysyła wynik kanałem do wątku głównego. Nowy wynik jest wysyłany **tylko wtedy, gdy główny wątek odebrał poprzedni** (licznik `storedframes`). Zmiany ustawień trafiają do wątku jako lista akcji wykonywanych na początku pętli (`performInThread`). Dzięki temu nie ma wspólnego stanu zmienianego z dwóch wątków.

**W IX TouchDesk:**
- handler `DepthFrameReady`/`ColorFrameReady` tylko kopiuje piksele do bufora i ustawia `AutoResetEvent`,
- osobny `Thread` (nie wątek UI) robi całą obróbkę i publikuje niezmienną „migawkę” (`Interlocked.Exchange`),
- UI co 33–66 ms bierze najnowszą migawkę, a starsze są po prostu nadpisywane,
- zmiany ustawień z UI (próg, orientacja, wielokąty) trafiają do kolejki poleceń wątku przetwarzania.

To bezpośrednio usuwa przyczynę zawieszania V4.0.

![Docelowy przepływ](img/03_target_pipeline.svg)

## 2. Filtr czasowy głębi

**Jak to robi Magic Sand:** każdy piksel ma bufor ostatnich N odczytów (`numAveragingSlots`). Wartość jest uznawana za stabilną, gdy:
- ma co najmniej `minNumSamples` ważnych próbek,
- wariancja jest mniejsza niż `maxVariance`.

Wyświetlana wartość zmienia się dopiero, gdy nowa średnia różni się o więcej niż `hysteresis`. Przy bardzo dużej zmianie (`bigChange`, np. wsunięcie ręki) bufor jest resetowany, żeby obraz nie „ciągnął się”. Dodatkowo działa opcjonalny filtr przestrzenny i „inpainting”, czyli wypełnianie dziur z sąsiadów.

**W IX TouchDesk:**
- **mapa stołu:** filtr z wariancją i histerezą, który daje bardzo stabilne tło,
- **dłonie:** osobna, szybka ścieżka (mniejsze wygładzanie, reset przy dużej zmianie), bo dłoń musi reagować bez opóźnienia,
- piksele niestabilne (np. czarne lub błyszczące powierzchnie) są oznaczane i nie wchodzą do pomiarów.

## 3. Płaszczyzna bazowa (blat) w 3D

**Jak to robi Magic Sand:** z wnętrza obszaru roboczego (ROI zmniejszony do 75%, żeby ominąć krawędzie) każdy piksel głębi jest zamieniany na punkt 3D w mm. Do chmury punktów dopasowywana jest płaszczyzna `ax + by + cz + d = 0` z jednostkowym wektorem normalnym. Wysokość dowolnego punktu P to `elevation = −(n·P + d)`.

**W IX TouchDesk:**
- piksel → punkt 3D: `KinectSensor.CoordinateMapper.MapDepthPointToSkeletonPoint` (SDK 1.8) albo model otworkowy kamery z parametrami Kinecta v1,
- dopasowanie płaszczyzny metodą najmniejszych kwadratów z odrzucaniem punktów odstających (RANSAC lub kilka iteracji „dopasuj → odrzuć > 3σ → dopasuj”),
- **wysokość dłoni = odległość prostopadła od płaszczyzny**, liczona dla każdego piksela; dłoń to piksele 18–220 mm nad płaszczyzną,
- mapa stołu per piksel zostaje jako druga warstwa (wykrywa nierówności, podkładki itp.).

Dzięki temu wysokość przestaje zależeć od tego, jak dokładnie Kinect jest wypoziomowany pod sufitem.

![Schemat](img/01_setup_side_view.svg)

## 4. Kalibracja Kinect ↔ projektor macierzą 3D

![Kalibracja](img/04_calibration.svg)

**Jak to robi Magic Sand:**
1. Wyznacza płaszczyznę bazową (punkt 3).
2. Projektor wyświetla **szachownicę** kolejno w 5 miejscach: środek i 4 rogi.
3. Kamera RGB Kinecta znajduje narożniki szachownicy, a do każdego narożnika brana jest głębia. Powstają pary: punkt 3D (X,Y,Z) ↔ piksel projektora (u,v).
4. Użytkownik kładzie płaską płytę wyżej i powtarza 5 pozycji. Punkty z dwóch wysokości są potrzebne, by macierz poprawnie działała także nad blatem.
5. Z wszystkich par liczona jest **macierz rzutu 3×4 z 11 niewiadomymi** (DLT, najmniejsze kwadraty, rozkład QR):
   `u = (p0·X + p1·Y + p2·Z + p3) / (p8·X + p9·Y + p10·Z + 1)`, analogicznie `v`.
6. Liczony jest **błąd reprojekcji**. Za duży oznacza odrzucenie i powtórkę, poprawny wynik jest zapisywany do pliku.

**W IX TouchDesk:**
- zastępuje homografię 4-punktową z dłoni (V4.0), która jest płaska i dokładna tylko na jednej wysokości,
- szachownicę wyświetla okno Projector Surface. Do detekcji narożników potrzebna jest biblioteka (OpenCvSharp4 — licencja Apache 2.0) albo własny detektor,
- dodatkowy krok, którego Magic Sand nie ma: **sprawdzenie wymiaru w mm** na planszy A4 (linia 100 mm, markery ArUco), czyli walidacja metryczna przed włączeniem pomiarów Vector Trace,
- profil kalibracji zapisywany do pliku i wczytywany przy starcie, ponowna kalibracja tylko po przesunięciu sprzętu.

## 5. Automatyczne wykrycie obszaru roboczego

**Jak to robi Magic Sand:** progowanie mapy głębi od najdalszego do najbliższego poziomu i szukanie konturu „dziury”, która zawiera środek obrazu, czyli wnętrza skrzyni z piaskiem. Alternatywnie obszar wyznacza się z kalibracji projektora.

**W IX TouchDesk:** biurko nie ma ścianek, więc wykrywanie ścianek nie zadziała. Obszar roboczy wyznaczamy **z kalibracji projektora**: rzut prostokąta Projector Surface na płaszczyznę blatu. Ręczne wielokąty TOUCH AREA / EXCLUSION zostają jako korekta.

## 6. Czego NIE przenosimy

- Renderowania mapy wysokości z poziomicami, symulacji wody i gier (to piaskownica).
- Biblioteki openFrameworks i libfreenect: zostajemy przy C# i oficjalnym Kinect SDK 1.8 (inny sterownik niż Zadig/libusb).

## Źródła

- Magic Sand — https://github.com/thomwolf/Magic-Sand (GPL v2)
- SARndbox — https://web.cs.ucdavis.edu/~okreylos/ResDev/SARndbox/ (GPL v2)
- ofxKinectProjectorToolkit — https://github.com/genekogan/ofxKinectProjectorToolkit
