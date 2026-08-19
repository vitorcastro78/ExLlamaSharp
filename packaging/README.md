# Packaging — ExLlamaSharp

## Recommended installer (EXE)

```powershell
powershell -ExecutionPolicy Bypass -File packaging\Build-Installer.ps1
# Output: publish\ExLlamaSharp-Setup-win-x64.exe
# Includes ExLlamaV3 wheel with .pyd, deps, Python 3.12 and VC++. PyTorch downloads on install.
```

Double-click the EXE (UAC Admin). The GPU runtime is bundled in the Setup — no extra PyPI download.

## App-only build (no wheels)

```powershell
powershell -ExecutionPolicy Bypass -File packaging\Build-Installer.ps1 -SkipBundleWheels
```

## Scripts in this directory

| File | Purpose |
|------|---------|
| `Build-Installer.ps1` | Generates Setup.exe (GPU bundle by default) |
| `Install-ExLlamaSharp.ps1` | Standalone installer (copied as `Install.ps1`) |
| `Install.bat` | Admin launcher → `Install.ps1` |
| `Uninstall.ps1` / `Uninstall.bat` | Uninstallation |
| `Setup-Exl3Python.ps1` / `.bat` | venv repair (uses `offline-wheels` if present) |
| `Repair-Exl3Ext.ps1` | Reinstalls only the CUDA `.pyd` |
| `Download-OfflineWheels.ps1` | Downloads wheels + Python/VC for the bundle |
| `Download-DemoModel.ps1` | Downloads a demo EXL3 model |
| `Check-Requirements.ps1` | Pre-installation requirements check |
| `Cleanup-BrokenInstall.ps1` | Cleans up broken service/directories |
| `build-native-cuda.ps1` / `build-native-stub.ps1` | Builds the native DLL |

Documentation: [docs/INSTALL.md](../docs/INSTALL.md)
