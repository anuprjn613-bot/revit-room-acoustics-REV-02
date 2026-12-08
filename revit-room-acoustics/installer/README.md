# Building the installer (.exe)

The installer is built automatically on GitHub (free), because it needs Windows and the Revit API.
It installs per user (no admin rights) into %APPDATA%\Autodesk\Revit\Addins\<year>\ for Revit 2024/2025/2026.

1. Put this folder on GitHub (new private repository, upload everything incl. the .github folder).
2. GitHub > Actions > "Build installer" > Run workflow.
3. When it turns green (about 5 minutes), open the run and download "RoomAcoustics-Revit-Setup" (a zip with the .exe).
4. Run the .exe on a PC with Revit, restart Revit, look for the Acoustics tab.

If the run is red, the Revit layer has never been compiled: open the failed step, copy the error text and send it back; the fixes are expected to be small.
Untested: the Revit 2026 build, and the add-in itself inside Revit. The .exe is unsigned, so Windows SmartScreen may warn ("More info" > "Run anyway").
