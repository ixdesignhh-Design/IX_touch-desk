# Plan rozwoju IX TouchDesk

Zasady:
- **Nie usuwamy działających funkcji.** Każdy etap zachowuje orbit/zoom, profile, Projector Surface i splash.
- **Najpierw stabilność**, potem nowe funkcje.
- Wynik etapu jest „gotowy” dopiero po teście na sprzęcie. Sama kompilacja nie wystarcza.
- Każdy etap to osobna gałąź i pull request do `main`. Wersję oznaczamy tagiem dopiero po teście.

**Stan (11.12.2026):** etapy 1–5 i 7 są zrobione w kodzie na gałęzi `v5.0-beta` (V5.0 BETA, opis: [06_V5_0_BETA.md](06_V5_0_BETA.md)). `[x]` oznacza tu **„w kodzie, sprawdzone testami syntetycznymi / w symulacji, czeka na test sprzętowy”**, a nie „gotowe”. Żaden etap nie spełnił jeszcze kryterium ukończenia, bo to wymaga testu na stanowisku.

## Etap 1 — Stabilność

- [x] Handler Kinecta tylko kopiuje dane i ustawia sygnał; obróbka w osobnym wątku.
- [x] Tylko najnowsza klatka: wątek UI nie dostaje więcej niż jednej oczekującej aktualizacji na strumień.
- [x] Jedna reużywana `Bitmap` na panel (bez nowej bitmapy na klatkę, bez `Clone()` 1,2 MB).
- [x] Obliczanie „punktu kontaktu” usunięte z pętli albo liczone tylko dla kilku kandydatów.
- [x] Maska TOUCH AREA / EXCLUSION liczona raz po zmianie wielokątów.
- [x] `try/catch` + log do pliku w obsłudze klatek.
- [x] `KinectSensors.StatusChanged` → zatrzymanie i ponowne uruchomienie strumieni bez restartu aplikacji.
- [x] Telemetria na ekranie i w pliku CSV: FPS, czas obróbki klatki, odrzucone klatki, RAM, liczba obiektów GDI/USER.

**Kryterium ukończenia:** ≥ 30 min ciągłej pracy z ruchem dłoni (docelowo 2 h). Brak „Nie odpowiada”, FPS głębi ≥ 25, RAM i GDI bez trendu wzrostowego w logu.

## Etap 2 — Poprawki logiczne

- [x] Zwolnienie przycisku orbitu przy przejściu 1 → 2 dłonie.
- [x] Mapa stołu w surowych współrzędnych sensora; orientacja tylko dla wyświetlania.
- [x] Przyciski SELECT/ROTATE/PAN/ZOOM i pole „Min hand height” podłączone albo usunięte.
- [x] Udana kalibracja projektora nie kasuje TOUCH AREA.
- [x] Śledzenie tożsamości dłoni (L/P) między klatkami; odróżnianie dłoni od przedmiotów (ruch, wejście od krawędzi, kształt).
- [x] Walidacja skanu stołu (np. odrzucenie, gdy coś się rusza).
- [x] `SendInput` zamiast `mouse_event`; zwalnianie tylko przycisków wciśniętych przez program.
- [x] Manifest DPI-aware.
- [x] Usunięcie martwego kodu; poprawione opisy w HUD i skryptach (koniec z „V3.2”).

## Etap 3 — Kalibracja 3D

Metoda opisana w [03_MAGIC_SAND_CO_PRZENOSIMY.md](03_MAGIC_SAND_CO_PRZENOSIMY.md).

- [x] Piksel głębi → punkt 3D (CoordinateMapper).
- [x] Dopasowanie płaszczyzny blatu z odrzucaniem punktów odstających.
- [x] Wysokość prostopadła do blatu; osobno lewa i prawa dłoń; pozycje XYZ w mm.
- [x] Kalibracja projektora na 2 wysokościach → macierz 3×4, błąd reprojekcji, zapis profilu. *Zamiast szachownicy: 12 punktów wyświetlanych kolejno przez projektor i wykrywanych w RGB; drugi poziom to płaska płyta 60–150 mm.*
- [x] Obszar roboczy liczony z kalibracji projektora.

**Kryterium:** płaski przedmiot o znanej wysokości (np. pudełko 50 mm) mierzony w kilku miejscach blatu z rozrzutem ≤ ±5 mm. Punkt rzutowany na palec trafia w niego na wysokości 0 i 100 mm.

## Etap 4 — Tryby sterowania

- [x] 3D Orbit (obecny), Air Mouse (kursor + PUSH = klik), Touch Surface, Gesture Commands (PUSH/PULL/SWIPE z V4.2 → akcje). Dodatkowo PREVIEW (bez sterowania).
- [ ] Custom (własne przypisania poza klawiszami gestów) — nie zrobione.
- [x] Przełączanie bez restartu, z bezpiecznym zwalnianiem przycisków.
- [x] Filtracja, histereza i cooldown; przypisania i czułości zapisywane w profilu.

## Etap 5 — Nowy interfejs

- [x] Responsywny layout (TableLayoutPanel/Dock) dla 1024×768 i Full HD.
- [x] Moduły jako zakładki: CONTROL (tryby, profile, gesty), CALIBRATION, AREAS, VECTOR TRACE, SYSTEM; podgląd kamer i diagnostyka w części głównej.
- [x] Panele RGB, Depth, Hand Mask, Height Map; telemetria.
- [x] Styl IX: grafit/granat, stal, akcenty cyan/magenta, ścięte narożniki.

## Etap 6 — Plansze A4 i walidacja metryczna

- [ ] Audyt PDF z `calibration/` (wymiary, druk 100%), ewentualnie większe markery.
- [ ] Detektor ArUco (OpenCvSharp4) w obrazie RGB — nie zrobione (wymaga OpenCV i sprawdzenia, czy markery 35 mm są czytelne z ~0,95 m).
- [ ] Kreator: drukuj → projektor pokazuje 4 pola → wykrycie → błąd w mm → zapis profilu.
- [ ] Blokada pomiarów, dopóki walidacja nie przejdzie.
- [x] Tymczasowo: walidacja skali pudełkiem o znanych wymiarach (VECTOR TRACE → SCALE VALIDATION), korekta skali 0,8–1,2.

## Etap 7 — Vector Trace PRO

- [x] Segmentacja przedmiotu nad płaszczyzną blatu, z wyłączeniem dłoni.
- [x] Prawdziwy kontur (nie otoczka wypukła), wygładzenie, uproszczenie.
- [x] Wymiary w mm z kalibracji; wysokość z głębi.
- [ ] Otwory i rozstawy, jeśli pozwala rozdzielczość (dokładność potwierdzona pomiarami) — nie zrobione; najpierw pomiary walidacyjne.
- [x] Eksport SVG i DXF; rzut obrysu i wymiarów na blat.

Ograniczenia Kinecta v1 (głębia 320×240, czarne, błyszczące i przezroczyste powierzchnie) oznaczają, że **nie obiecujemy dokładności suwmiarki**. Realną dokładność ustalimy pomiarami walidacyjnymi.
