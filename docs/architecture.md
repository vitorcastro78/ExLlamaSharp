# ExLlamaSharp Architecture

## Stack overview

```
┌─────────────────────────────────────────┐
│  Browser PWA (any PC on LAN / localhost)│
│  Blazor Server UI + SignalR dashboard   │
└─────────────────────────────────────────┘
              │  HTTP (Kestrel)
┌─────────────────────────────────────────┐
│  Windows Service — ExLlamaSharp.Server  │
│  .NET 10 (Server GC, tiered compilation)│
│  ├─ OpenAI /v1/*                        │
│  ├─ Admin /api/v1/* + /health|/ready    │
│  ├─ EF Core + SQLite (ProgramData)      │
│  ├─ Auth (API keys), rate limit, audit  │
│  └─ EngineHostService → worker / mock   │
└─────────────────────────────────────────┘
              │  JSON-RPC (jsonl-v2)
┌─────────────────────────────────────────┐
│  ExLlamaV3WorkerEngine (Python)         │
│  tools/exl3_worker/worker.py            │
│  └─ ExLlamaV3 CUDA kernels (.pyd)       │
└─────────────────────────────────────────┘
              │  optional P/Invoke
┌─────────────────────────────────────────┐
│  native/exllamasharp (C++ / optional CUDA)│
│  ├─ Scheduler (continuous batching)     │
│  ├─ PageTable (KV pages / prefix cache) │
│  └─ EXL3 directory validation           │
└─────────────────────────────────────────┘
```

**Production inference** uses the Python ExLlamaV3 worker for real EXL3 models. The native DLL provides scheduler/page-table plumbing and optional CUDA builds; generation for shipped models goes through the worker.

Optional: local `third_party/exllamav3` tree for native kernel builds (not in this git repo — see `third_party/README.md`).

## .NET 10 host

| Piece | Role |
|-------|------|
| `ExLlamaSharp.Server` | Kestrel host, Windows Service, Blazor, endpoints |
| `ExLlamaSharp` | Engine facade, tokenizer, chat templates, native bindings |
| `ExLlamaSharp.Cli` | CLI utilities |
| SQLite under `%ProgramData%\ExLlamaSharp` | Durable config, keys, jobs, audit, tenants, A/B tests |
| Mock engine | `ForceMockEngine` / `mock://…` for CI and UI smoke tests |

Performance knobs: Server GC, sustained low-latency mode at startup, in-memory key cache, async audit writer, bounded Kestrel concurrency.

## Inference backends

| Backend | When | Notes |
|---------|------|-------|
| **ExLlamaV3 worker** | EXL3 folder + Python venv | Real CUDA path; multiplexed `jsonl-v2` RPC; streaming SSE |
| **Native `exllamasharp.dll`** | Optional CUDA/stub build | Scheduler ABI; validates EXL3 dirs |
| **Mock engine** | CI, missing worker, `mock://` | Deterministic tokens |

Python resolution: `EXLLAMASHARP_PYTHON` → `exl3-runtime.json` → app `venv` → repo `.venv-exl3`.

## Native layer

| Mode | CMake | Behavior |
|------|-------|----------|
| Stub | `-DEXL_STUB=ON` | No CUDA/LibTorch; deterministic fake generate; real scheduler ABI |
| CUDA | `-DEXL_STUB=OFF` + LibTorch + toolkit | EXL3 GEMM / multi-GPU toward native path |

Build helpers: `packaging/build-native-stub.ps1`, `packaging/build-native-cuda.ps1`. Details: `native/exllamasharp/README.md`.

C ABI (`exllamasharp.h`) is the stability boundary — .NET uses source-generated `LibraryImport` (`NativeMethods`).

## Request path (chat)

1. Client → `POST /v1/chat/completions` with Bearer key.
2. Middleware: auth + rate limit; optional moderation; tenant scope when enabled.
3. Optional A/B router picks model A or B when the request `model` matches a test.
4. Chat template formats messages → token ids (worker prefers `apply_chat_template`).
5. `EngineHostService` submits to ExLlamaV3 worker (or mock).
6. Worker streams tokens back as SSE chunks when `stream: true`.
7. Audit / webhooks / metrics updated asynchronously.

## Multi-GPU & advanced

| Component | Role |
|-----------|------|
| `MultiGpuPlanner` | TP / PP / MP from `CudaVisibleDevices` + `ParallelismMode` |
| ExLlamaV3 worker | Tensor parallel when multiple devices listed |
| `SpeculativeDecodingOptions` | Draft model + `DraftK` on worker |
| `LoraAdapterService` | DB-backed adapter registry; worker loads PEFT on generate |
| `AbTestService` | CRUD + vote; routes `/v1` to variant models |
| `TenantService` | Quotas and isolation for keys/users/models |
| `PythonModelTools` | HF pull, EXL3 quantize via external Python |

## Testing

| Layer | Location |
|-------|----------|
| E2E feature matrix (mock engine) | `tests/ExLlamaSharp.Server.Tests/E2eFeatureMatrixTests.cs` — see [tests/e2e/PLAN.md](../tests/e2e/PLAN.md) |
| Unit tests | `tests/ExLlamaSharp.Tests/`, `tests/ExLlamaSharp.Server.Tests/` |
| Manual UX | [ux-testing-checklist.md](ux-testing-checklist.md) |

## Solution layout

```
src/ExLlamaSharp/           # library
src/ExLlamaSharp.Server/    # service + UI
src/ExLlamaSharp.Cli/
tools/exl3_worker/          # Python EXL3 worker
native/exllamasharp/
tests/ExLlamaSharp.Tests/
tests/ExLlamaSharp.Server.Tests/
tests/e2e/                  # PLAN.md
packaging/                  # installer, service scripts
docs/
```

## Related

- [admin-guide.md](admin-guide.md)
- [api-reference.md](api-reference.md)
- [comparison.md](comparison.md)
