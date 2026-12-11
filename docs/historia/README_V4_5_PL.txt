IX TOUCHDESK V4.5 — SOURCE PREVIEW (NIE RELEASE)

Bazą jest pełny kod źródłowy V4.0.
Dodano okno VECTOR TRACE PRO: wykrywanie największego obiektu ponad skalibrowanym pustym blatem, podgląd konturu, wymiar prostokąta ograniczającego i eksport SVG.
UWAGA: kontur jest na razie otoczką wypukłą (convex hull), więc wklęsłości i otwory nie są odwzorowane. Skala mm/piksel jest ustawiana ręcznie i bez wzorca nie daje wiarygodnych wymiarów. Nie jest to skaner precyzyjny.
Poprawiono obsługę podglądów RGB/DEPTH i tekstu statusu: najnowsze klatki zastępują stare, bez BeginInvoke dla każdej klatki. Zmniejsza to ryzyko narastającej kolejki UI, ale nie gwarantuje usunięcia wszystkich przyczyn zawieszeń.
Nie usunięto istniejących funkcji V4.0. Inne żądane funkcje (pełny nowy HUD, dokładna kalibracja 3D, DXF, wykrywanie otworów, nowe tryby sterowania) NIE zostały jeszcze zaimplementowane.

Uruchom START_IX_TOUCHDESK.bat na Windows 10 z .NET SDK i Kinect SDK 1.8.
Kompilacja nie była możliwa w bieżącym środowisku (brak dotnet/MSBuild/Windows).
