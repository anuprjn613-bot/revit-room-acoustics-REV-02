# Room Acoustics for Revit

A Revit add-in that reads Rooms and their bounding surfaces from the model and runs screening-level
room acoustics calculations: reverberation time (Sabine and Eyring), comparison with target RT by
room type, required extra absorption, critical distance and a simplified STI. Results go into room
shared parameters and CSV exports.

> **Disclaimer.** Results are screening-level, diffuse-field estimates. Absorption coefficients and room-type targets are indicative defaults, not project criteria or manufacturer data. Always check them against the project brief and the governing standard. The author accepts no liability for decisions made from these results (see LICENSE).

## Status: read this first

| Part | State |
|---|---|
| `RoomAcoustics.Core` (calculations, libraries, CSV, STI) | Compiled and unit-tested: 45 checks pass (`bash build-and-test.sh`). Tested with the Mono C# compiler 6.8 in a Linux container. |
| `RoomAcoustics.Revit` (ribbon, WPF window, geometry extraction, parameter writing) | **Written but NOT compiled and NOT run in Revit.** It was authored against the Revit 2024 API without the Revit assemblies available. Expect a few compile errors or API surprises on the first build. |

The riskiest parts to check first in Revit:
1. `RoomExtractor`: whether door and window sub-faces overlap with the wall sub-faces that contain them (double counting), and whether `Face.MaterialElementId` returns the room-side layer material. The details pane shows an "attributed area" note if the surfaces cover less than 90 percent of the room envelope. Compare envelope area with the room's own area on a known room.
2. `ParameterWriter`: shared parameter creation and binding (Revit 2024 `ForgeTypeId` API).
3. WPF `DataGrid` combo boxes in `MainWindow` (written in code, no XAML).

## Features (v0.1)

- Scope: selected rooms, rooms in the active view, or all placed rooms.
- Per room: volume and surface areas by bounding element, with the finish material read from the
  bounding face or the room-side layer of the wall, floor, ceiling or roof type.
- Absorption library: 43 generic materials (the 20 add-in defaults plus the 23 from the RT_2928 / General RT Excel sheet), octave bands 125 Hz to 4 kHz, in `%APPDATA%\RoomAcoustics\materials.csv`
  (button "Edit materials"). Revit material names are matched by keyword; unmatched names fall back to
  a default by element category and are flagged. The "Material mapping" tab lets you override any name and
  the choice is remembered in `material_map.csv`.
- RT60 by Sabine and Eyring with optional air absorption (20 C, 50 percent RH, ISO 9613-1). Mid-frequency RT is the mean of 500 Hz and 1 kHz.
- Targets by room type in `criteria.csv` (button "Edit targets"). Room type is guessed from the room name,
  can be changed in the grid, and is stored in the `AC_RoomType` parameter. **The shipped targets are indicative
  defaults only. Replace them with the project brief, brand standard or the applicable code.**
- Status (Pass, Too live, Too dead), and the extra mid-frequency absorption (m2 Sabins) needed to reach the upper limit.
- Optional furnishings allowance as a percentage of floor area.
- Simplified STI (IEC 60268-16 octave-band method, male speech weighting, no masking) from RT, distance and
  an optional SNR, plus critical distance. Screening only, not a substitute for measured STIPA.
- Extra surfaces tab: type panels, glass, baffles, furniture or people that are not in the Revit model, per room, with zone (Floor/Wall/Ceiling/Object), material drop-down and area, as in the Excel RT sheet surface table. "Replaces model surface" takes the area out of the Revit surface of the same zone. Saved in `manual_surfaces.csv` so a re-analyse keeps them; included in the results, detail pane and breakdown CSV.
- Absorption change column: how many m2 of mid-band absorption to add (+) or remove (-) to reach the nearest target limit, using the selected formula, like the Excel sheet.
- Export: summary CSV (one row per room, RT per band) and breakdown CSV (area and absorption by material per room), UTF-8 with BOM for Excel.
- Write-back: shared parameters on Rooms, fixed GUIDs, group "Room Acoustics":
  `AC_RoomType`, `AC_RT60_Mid_s`, `AC_RT60_Sabine_Mid_s`, `AC_RT60_Eyring_Mid_s`, `AC_RT60_Target`,
  `AC_RT60_Status`, `AC_STI`, `AC_Extra_Absorption_m2`. Add them to a room schedule.

## Limits you should know about

- Diffuse-field theory. Not valid for flat, long, or coupled rooms, strongly uneven absorption, or small rooms (below about 20 m3) at low frequency. The tool warns for small rooms and for mean alpha above 0.5.
- Absorption coefficients are generic published-range values. Replace with tested data for the real products.
- No image-source or ray-tracing mode yet (see roadmap).
- Metric output only. Revit internal feet are converted in the extractor.

## Build and install

Requirements: Windows, Revit 2024 (or later), .NET SDK 8 (Visual Studio 2022 also works).

```
dotnet build src/RoomAcoustics.Revit -c Release -p:RevitVersion=2024
```

- Revit 2024 builds as net48. Revit 2025 and later build as net8.0-windows (`-p:RevitVersion=2025`). The code uses `ElementId.Value` and `GroupTypeId`, so 2024 is the minimum. Revit 2026 may need small API fixes.
- If Revit is not in `C:\Program Files\Autodesk\Revit <year>`, add `-p:RevitApiDir="D:\path\to\Revit"`.
- The build copies the DLLs to `%APPDATA%\Autodesk\Revit\Addins\<year>\RoomAcoustics\` and writes the `.addin` file next to it. Disable with `-p:DeployAddin=false`.
- Restart Revit. An "Acoustics" tab appears with a "Room Acoustics" button.

Run the core tests (any OS):

```
bash build-and-test.sh        # uses dotnet if present, otherwise Mono mcs
```

## Layout

```
src/RoomAcoustics.Core/      calculation library, netstandard2.0, no Revit dependency
src/RoomAcoustics.Revit/     add-in: App, AnalyseCommand, RoomExtractor, ParameterWriter, MainWindow
tests/RoomAcoustics.Core.Tests/   dependency-free test runner
```

## Roadmap

1. Compile and shake down the Revit layer in a real model (first priority).
2. Per-room override of the surface material list, and a treatment tool that adds absorber area and shows the new RT live.
3. Image-source / ray-tracing mode for a single room (RT per band, C50, G, echogram) using the extracted room solid.
4. Sound insulation between adjacent rooms (Rw, DnT,w from wall types), reusing the Acoustic Markup Studio Rw conventions.
5. Background noise and speech level inputs for STI, and a Word/PDF report generator.

## Ray analysis (new)

The **Ray analysis** tab in the add-in window simulates how sound travels in one room, using the room's real
geometry and the acoustic material assigned to each surface.

1. Pick a room and click **Load**. Surfaces are grouped by element type and material; the table at the bottom left
   lets you change any acoustic material (then **Run analysis** again).
2. Place the **source** (click the plan with "Source" selected, or type X, Y, Z in metres from the room's lower-left corner)
   and **listening positions** (click with "Receiver" selected).
3. **Run analysis**. Per listening position you get EDT, T20, T30, bass ratio, C50, C80, D50, centre time, DRR,
   octave-band, overall and A-weighted SPL, sound strength G, STI and first-reflection timing; a row click shows octave bands.
4. Choose a **heat map** (C50, C80, D50, STI, SPL, G, T30, EDT) for a coloured floor plan, and **Show reflections** to watch rays bounce.

Engine: `RayScene.cs`, `RayEngine.cs`, `RayMetrics.cs` in `RoomAcoustics.Core` (pure C#, no Revit). Stochastic ray tracing
with energy detection spheres, per-band absorption, scattering, air absorption; direct sound and first-order reflections are
analytic. Tested (see `tests/`) against Eyring/Sabine and diffuse-field theory in a shoebox, free-field inverse square law,
and image-source geometry. `preview/ray-analysis.html` is a browser demo of the same idea.

Non-rectangular rooms, mixed finishes, furniture and people: the room is read as a triangle mesh, so L-shapes, angled walls and
sloping ceilings work (tested on an L-shaped room). Every distinct finish keeps its own absorption. Lines from the **Extra surfaces** tab
(panels, glass, furniture) and **people** (seated/standing, saved from the Ray analysis tab as lines using the `person_seated` /
`person_standing` materials, where the area column is the number of people) are added as absorption spread evenly through the room,
and the same lines feed the Rooms RT table. Furniture and people do not block or scatter rays.

Limits: geometric acoustics only (no diffraction, room modes or interference, so 125/250 Hz are indicative); results are
statistical (more rays = smoother); omnidirectional source only; doors, windows and furniture take the material of the model
face they belong to; the 8 kHz band for STI is extrapolated from 4 kHz. The Revit part has not been run in real Revit.
