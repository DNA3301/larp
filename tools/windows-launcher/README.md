# Larp Launcher for Windows

This companion app sets resolution, frame rate, display mode, upscaling, frame generation, console profile and texture streaming budget before starting Larp. It uses a runtime you select and keeps its launcher settings under `%LOCALAPPDATA%\CnfLarpLauncher`.

## Build and launch

1. Open a PowerShell terminal in this directory on 64-bit Windows with .NET Framework installed.
2. Run `.\Build.ps1` and open the `LarpLauncher.exe` at the printed path. Use `-OutputPath` to select another destination.
3. Browse to `bin\larp.exe` in an extracted CNF runtime and to the game executable. Choose your settings and select **Launch Larp**.

## Compare the NVIDIA colour LUT workaround

Select a runtime built with [PR #1234](https://github.com/gamingwithhomie/larp/pull/1234) or a revision that includes it. On a supported NVIDIA GPU, run once with **Recreate NVIDIA colour LUT (test)** unchecked, then restart with it checked. Use the same build, populated pipeline cache, save, graphics settings and camera position. For the reported test, the settings were Xbox Series S, 2560 × 1440 windowed, 30 FPS, DLSS Quality and Frame Generation off.

**Logs** opens the selected runtime's log folder. Each session log records `LARP_NVIDIA_LUT_FRESH_PSO=0` or `=1`. The supported runtime writes `NVIDIA colour LUT PSO created without a cached blob` when fresh creation succeeds. Evaluate the screen separately using the same colour gradient in both runs.
