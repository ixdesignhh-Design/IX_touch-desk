# Plan rozwoju IX TouchDesk

Zasady:
- **Nie usuwamy działających funkcji.** Każdy etap zachowuje orbit/zoom, profile, Projector Surface i splash.
- **Najpierw stabilność**, potem nowe funkcje.
- Wynik etapu jest „gotowy” dopiero po teście na sprzęcie. Sama kompilacja nie wystarcza.
- Każdy etap to osobna gałąź i pull request do `main`. Wersję oznaczamy tagiem dopiero po teście.

## Etap 1 — Stabilność

- [ ] Handler Kinecta tylko kopiuje dane i ustawia sygnał; obróbka w osobnym wątku.
- [ ] Tylko najnowsza klatka: wątek UI nie dostaje więcej niż jednej oczekującej aktualizacji na strumień.
- [ ] Jedna reużywana `Bitmap` na panel (bez nowej bitmapy na klatkę, bez `Clone()` 1,2 MB).
- [ ] Obliczanie „punktu kontaktu” usunięte z pętli albo liczone tylko dla kilku kandydatów.
- [ ] Maska TOUCH AREA / EXCLUSION liczona raz po zmianie wielokątów.
- [ ] `try/catch` + log do pliku w obsłudze klatek.
- [ ] `KinectSensors.StatusChanged` → zatrzymanie i ponowne uruchomienie strumieni bez restartu aplikacji.
- [ ] Telemetria na ekranie i w pliku CSV: FPS, czas obróbki klatki, odrzucone klatki, RAM, liczba obiektów GDI/USER.

**Kryterium ukończenia:** ≥ 30 min ciągłej pracy z ruchem dłoni (docelowo 2 h). Brak „Nie odpowiada”, FPS głębi ≥ 25, RAM i GDI bez trendu wzrostowego w logu.

## Etap 2 — Poprawki logiczne

- [ ] Zwolnienie przycisku orbitu przy przejściu 1 → 2 dłonie.
- [ ] Mapa stołu w surowych współrzędnych sensora; orientacja tylko dla wyświetlania.
- [ ] Przyciski SELECT/ROTATE/PAN/ZOOM i pole „Min hand height” podłączone albo usunięte.
- [ ] Udana kalibracja projektora nie kasuje TOUCH AREA.
- [ ] Śledzenie tożsamości dłoni (L/P) między klatkami; odróżnianie dłoni od przedmiotów (ruch, wejście od krawędzi, kształt).
- [ ] Walidacja skanu stołu (np. odrzucenie, gdy coś się rusza).
- [ ] `SendInput` zamiast `mouse_event`; zwalnianie tylko przycisków wciśniętych przez program.
- [ ] Manifest DPI-aware.
- [ ] Usunięcie martwego kodu; poprawione opisy w HUD i skryptach (koniec z „V3.2”).

## Etap 3 — Kalibracja 3D

Metoda opisana w [03_MAGIC_SAND_CO_PRZENOSIMY.md](03_MAGIC_SAND_CO_PRZENOSIMY.md).

- [ ] Piksel głębi → punkt 3D (CoordinateMapper).
- [ ] Dopasowanie płaszczyzny blatu z odrzucaniem punktów odstających.
- [ ] Wysokość prostopadła do blatu; osobno lewa i prawa dłoń; pozycje XYZ w mm.
- [ ] Kalibracja projektora szachownicą na 2 wysokościach → macierz 3×4, błąd reprojekcji, zapis profilu.
- [ ] Obszar roboczy liczony z kalibracji projektora.

**Kryterium:** płaski przedmiot o znanej wysokości (np. pudełko 50 mm) mierzony w kilku miejscach blatu z rozrzutem ≤ ±5 mm. Punkt rzutowany na palec trafia w niego na wysokości 0 i 100 mm.

## Etap 4 — Tryby sterowania

- [ ] 3D Orbit (obecny), Air Mouse (kursor + PUSH = klik), Touch Surface, Gesture Commands (PUSH/PULL/SWIPE z V4.2 → akcje), Custom.
- [ ] Przełączanie bez restartu, z bezpiecznym zwalnianiem przycisków.
- [ ] Filtracja, histereza i cooldown; przypisania i czułości zapisywane w profilu.

## Etap 5 — Nowy interfejs

- [ ] Responsywny layout (TableLayoutPanel/Dock) dla 1024×768 i Full HD.
- [ ] Moduły: Dashboard, Cameras, Calibration, Gestures, Control, Vector Trace, Settings.
- [ ] Panele RGB, Depth, Hand Mask, Height Map; telemetria.
- [ ] Styl IX: grafit/granat, stal, akcenty cyan/magenta, ścięte narożniki.

## Etap 6 — Plansze A4 i walidacja metryczna

- [ ] Audyt PDF z `calibration/` (wymiary, druk 100%), ewentualnie większe markery.
- [ ] Detektor ArUco (OpenCvSharp4) w obrazie RGB.
- [ ] Kreator: drukuj → projektor pokazuje 4 pola → wykrycie → błąd w mm → zapis profilu.
- [ ] Blokada pomiarów, dopóki walidacja nie przejdzie.

## Etap 7 — Vector Trace PRO

- [ ] Segmentacja przedmiotu nad płaszczyzną blatu, z wyłączeniem dłoni.
- [ ] Prawdziwy kontur (nie otoczka wypukła), wygładzenie, uproszczenie.
- [ ] Wymiary w mm z kalibracji; wysokość z głębi.
- [ ] Otwory i rozstawy, jeśli pozwala rozdzielczość (dokładność potwierdzona pomiarami).
- [ ] Eksport SVG i DXF; rzut obrysu i wymiarów na blat.

Ograniczenia Kinecta v1 (głębia 320×240, czarne, błyszczące i przezroczyste powierzchnie) oznaczają, że **nie obiecujemy dokładności suwmiarki**. Realną dokładność ustalimy pomiarami walidacyjnymi.
