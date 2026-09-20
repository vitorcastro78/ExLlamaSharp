# ExLlamaSharp — Deployment Guide

**Product release:** 1.2.0  
**Audience:** IT Administrators, DevOps

---

## Prerequisites

### Hardware
- x64 CPU, 8 GB RAM (16 GB+ recommended)
- NVIDIA GPU 6 GB+ VRAM for inference
- 50 GB+ disk (app + models)

### Software
- Windows 10 20H1+ or Windows 11
- Python 3.10+ on PATH
- NVIDIA driver with CUDA 12.8+
- TCP port 14563 available
- Local administrator for installation

### Dependencies (installer)
- Visual C++ Redistributable 2022 x64 (bundled in Setup)
- .NET runtime bundled (self-contained)
- PyTorch CUDA 12.8 in venv (downloaded ~2–3 GB during Install.ps1)
- ExLlamaV3 `.pyd` + deps + Python/VC (bundled in Setup)

---

## Distribution

| Package | File | Notes |
|---------|------|-------|
| **Recommended** | `ExLlamaSharp-Setup-win-x64.exe` | App + ExLlamaV3 `.pyd` + deps + Python/VC; PyTorch downloads on install |
| Slim | `Build-Installer.ps1 -SkipBundleWheels` | App only; GPU stack installed later |

Build:

```powershell
powershell -ExecutionPolicy Bypass -File packaging\Build-Installer.ps1
# slim: -SkipBundleWheels
```

---

## Installation

### Interactive

1. Extract the ZIP
2. Run `Install.ps1` or `Install.bat` as Administrator
3. Wait for PyTorch download
4. Open http://localhost:14563

### Unattended / Remote

```powershell
# On host (Admin)
powershell -NoProfile -ExecutionPolicy Bypass -File Install.ps1 -Unattended

# Remote example
$servers = @("GPU-01", "GPU-02")
$zip = "\\fileserver\Software\ExLlamaSharp\ExLlamaSharp-Setup-win-x64.zip"
foreach ($s in $servers) {
    Copy-Item $zip "\\$s\C$\Temp\exls.zip" -Force
    Invoke-Command -ComputerName $s -ScriptBlock {
        Expand-Archive C:\Temp\exls.zip C:\Temp\ExLlamaSharpSetup -Force
        Set-Location C:\Temp\ExLlamaSharpSetup
        powershell -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1 -Unattended
    }
}
```

### Options

```powershell
Install.ps1 -SkipPyTorch
Install.ps1 -InstallDir "D:\Apps\ExLlamaSharp"
Install.ps1 -Unattended
```

---

## Post-installation

| Item | Location |
|------|----------|
| App | `C:\Program Files\ExLlamaSharp\` |
| venv / PyTorch | `C:\Program Files\ExLlamaSharp\venv\` |
| Data / models / logs | `%ProgramData%\ExLlamaSharp\` |
| Service | `ExLlamaSharp` (Automatic) |
| UI | http://localhost:14563 |

```powershell
Get-Service ExLlamaSharp
Invoke-WebRequest http://localhost:14563/health
```

### GPU repair

```powershell
& "C:\Program Files\ExLlamaSharp\Setup-Exl3Python.bat"
```

---

## Uninstall

```powershell
# From the package or Program Files\ExLlamaSharp\scripts
.\Uninstall.bat
# or
powershell -File Uninstall.ps1 -RemoveData   # also removes %ProgramData%
```

---

## Troubleshooting

| Symptom | Action |
|---------|--------|
| Port 14563 in use | Stop old service/process; run `Cleanup-BrokenInstall.ps1` |
| PyTorch failed | Run `Setup-Exl3Python.bat` |
| exllamav3 Python won't compile (VS 2025) | See [vs2025-cuda-issue.md](vs2025-cuda-issue.md) — native backend works fine |
| Service won't start | Logs at `%ProgramData%\ExLlamaSharp\logs\` |

More: [INSTALL.md](INSTALL.md) · [packaging/README.md](../packaging/README.md) · [ux-testing-checklist.md](ux-testing-checklist.md)
