# IX TouchDesk

**English** | [Polski](README.pl.md)

**An interactive desk built from a projector and a Kinect v1.** The computer screen is projected onto the desktop, and the Kinect tracks hands above it. Mid-air hand gestures rotate and zoom models in 3D software (Tinkercad, Fusion 360, OrcaSlicer, Bambu Studio). The long-term goal is for the system to also measure objects placed on the desk and export their outlines to SVG/DXF.

Author: Irek Halk · IX AI Software

<p align="center">
<img src="docs/media/demo_orbit.gif" width="300" alt="Rotating a 3D model in Tinkercad with a hand above the desk">
&nbsp;
<img src="docs/media/setup_top_view.jpg" width="420" alt="Workstation from above: monitors and the image projected onto the desk">
</p>

<p align="center"><i>Rotating a Tinkercad model with a hand in mid-air above the desk · workstation from above</i><br>
Full-quality videos: <a href="docs/media/demo_orbit_1.mp4">demo 1</a> · <a href="docs/media/demo_orbit_2.mp4">demo 2</a> · more photos in the <a href="docs/GALERIA.md">gallery</a></p>

> **Project status (12/2026):** this branch, `v5.0-beta`, contains **V5.0 BETA**. It is a rewrite of the processing core that removes the cause of the V4.0 freeze and adds 3D calibration, control modes, a new interface and Vector Trace. **V5.0 BETA has not been tested on the real hardware yet.** So far it has been compiled, checked with 49 synthetic tests and run in simulation mode. The `main` branch still contains **V4.0**, the latest version confirmed to work on the workstation. Hardware test procedure: [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md) (Polish).

> 📝 The detailed documentation in `docs/` is in Polish; this README is the English overview. All diagrams are in English.

---

## Contents

1. [How it works](#how-it-works)
2. [Hardware and software](#hardware-and-software)
3. [Installation and running](#installation-and-running)
4. [First run, step by step](#first-run-step-by-step)
5. [Controls](#controls)
6. [Vector Trace](#vector-trace)
7. [Repository layout](#repository-layout)
8. [Known limitations](#known-limitations)
9. [Roadmap](#roadmap)
10. [Detailed documentation](#detailed-documentation)
11. [Credits and licensing](#credits-and-licensing)

---

## How it works

![Workstation diagram](docs/img/01_setup_side_view.svg)

1. The **Kinect v1** delivers two streams at 30 frames per second: a 640×480 RGB color image and a 320×240 depth map (the distance from the camera to each point, in mm). The SDK callbacks only copy the data. All processing runs on a separate background thread, and the window only displays the latest result, so slow processing can no longer freeze the interface.
2. On startup the program **scans the empty desk**. The scan is rejected if anything moves, and it is retried automatically. The program then fits a **3D plane** to the desk, which gives the Kinect's tilt and distance. Hand height is measured **perpendicular to the desk**, not along the camera axis.
3. Pixels above the desk are grouped into blobs. A blob counts as a **hand** only if it enters from the edge of the work area (an arm). Other blobs are **objects**, and an object that stays still for about 5 s becomes part of the background. Hands keep their identity from frame to frame and are labelled L/R.
4. For each hand the program finds the fingertip, the palm height (median within 75 mm of the tip) and contact with the desk. These drive the selected **control mode**.
5. **Projector calibration** projects dots onto the desk, finds them in the RGB image and converts them to 3D points. The result is a homography on the desk plane, or a full 3×4 projection matrix if a raised board is also measured. The 4-point hand calibration from V4.0 is still available.
6. **Vector Trace** measures objects lying on the desk (outline, dimensions, height) and exports them to SVG/DXF.

![Target architecture](docs/img/03_target_pipeline.svg)

Architecture and details: [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md). How V4.0 works: [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) (both in Polish).

## Hardware and software

| Item | Model / version | Notes |
|---|---|---|
| Sensor | Kinect v1 (Xbox 360) | with power supply / USB adapter; a USB 2.0 port works best |
| Projector | BenQ MP620P (native 1024×768) | ceiling-mounted, projecting down onto the desk |
| Mounting | Kinect and projector side by side under the ceiling | both face down at the desk; the Kinect is slightly tilted |
| Kinect → desk distance | approx. 0.85–1.0 m | from the live diagnostics: MIN/MAX ≈ 800–998 mm |
| OS | Windows 10 x64 | |
| Driver and library | **Kinect for Windows SDK 1.8** | `C:\Program Files\Microsoft SDKs\Kinect\v1.8\Assemblies\Microsoft.Kinect.dll` |
| Build | .NET SDK (e.g. 8.x) + .NET Framework 4.8 Developer Pack | the project targets `net48`, x64 |
| Editor | VS Code | ready-made *Build + Run* task in `.vscode/tasks.json` |

<p>
<img src="docs/media/kinect_ceiling_mount.jpg" width="32%" alt="Kinect v1 hanging from the ceiling next to the projector, facing down at the desk">
<img src="docs/media/projector_benq_mp620p.jpg" width="32%" alt="BenQ MP620P projector mounted on the ceiling">
<img src="docs/media/tinkercad_on_desk.jpg" width="32%" alt="Tinkercad projected onto the desk">
</p>

> ⚠️ **Drivers:** if the **Magic Sand** AR sandbox (libfreenect + Zadig) has been installed on the same computer, Zadig may have replaced the Kinect driver with WinUSB/libusb. Kinect SDK 1.8 then either cannot see the sensor or runs unreliably. In *Device Manager* the Kinect should appear as Microsoft "Kinect for Windows" devices.

## Installation and running

```bat
git clone https://github.com/ixdesignhh-Design/IX_touch-desk.git
cd IX_touch-desk
git checkout v5.0-beta
START_IX_TOUCHDESK.bat
```

The `setup_and_run.bat` script:
1. copies `Microsoft.Kinect.dll` from the Kinect SDK 1.8 installation into `lib\` if it is not there yet (the DLL is not stored in the repository),
2. builds the project with `dotnet build IXTouchDesk.csproj -c Release -p:Platform=x64`. The build is incremental; `setup_and_run.bat clean` deletes `bin\` and `obj\` first,
3. starts `bin\x64\Release\net48\IXTouchDesk.exe`.

**`START_SIMULATION.bat`** starts the program with a simulated Kinect (`--simulate`): a tilted desk, a box that appears after a few seconds, and moving hands. Use it to explore the interface without the hardware. Windows input stays off until you enable it.

In VS Code, just press `Ctrl+Shift+B` (task *Build + Run IX TouchDesk*).

Settings (`settings.ini`), the desk map, logs and telemetry are stored in `%LOCALAPPDATA%\IXTouchDesk\`.

## First run, step by step

1. Clear the desk and keep your hands away. Right after the Kinect starts, the program **scans the desk automatically**. The **CALIBRATION** tab then shows the Kinect tilt, the distance to the desk and the flatness. To repeat the scan, press **SCAN EMPTY TABLE**.
2. **SHOW SURFACE** opens the Projector Surface window. Drag it to the projector screen, stretch it over the working area and press **LOCK SURFACE**.
3. **AUTO CALIBRATION (projected dots)**: the window shows 12 dots, one after another, and the Kinect RGB camera finds them. Keep the desk clear. For a full 3D calibration, also tick *Also measure on a raised flat board*; the program will ask you to place a flat board 60–150 mm high. If the camera cannot see the projected dots, use **HAND 4-POINT (legacy V4.0)** instead.
4. Optional, **AREAS** tab: **DRAW TOUCH AREA** / **+ EXCLUSION ZONE**. Left-click vertices on the depth preview, right-click to close the polygon. Without a drawn area, the work area comes from the projector calibration.
5. **CONTROL** tab: choose the control mode and the application profile, then tick **ENABLE WINDOWS INPUT**. **Ctrl+Alt+K** turns input on or off from any application (emergency stop).

Orientation and mirroring affect only the preview, so changing them no longer requires a new desk scan.

## Controls

![Controls](docs/img/05_controls.svg)

| Mode | What it does |
|---|---|
| **PREVIEW** | hands and gestures are shown, nothing is sent to Windows |
| **3D ORBIT** | as in V4.0: 1 hand moving = drag (orbit, or pan if *1 hand = PAN* is ticked), 2 hands apart / together = mouse wheel (zoom). The button is chosen per profile: LEFT / RIGHT / MIDDLE / SHIFT+MIDDLE / SHIFT+RIGHT (defaults = V4.0). The button is pressed only when the hand starts moving, and released when a second hand appears |
| **AIR MOUSE** | the cursor follows the fingertip: onto the projected image with a projector calibration, otherwise the work area is stretched over the screen. A quick push down = left click |
| **TOUCH** (experimental) | fingertip on the desk = left button down, lifted = up; dragging works |
| **GESTURES** | PUSH / PULL / SWIPE ← → ↑ ↓ send keys set in the CONTROL tab (e.g. `CTRL+Z`, `F6`) |

The detection heights (active range and touch threshold) are set in the CONTROL tab. Only buttons and modifier keys pressed by the program are ever released, and everything is released when the hands disappear, when the mode changes or when the Kinect stops delivering frames.

## Vector Trace

1. Scan the empty desk, then place objects inside the work area and keep your hands out of view.
2. **CAPTURE OUTLINE** averages 20 depth frames and traces the true outer outline of each object (concave shapes are kept), measured on the desk plane in mm.
3. Results: length × width (minimum-area rectangle), height, area, perimeter, with a 10 mm grid preview.
4. **EXPORT SVG** / **EXPORT DXF** (R12, closed polylines in mm). The outline can also be projected back onto the desk.
5. **SCALE VALIDATION**: measure a box with calipers, enter its size, press **CHECK LARGEST**, then **APPLY SCALE** to correct the scale (0.8–1.2).

One depth pixel covers about 3.3 mm of the desk at ~0.95 m, so expect errors of a few millimetres, not caliper accuracy. Black, shiny and transparent surfaces may not be visible to the Kinect.

## Repository layout

```
IX_touch-desk/
├── src/
│   ├── Program.cs              entry point: DPI, log, single instance, splash → main window
│   ├── Core/                   processing core, no Kinect or WinForms dependency
│   │   ├── DepthEngine.cs      background thread: desk scan, plane, masks, hands, previews
│   │   ├── ControlEngine.cs    control modes (orbit, air mouse, touch, gestures)
│   │   ├── Geometry.cs         plane fit (RANSAC), homography, 3×4 projection, contours
│   │   ├── ProjectorMap.cs     projector calibration
│   │   ├── VectorTrace.cs      object outlines, dimensions, SVG/DXF
│   │   ├── Filters.cs          One Euro filter, gesture detector
│   │   ├── Settings.cs, Log.cs settings.ini, log files
│   │   └── SimulatedSource.cs  simulated Kinect (--simulate)
│   ├── Kinect/KinectSource.cs  Kinect SDK 1.8, reconnect, watchdog
│   ├── Win/WinInput.cs         SendInput, WinAPI
│   └── UI/                     main window, Projector Surface, telemetry, splash, About
├── tests/EngineTests/          synthetic tests of the core (dotnet run, Windows or Linux)
├── calibration/                A4 boards with ArUco markers (prototype, not integrated yet)
├── docs/                       documentation, analysis, plan, illustrations (Polish)
├── lib/                        Microsoft.Kinect.dll goes here (copied by the script)
├── IXTouchDesk.csproj          SDK-style project, net48, x64, WinForms
├── setup_and_run.bat           build + run
├── START_IX_TOUCHDESK.bat      shortcut to the above
└── START_SIMULATION.bat        run without a Kinect
```

Running the core tests (needs the .NET 8 SDK; Kinect not required):

```bat
dotnet run -c Release --project tests/EngineTests
```

Archive branches (earlier experiments, **not** releases): `archiwum/v4.2-test` (height meter / gesture preview window) and `archiwum/v4.5-preview` (preview buffer, convex-hull Vector Trace). Their ideas are included in V5.0 in a reworked form.

## Known limitations

- **Not tested on hardware.** V5.0 BETA has to pass the hardware test (30 min without "Not responding", depth ≥ 25 FPS, no RAM/GDI growth in the telemetry CSV) before it replaces V4.0 on `main`.
- **Kinect v1 minimum range is 800 mm.** With the desk at ~950 mm, hands are visible only up to about 150 mm above the desk. Mounting the Kinect higher increases this range.
- Projector auto-calibration depends on the Kinect RGB camera seeing the projected dots clearly. This has not been checked on the workstation yet; the hand 4-point calibration is the fallback.
- The A4 / ArUco calibration boards are not integrated yet (this needs OpenCV). Scale is validated with a box of known size instead.
- The TOUCH mode is experimental: with 3.3 mm per depth pixel, the contact threshold needs tuning on the real desk.

Analysis of the V4.0 bugs that V5.0 addresses: [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) (Polish).

## Roadmap

| Stage | Status |
|---|---|
| 1. Stability: separate thread, latest frame only, reconnect, telemetry | in code, waiting for the hardware test |
| 2. Logic fixes for V4.0 | in code, waiting for the hardware test |
| 3. 3D calibration of the desk and projector | in code, waiting for the hardware test |
| 4. Control modes (3D Orbit, Air Mouse, Touch, Gestures) | in code, waiting for the hardware test |
| 5. New responsive IX interface | in code, waiting for the hardware test |
| 6. A4 boards (ArUco) and metric validation | partly: box-based scale validation; ArUco not started |
| 7. Vector Trace PRO | in code, waiting for the hardware test |

Details and completion criteria: [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) (Polish).

## Detailed documentation

All files below are in Polish.

| File | Contents |
|---|---|
| [docs/06_V5_0_BETA.md](docs/06_V5_0_BETA.md) | **V5.0 BETA**: architecture, what changed, calibration, hardware test procedure |
| [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) | how V4.0 works, step by step, with references to the code |
| [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) | bug analysis of V4.0, assessment of V4.2 and V4.5 |
| [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md) | which techniques we take from the AR sandbox and how |
| [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) | work plan with completion criteria |
| [docs/05_HISTORIA_WERSJI.md](docs/05_HISTORIA_WERSJI.md) | V3.2 → V4.0 → V4.2 → V4.5 → V5.0 BETA |
| [docs/GALERIA.md](docs/GALERIA.md) | workstation photos, app screenshots, videos |
| [docs/PRZENIESIENIE_CZATU.md](docs/PRZENIESIENIE_CZATU.md) | project handoff note for a new chat |
| [calibration/README.md](calibration/README.md) | A4 calibration boards |

## Credits and licensing

- **Magic Sand** (Thomas Wolf et al., GPL v2) and **SARndbox / Augmented Reality Sandbox** (Oliver Kreylos, UC Davis, GPL v2) are the reference for the desk-plane and projector calibration and for depth filtering. **We do not copy their code**: copied GPL code would force the whole of IX TouchDesk under the GPL. The methods are re-implemented independently in C#. Details: [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md).
- `Microsoft.Kinect.dll` belongs to the Kinect for Windows SDK 1.8 (Microsoft) and is not part of this repository.
- License for IX TouchDesk itself: **not chosen yet**. Until then, all rights reserved, © IX AI Software.
