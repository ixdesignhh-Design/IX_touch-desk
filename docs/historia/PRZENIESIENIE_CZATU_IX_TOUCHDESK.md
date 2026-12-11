# IX TouchDesk — przeniesienie projektu do nowego czatu

**Data pakietu:** 11.12.2026  
**Projekt:** IX TouchDesk / IX AI Software  
**Właściciel projektu:** Irek Halk  
**Docelowa linia rozwojowa:** V4.5 (planowana; brak potwierdzonego wydania RELEASE)

## 1. Cel projektu

IX TouchDesk to system interaktywnego biurka wykorzystujący projektor oraz Kinect v1 (Xbox 360). Obraz komputera jest rzutowany na blat. Użytkownik chce obsługiwać programy 3D (m.in. Tinkercad, OrcaSlicer, Bambu Studio), obracać i powiększać modele gestami, a docelowo automatycznie mierzyć przedmioty i eksportować ich obrysy.

## 2. Stan bazowy i pliki

W `source_archives/` znajdują się trzy archiwa z rozmowy:

- `IX_TouchDesk_V4_0_RELEASE(1).zip` — źródłowa baza projektu dostarczona przez użytkownika. To wersja, którą użytkownik potwierdził jako działającą lepiej niż wcześniejsze wydania.
- `IX_TouchDesk_V4_2_SOURCE_TEST.zip` — wcześniejszy pakiet testowy. Nie traktować jako stabilnego wydania.
- `IX_TouchDesk_V4_5_SOURCE_PREVIEW.zip` — wcześniejszy pakiet określony jako SOURCE PREVIEW. Nie traktować jako pełnego, zweryfikowanego RELEASE. Zawiera m.in. `VectorTraceForm.cs`.

W `calibration/` jest `IX_Vector_Trace_4xA4_Calibration_Board.pdf` — wcześniejszy projekt plansz A4. Przed wykorzystaniem produkcyjnym trzeba sprawdzić geometrię, wymiary znaczników, druk 100% i zgodność detektora markerów w aplikacji. Nie zakładać, że PDF jest już zintegrowany z aplikacją.

W `assets/` znajdują się zdjęcia stanowiska, Kinecta i dokumentacji projektora udostępnione w rozmowie.

## 3. Sprzęt i środowisko

- Windows 10, AMD64/x64.
- Kinect v1 / Xbox 360, Kinect SDK 1.8.
- Projektor rzutujący obraz na blat biurka; rozdzielczość robocza wcześniej podawana: 1024×768.
- Kinect zamontowany wysoko nad monitorem, skierowany na blat pod kątem — NIE jest to kamera patrząca pionowo w dół. W obliczeniach wysokości trzeba uwzględnić perspektywę i płaszczyznę blatu.
- Kinect v1: RGB i Depth; Depth 320×240 przy ok. 30 FPS, RGB 640×480 przy ok. 30 FPS.
- Ścieżka biblioteki SDK w typowym środowisku: `C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll`.
- Projekt jest C# WinForms, .NET Framework 4.8, x64; użytkownik pracuje w VS Code, nie Visual Studio. SDK .NET 8 jest zainstalowane, ale projekt targetuje net48.
- Uruchomienie z katalogu projektu: `START_IX_TOUCHDESK.bat`.

## 4. Potwierdzone zachowanie i istniejące funkcje

- Użytkownik potwierdził, że V4.0 działała znacznie lepiej niż poprzednia wersja.
- V4.0 zawierała dotychczasowe sterowanie 3D: jedna ręka do orbit/obracania, dwie ręce do pinch zoom; kalibrację; osobne okno Projector Surface; interfejs/splash IX.
- W historii wcześniejszych wersji były RGB/Depth, śledzenie dłoni, obrót/odbicie obrazu z powodu orientacji montażu oraz mapowanie na obszar projekcji.
- Nie wolno usuwać działających funkcji przy dodawaniu nowych.

## 5. Krytyczny błąd V4.0

Po około 5 minutach aplikacja całkowicie przestaje odpowiadać, a podgląd kamery znika. Użytkownik doprecyzował, że zawiesza się sama aplikacja, niekoniecznie cały Windows.

Hipoteza do zweryfikowania w kodzie: nadmierne kolejkowanie aktualizacji UI przez `BeginInvoke`, tworzenie wielu bitmap na klatkę RGB/Depth, niezwalnianie obiektów GDI/Bitmap lub blokowanie wątku UI. Wcześniejsza rozmowa wskazała, że obsługa każdej klatki może tworzyć nowe bitmapy i wrzucać je do kolejki interfejsu; to hipoteza, nie potwierdzony pomiar wycieku.

Wymagane działania:
- oddzielić przetwarzanie Kinecta od UI;
- stosować model latest-frame-wins, maksymalnie jedną oczekującą aktualizację podglądu na strumień;
- nie kolejkować przestarzałych klatek;
- kontrolować i zwalniać bitmapy/zasoby GDI;
- obsłużyć błędy i ponowne otwarcie strumienia bez restartu całej aplikacji;
- monitorować FPS, czas przetwarzania, RAM i liczbę obiektów GDI;
- test ciągły co najmniej 30 minut (docelowo dłuższy) bez utraty podglądu i zawieszenia.

## 6. Wymagania V4.5 — bez usuwania funkcji

### A. Stabilność

Naprawa zawieszania i znikającego obrazu ma najwyższy priorytet. Nie maskować problemu automatycznym restartem aplikacji.

### B. Widoki Kinecta i telemetria

Użytkownik chce widok wszystkich dostępnych danych sensora. Interfejs powinien mieć osobne panele:
- RGB Camera — rzeczywisty strumień kolorowy;
- Depth Camera — rzeczywista mapa głębi;
- Hand Mask / Hand Tracking — przetworzony widok segmentacji/śledzenia dłoni, nie osobna kamera;
- Height Map — przetworzona wizualizacja wysokości względem blatu, nie osobna kamera.

Telemetria: stan sensora, rozdzielczości, FPS, liczba śledzonych dłoni, XYZ, wysokość dłoni, opóźnienie klatek, RAM/GDI. Kinect v1 ma fizycznie kamerę RGB i sensor głębi; dodatkowe panele są wizualizacjami danych.

### C. Nowoczesny, responsywny interfejs

Obecny interfejs użytkownik ocenia jako przestarzały i niedopasowujący się do rozmiaru okna. Wymagany jest nowoczesny IX UI: ciemny grafit/granat, stalowe panele, akcenty cyan/magenta, ścięte narożniki, czytelna typografia i responsywny layout. Dostosowanie do różnych rozdzielczości, w tym 1024×768 i Full HD. Proponowane moduły: Dashboard, Cameras, Calibration, Gestures, Control, Vector Trace, Settings. Zachować Projector Surface i splash.

### D. Przełączane sposoby sterowania

Tryby do wdrożenia jako rzeczywiście działające funkcje, nie same panele diagnostyczne:
- 3D Orbit — jedna ręka orbit, dwie ręce zoom;
- Air Mouse — kursor i gest PUSH jako kliknięcie;
- Touch Surface — dotychczasowe mapowanie powierzchni;
- Gesture Commands — gesty PUSH/PULL/SWIPE przypisane do konkretnych akcji;
- Custom — konfigurowalne przypisania i czułości.

Zmiana trybu bez restartu. Bezpieczne zwalnianie wciśniętych przycisków myszy przy zmianie trybu, filtracja, histereza i cooldown przeciw przypadkowym gestom.

### E. Pomiar wysokości dłoni i kalibracja 3D blatu

Kinect jest ustawiony pod kątem względem blatu. Nie obliczać wysokości jako prostego odejmowania surowej głębokości od stałej. Należy skalibrować płaszczyznę roboczą blatu w przestrzeni 3D i obliczać prostopadłą odległość dłoni od tej płaszczyzny. Pokazywać osobno lewą i prawą dłoń, wartości w mm/cm i pozycje XYZ. Uwzględnić orientację sensora, perspektywę i granice projekcji.

### F. IX Vector Trace PRO

Użytkownik chce położyć przedmiot na biurku, a system ma automatycznie wykryć jego obrys, zwymiarować go i wyeksportować geometrię do SVG/DXF. Funkcje docelowe:
- wykrywanie obrysu 2D;
- długość/szerokość w mm po kalibracji;
- szacowanie wysokości z Depth;
- wykrywanie otworów i rozstawów, jeśli rozdzielczość i kontrast na to pozwalają;
- korekta konturu i eksport SVG/DXF;
- rzutowanie obrysu i wymiarów na biurko.

Wymiary muszą wynikać z rzeczywistej kalibracji, nie z arbitralnego przelicznika pikseli. Ograniczenia Kinect v1: Depth 320×240, problemy z czarnymi, błyszczącymi i przezroczystymi powierzchniami; nie obiecywać dokładności suwmiarki ani 0,1 mm bez pomiarów walidacyjnych.

## 7. Kalibracja planszami A4 — ważne ustalenia

Użytkownik chce, aby aplikacja miała wbudowane plansze do wydruku. Pomysł: cztery plansze A4 umieszczane w czterech rogach obszaru roboczego. Projektor ma wyświetlać cztery pola/ramki, w których użytkownik układa arkusze. Kamera rozpoznaje unikalne znaczniki na kartkach.

Wymagania kreatora:
1. PRINT CALIBRATION BOARD — druk czterech stron A4 z jednoznacznymi identyfikatorami/markerami i znanymi wymiarami.
2. CALIBRATE WORKSPACE — projektor wyświetla cztery pola pozycjonujące TL/TR/BL/BR.
3. Kamera wykrywa markery i oblicza ich wzajemne położenie.
4. Wyznaczyć transformację RGB camera → plane/workspace → projector.
5. Zweryfikować wymiar kontrolny i wyświetlić błąd kalibracji w mm.
6. Zapisać profil kalibracji i blokować eksport wymiarowy, dopóki kalibracja nie przejdzie walidacji.

Uwaga techniczna: sam fakt położenia czterech arkuszy w rogach nie wystarczy do poznania ich globalnego położenia, jeśli markery nie mają wspólnego układu współrzędnych albo arkusze nie są poprawnie zarejestrowane. Projektorowe ramki służą do ustawienia arkuszy, ale nie są same w sobie wzorcem metrycznym. Konieczna jest znana geometria markerów i spójne powiązanie układu czterech stron. Wcześniejszy PDF jest prototypem i wymaga audytu przed użyciem.

## 8. Tablica interaktywna / Vivitek

W rozmowie pokazano instrukcję projektora oznaczonego **Vivitek D795WT** (nie D757WT — wcześniejsze rozpoznanie D757WT było pomyłką). Użytkownik pyta o wykorzystanie tablicy interaktywnej z zestawu jako poziomej powierzchni na biurku.

Nie ustalono jeszcze producenta/modelu tablicy ani technologii dotyku. Samo zdjęcie instrukcji D795WT identyfikuje projektor, nie tablicę. Przed decyzją o zakupie/wykorzystaniu trzeba uzyskać zdjęcie całej tablicy, tabliczki znamionowej, ramy/narożników i złączy. Trzeba ustalić, czy system dotykowy działa poziomo i czy ma USB/sterowniki Windows. Możliwa koncepcja: tablica jako precyzyjny interfejs dotykowy, Kinect jako śledzenie gestów/obiektów; ale zgodność nie jest potwierdzona.

## 9. Zasady pracy z użytkownikiem

- Odpowiadać po polsku.
- Użytkownik chce pełnych, działających wydań i gotowych ZIP-ów, nie fragmentów kodu ani atrap diagnostycznych.
- Nie usuwać żadnych działających funkcji; najpierw sprawdzić kod i zachować istniejące zachowanie.
- Użytkownik pracuje w VS Code, nie Visual Studio.
- Nie twierdzić, że skompilowano lub przetestowano, jeśli nie wykonano rzeczywistego build/testu.
- Nie mylić V4.5 SOURCE PREVIEW z ukończonym wydaniem V4.5 RELEASE.
- Najpierw naprawić zawieszanie, potem przebudować UI i dołożyć kalibrację/Vector Trace.
- Gdy pojawi się nowy plik źródłowy, przeanalizować go zamiast zgadywać na podstawie tej notatki.

## 10. Zalecany pierwszy krok w nowym czacie

Otworzyć i przeanalizować `source_archives/IX_TouchDesk_V4_0_RELEASE(1).zip` jako bazę. Porównać zawartość V4.2 TEST i V4.5 SOURCE PREVIEW, ale nie przyjmować automatycznie ich zmian. Sporządzić mapę istniejących funkcji i wątków/obsługi klatek. Następnie naprawić pipeline RGB/Depth i wykonać test ciągły. Dopiero potem implementować kolejne moduły.
