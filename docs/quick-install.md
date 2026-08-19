# ExLlamaSharp — Quick Install Guide

**For end users**

---

## Quick installation

### 1. Download
Download `ExLlamaSharp-Setup-win-x64.zip` (or from your IT internal share).

### 2. Install
1. Extract the ZIP
2. Right-click **Install.ps1** → Run with PowerShell (Admin)  
   or **Install.bat** → Run as administrator
3. Wait for PyTorch download (~2–3 GB, 5–10 min)
4. Open **http://localhost:14563**

### 3. Verify
- System tray icon appears
- Default login: `admin` / `changeme` (**change it on first use**)

---

## All good?

```powershell
Get-Service -Name "ExLlamaSharp"
Invoke-WebRequest http://localhost:14563/health
```

---

## Issues?

### Service won't start
1. Is port 14563 free?
2. Logs: `C:\ProgramData\ExLlamaSharp\logs\`
3. Run `Cleanup-BrokenInstall.ps1` as Admin, then reinstall

### PyTorch / GPU
```powershell
cd "C:\Program Files\ExLlamaSharp"
.\Setup-Exl3Python.bat
```

### Uninstall
Run `Uninstall.bat` as Administrator.

More details: [INSTALL.md](INSTALL.md)
