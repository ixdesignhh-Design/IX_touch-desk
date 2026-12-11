# Historia wersji

| Wersja | Data plików | Status | Najważniejsze zmiany |
|---|---|---|---|
| V3.2 SPATIAL | 09.2026 | archiwalna | odejście od klikania; Kinect jako kontroler przestrzenny XYZ; profile aplikacji; kalibracja Touch Frame 3×3 |
| **V4.0 RELEASE** | 08.10.2026 | **baza, gałąź `main`** | automatyczny skan stołu; kalibracja projektora 4 pkt dłonią w powietrzu; homografia; 1 dłoń = względny orbit, 2 dłonie = zoom; branding i splash IX. Działa wyraźnie lepiej niż poprzednie, ale **zawiesza się po ok. 5 min** |
| V4.2 SOURCE TEST | 11.10.2026 | eksperyment, gałąź `archiwum/v4.2-test` | okno GESTURES / HEIGHT METER: wysokość 2 dłoni, wykres ~5 s, prędkość Z, PUSH/PULL/SWIPE tylko do podglądu; „nauka” bez wpływu na progi |
| V4.5 SOURCE PREVIEW | 28.10.2026 | eksperyment, gałąź `archiwum/v4.5-preview` | bufor podglądu z timerem zamiast BeginInvoke na klatkę; okno VECTOR TRACE PRO (otoczka wypukła, ręczna skala mm/piksel, SVG); panel boczny z przewijaniem. **Nie zawiera V4.2** |

Wszystkie trzy wersje (V4.0, V4.2, V4.5) **kompilują się** bez błędów (sprawdzone 11.12.2026). Na sprzęcie przetestowana jest tylko V4.0.

**Korekta:** notatka przekazania opisuje Kinect jako zamontowany „wysoko nad monitorem”. W rzeczywistości Kinect wisi pod sufitem obok projektora i patrzy w dół na blat (patrz [GALERIA.md](GALERIA.md)).

Oryginalne opisy wersji są w [historia/](historia/), razem z notatką przekazania projektu ([historia/PRZENIESIENIE_CZATU_IX_TOUCHDESK.md](historia/PRZENIESIENIE_CZATU_IX_TOUCHDESK.md)).
