# Visual Studio 2025 + CUDA 12.8 — Incompatibility

## Problem

CUDA 12.8 **does not support Visual Studio 2025**. Only versions 2017–2022 are officially supported.

### Typical error

```
C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v12.8\include\crt/host_config.h(170): 
fatal error C1189: #error:  -- unsupported Microsoft Visual Studio version! 
Only the versions between 2017 and 2022 (inclusive) are supported!
```

This error occurs when the ExLlamaV3 Python package tries to compile its CUDA extensions at runtime (JIT compilation).

## Impact on ExLlamaSharp

✅ **Server works normally** — ExLlamaSharp Server uses a pre-compiled native C++ backend and does not depend on ExLlamaV3 Python.

⚠️ **ExLlamaV3 Python won't compile** — The `exllamav3` PyPI package fails to compile its CUDA extensions.

## Solutions

### Option 1: Use native C++ backend ✅ (Implemented)

The installer is now fault-tolerant to ExLlamaV3 failures:

```powershell
Install.ps1
# PyTorch: ✅ Installed
# ExLlamaV3: ⚠️ Warning if failed (not critical)
# Server: ✅ Works with native backend
```

**Advantages:**
- No changes required
- Server works normally
- Native backend is faster

### Option 2: Install VS 2022 Build Tools

If you need ExLlamaV3 Python for any reason:

```powershell
# Download VS 2022 Build Tools
winget install Microsoft.VisualStudio.2022.BuildTools

# Or install VS 2022 Community
winget install Microsoft.VisualStudio.2022.Community
```

**Note**: CUDA 12.8 may still not recognise VS 2022 as "supported" depending on the exact build.

### Option 3: Use the `-allow-unsupported-compiler` flag

To force compilation with VS 2025 (not recommended):

```python
import os
os.environ['TORCH_CUDA_ARCH_LIST'] = '8.9'  # your GPU arch
os.environ['NVCC_FLAGS'] = '-allow-unsupported-compiler'

# Then import exllamav3
from exllamav3 import Model
```

**Warnings:**
- May cause runtime failures
- Undefined behaviour
- Use at your own risk

## Installer configuration

The updated `Install.ps1`:

```powershell
# PyTorch (required) - always installed
& pip install torch torchvision torchaudio --index-url https://download.pytorch.org/whl/cu128

# ExLlamaV3 (optional) - does not fail if there is an error
& pip install exllamav3 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Warning "ExLlamaV3 not installed (server uses native C++ backend)"
}
```

## Verification

To verify the native backend is working:

```powershell
# Start service
Start-Service ExLlamaSharp

# Check health
Invoke-WebRequest http://localhost:14563/health

# Check logs
Get-Content "C:\Program Files\ExLlamaSharp\logs\*.log" -Tail 50
```

You should see something like:
```
Using inference engine ExLlamaV3WorkerEngine (kind=Worker)
Native DLL loaded: exllamasharp_native.dll
```

## Conclusion

✅ **ExLlamaSharp works perfectly with VS 2025**  
⚠️ **ExLlamaV3 Python package won't compile** (but it is not required)  
🚀 **Native C++ backend is faster and more reliable**

The VS 2025 issue is irrelevant for ExLlamaSharp because we use our own pre-compiled native backend.
