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

> **Project status (12/2026):** the `main` branch contains **V4.0**, the latest version confirmed to work, along with documentation and a work plan. V4.0 has one known critical bug: **it freezes after about 5 minutes**. The cause has been diagnosed, see [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md). Fixing it is the first item on the [roadmap](docs/04_ROADMAPA.md).

> 📝 The detailed documentation in `docs/` is in Polish; this README is the English overview. All diagrams are in English.

---

## Contents

1. [How it works](#how-it-works)
2. [Hardware and software](#hardware-and-software)
3. [Installation and running](#installation-and-running)
4. [First run, step by step](#first-run-step-by-step)
5. [Controls](#controls)
6. [Repository layout](#repository-layout)
7. [Known issues](#known-issues)
8. [Roadmap](#roadmap)
9. [Detailed documentation](#detailed-documentation)
10. [Credits and licensing](#credits-and-licensing)

---

## How it works

![Workstation diagram](docs/img/01_setup_side_view.svg)

1. The **Kinect v1** delivers two streams at 30 frames per second: a 640×480 RGB color image and a 320×240 depth map (the distance from the camera to each point, in mm).
2. On startup the program **scans the empty desk** for 90 frames and remembers how far away the desk is at every pixel.
3. In every following frame it looks for pixels that are **18–220 mm closer to the camera than the desk**. This gives a mask of things above the desk. Neighboring pixels are grouped into "blobs", and the two largest are treated as hands.
4. A hand 28–210 mm above the desk is active:
   - **one hand** = orbit the 3D view (the program holds a mouse button and moves the cursor),
   - **two hands** = zoom (moving the hands apart or together generates mouse-wheel steps).
5. The **Projector Surface** window marks the area projected onto the desk. A 4-point calibration links depth pixels to the projector image.

Details, with references to the code: [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) (Polish).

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
START_IX_TOUCHDESK.bat
```

The `setup_and_run.bat` script:
1. copies `Microsoft.Kinect.dll` from the Kinect SDK 1.8 installation into `lib\` if it is not there yet (the DLL is not stored in the repository),
2. deletes `bin\` and `obj\` and builds the project: `dotnet build IXTouchDesk.csproj -c Release -p:Platform=x64`,
3. starts `bin\x64\Release\net48\IXTouchDesk.exe`.

In VS Code, just press `Ctrl+Shift+B` (task *Build + Run IX TouchDesk*).

## First run, step by step

1. Clear the desk and keep your hands away: right after the Kinect starts, the program **scans the desk automatically** (about 3 s). Progress is shown under *LIVE DIAGNOSTICS → TABLE MAP*. To repeat the scan, press **01 CALIBRATE TABLE**.
2. **02 SHOW SURFACE**: opens the Projector Surface window on the second screen (the projector). Stretch it to cover the working area on the desk.
3. **LOCK SURFACE**: locks that window's size and position.
4. **03 PROJECTOR CAL 4PT**: hold your hand **above** the glowing point for about 0.6 s, without touching the desk. Order: bottom right → top right → top left → bottom left.
5. Optional: **03 TOUCH AREA** / **+ EXCLUSION**. Left-click polygon vertices on the depth preview, right-click to close the polygon. Exclusions are useful for objects that always sit on the desk.
6. Choose an application profile (WINDOWS / TINKERCAD / FUSION 360 / ORCASLICER / BAMBU STUDIO).
7. Tick **ENABLE WINDOWS INPUT**: from now on, gestures control the mouse.

> Changing **ORIENTATION / MIRROR** after the desk scan requires running **01 CALIBRATE TABLE** again (known bug, see below).

## Controls

![Controls](docs/img/05_controls.svg)

| Gesture | Action | How it is implemented |
|---|---|---|
| 1 hand above the desk, moving | rotate the view (orbit) | right or middle mouse button held (depending on profile) + cursor moved by hand motion × 2.35 |
| 2 hands moving apart | zoom in | mouse wheel +120 per 8 px change in hand distance |
| 2 hands moving together | zoom out | mouse wheel −120 |
| hands removed | gesture ends | mouse buttons released |

## Repository layout

```
IX_touch-desk/
├── src/
│   ├── Program.cs              entry point: splash → main window
│   ├── MainForm.cs             the whole core: Kinect, depth, hands, gestures, calibration, UI
│   ├── ProjectorSurfaceForm.cs window projected onto the desk + calibration animation
│   ├── SplashForm.cs           animated IX splash screen
│   └── AboutForm.cs            "About" window
├── calibration/                A4 boards with ArUco markers (prototype, not integrated yet)
├── docs/                       documentation, analysis, plan, illustrations (Polish)
│   ├── media/                  photos and demo videos
│   └── historia/               earlier READMEs and the project handoff note
├── lib/                        Microsoft.Kinect.dll goes here (copied by the script)
├── IXTouchDesk.csproj          SDK-style project, net48, x64, WinForms
├── setup_and_run.bat           build + run
└── START_IX_TOUCHDESK.bat      shortcut to the above
```

Archive branches (earlier experiments, **not** releases):

| Branch | Contents |
|---|---|
| `archiwum/v4.2-test` | V4.0 + **GESTURES / HEIGHT METER** window (`GestureForm.cs`): hand height, live graph, PUSH/PULL/SWIPE detection (display only) |
| `archiwum/v4.5-preview` | V4.0 + "latest frame" preview buffer + **VECTOR TRACE PRO** window (`VectorTraceForm.cs`): convex hull outline, SVG export |

Both branches start independently from V4.0. **V4.5 does not include the V4.2 changes.**

## Known issues

![Threading problem in V4.0](docs/img/02_v4_0_threading_problem.svg)

- **Freezes after about 5 minutes.** Kinect SDK 1.8 runs the handler for every frame on the window's UI thread (confirmed by decompiling `Microsoft.Kinect.dll`). All heavy processing therefore shares a thread with the interface, and frame callbacks queue up faster than they are processed.
- Switching from 1 to 2 hands does not release the mouse button held for orbiting.
- The SELECT / ROTATE / PAN / ZOOM buttons and the "Min hand height" field have no effect on the controls.
- The projector calibration is not used by the controls, and a successful calibration clears the TOUCH AREA.
- Changing the orientation after the desk scan breaks the desk map.
- Objects lying on the desk can be mistaken for a hand.
- Hand height is a depth difference along the camera's Z axis, not the perpendicular distance from the desk plane. It is exact only if the Kinect looks straight down; with any tilt the error grows towards the edges of the image.
- The UI uses fixed coordinates and does not handle DPI scaling.

Full list with line numbers: [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) (Polish).

## Roadmap

![Target architecture](docs/img/03_target_pipeline.svg)

1. **Stability:** a separate processing thread, latest frame only, Kinect reconnect, telemetry, a test of at least 30 minutes.
2. Logic fixes for V4.0.
3. **3D calibration** of the desk and projector (method from SARndbox / Magic Sand).
4. Switchable control modes (3D Orbit, Air Mouse, Touch Surface, Gesture Commands, Custom).
5. A new, responsive IX interface with RGB / Depth / Hand Mask / Height Map panels.
6. Calibration with A4 boards (ArUco) and error validation in mm.
7. **Vector Trace PRO:** outline, dimensions, height, SVG/DXF export, outline projected back onto the desk.

Details and completion criteria: [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) (Polish).

## Detailed documentation

All files below are in Polish.

| File | Contents |
|---|---|
| [docs/01_JAK_TO_DZIALA.md](docs/01_JAK_TO_DZIALA.md) | how V4.0 works, step by step, with references to the code |
| [docs/02_ANALIZA_V4_0.md](docs/02_ANALIZA_V4_0.md) | bug analysis of V4.0, assessment of V4.2 and V4.5 |
| [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md) | which techniques we take from the AR sandbox and how |
| [docs/04_ROADMAPA.md](docs/04_ROADMAPA.md) | work plan with completion criteria |
| [docs/05_HISTORIA_WERSJI.md](docs/05_HISTORIA_WERSJI.md) | V3.2 → V4.0 → V4.2 → V4.5 |
| [docs/GALERIA.md](docs/GALERIA.md) | workstation photos, app screenshots, videos |
| [docs/PRZENIESIENIE_CZATU.md](docs/PRZENIESIENIE_CZATU.md) | project handoff note for a new chat: verified facts, decisions, next step |
| [calibration/README.md](calibration/README.md) | A4 calibration boards |

## Credits and licensing

- **Magic Sand** (Thomas Wolf et al., GPL v2) and **SARndbox / Augmented Reality Sandbox** (Oliver Kreylos, UC Davis, GPL v2) are the reference for the desk-plane and projector calibration and for depth filtering. **We do not copy their code**: copied GPL code would force the whole of IX TouchDesk under the GPL. The methods are re-implemented independently in C#. Details: [docs/03_MAGIC_SAND_CO_PRZENOSIMY.md](docs/03_MAGIC_SAND_CO_PRZENOSIMY.md).
- `Microsoft.Kinect.dll` belongs to the Kinect for Windows SDK 1.8 (Microsoft) and is not part of this repository.
- License for IX TouchDesk itself: **not chosen yet**. Until then, all rights reserved, © IX AI Software.
