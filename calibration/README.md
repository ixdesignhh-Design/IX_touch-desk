# Plansze kalibracyjne A4

`IX_Vector_Trace_4xA4_Calibration_Board.pdf`: 4 strony A4 (TOP LEFT, TOP RIGHT, …), na każdej:
- 4 markery **ArUco DICT_4X4_100**, bok 35 mm (ID 0–15, po 4 na stronę),
- linia kontrolna 100 mm i odcinek 50 mm,
- instrukcja: druk 100%, bez dopasowania do strony, płasko na blacie.

## Stan

**Prototyp. Plansze nie są zintegrowane z aplikacją**: w kodzie nie ma detektora ArUco.

Przed użyciem trzeba:
1. Wydrukować w skali 100% i zmierzyć linię 100 mm linijką.
2. Sprawdzić, czy markery są wykrywalne z wysokości montażu Kinecta. 35 mm przy kamerze 640×480 z odległości > 1 m to ok. 15–20 px na marker, czyli na granicy wykrywalności. Możliwe, że trzeba je powiększyć do 60–80 mm.
3. Ustalić wspólny układ współrzędnych 4 arkuszy. Same ramki z projektora nie są wzorcem metrycznym. Patrz [../docs/04_ROADMAPA.md](../docs/04_ROADMAPA.md), etap 6.
