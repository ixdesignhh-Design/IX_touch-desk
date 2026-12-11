IX TOUCHDESK V4.0 — IX AI SOFTWARE

Baza: V3.2 SPATIAL RELEASE.

V4.0:
- automatyczny skan/kalibracja stołu po starcie Kinecta
- kalibracja projektora 4 punkty: prawy dół -> prawy góra -> lewy góra -> lewy dół
- kalibracja dłonią w powietrzu, bez klikania/dotykania stołu
- homografia 4-punktowa zamiast affine 3x3
- jedna ręka = względny orbit/rotate bez skoku kursora
- dwie ręce = pinch/spread zoom
- profile Windows/Tinkercad/Fusion 360/OrcaSlicer/Bambu Studio
- branding IX AI Software i animowany splash V4.0

Uruchomienie w VS Code / PowerShell:
cd "D:\IXAI\touchbeamer\V4.0"
.\START_IX_TOUCHDESK.bat

UWAGA: ten pakiet został zweryfikowany statycznie w środowisku Linux. Ostateczna kompilacja net48 + Microsoft.Kinect SDK 1.8 musi odbyć się na Windows.
