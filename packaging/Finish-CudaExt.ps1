#Requires -RunAsAdministrator
#Requires -Version 5.1
$ErrorActionPreference = "Continue"
$py = "C:\Program Files\ExLlamaSharp\venv\Scripts\python.exe"
$whl = Get-ChildItem "C:\Program Files\ExLlamaSharp\offline-wheels" -Filter "exllamav3-*.whl" |
    Where-Object { $_.Name -notmatch "py3-none" } | Select-Object -First 1
if (-not $whl) { throw "bundled CUDA wheel missing" }
if (-not (Test-Path $py)) { throw "venv python missing" }

Write-Host "Granting Administrators/SYSTEM write on venv"
icacls "C:\Program Files\ExLlamaSharp\venv" /grant "Administrators:(OI)(CI)F" /T /C | Out-Null
icacls "C:\Program Files\ExLlamaSharp\venv" /grant "SYSTEM:(OI)(CI)F" /T /C | Out-Null

Write-Host "Installing $($whl.Name)"
& $py -m pip uninstall -y exllamav3
& $py -m pip install --force-reinstall --no-deps $whl.FullName
if ($LASTEXITCODE -ne 0) { throw "pip install wheel failed: $LASTEXITCODE" }

$env:Path = "$(Split-Path $py);$env:Path"
& $py -c "import importlib.util,sys; s=importlib.util.find_spec('exllamav3_ext'); print(s.origin if s else 'NONE'); sys.exit(0 if s and s.origin and s.origin.endswith('.pyd') else 1)"
if ($LASTEXITCODE -ne 0) { throw "exllamav3_ext.pyd still missing" }

Write-Host "CUDA extension OK. Running installer to register service..."
$install = "C:\Users\vitor\source\repos\ExLlamaSharp\packaging\Install-ExLlamaSharp.ps1"
& powershell -NoProfile -ExecutionPolicy Bypass -File $install -Unattended
