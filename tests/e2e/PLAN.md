# ExLlamaSharp E2E Feature Matrix Plan

**Release:** 1.2.0 (stable)  
**Last aligned with:** `E2eFeatureMatrixTests.cs`

## Goal

Exercise every shipped surface (ops, OpenAI `/v1`, admin `/api/v1`, Blazor pages, live logs, auth negatives, advanced features) against the **mock engine**, collect pass/fail + polish findings.

## Environment

- Mock engine (`ExLlamaSharp:ForceMockEngine=true`)
- Isolated data root via `EXLLAMASHARP_DATA_ROOT` (temp dir per run)
- Seed key: `sk-exllamasharp-dev`

## Phases

| Phase | Scope | Pass criteria |
|-------|--------|----------------|
| **A** Ops | `/health`, `/ready`, `/metrics` | 200 (or documented 503 on `/ready`), Prometheus body contains `exllamasharp_` |
| **B** OpenAI | chat (non-stream + SSE), completions, models, embeddings, tokenize, detokenize, metrics, 501 catch-all | 200/501 as expected; 401 without key |
| **C** Admin | settings, library, load/unload mock, jobs, keys CRUD + revoke, users CRUD, moderation, backup, about, logs SSE, pull 202 | 200/201/202; admin scope enforced |
| **D** Auth | missing key, invalid key, non-admin scope on `/api/v1` | 401/403 |
| **E** Advanced | `/ab`, `/tenants`, `/adapters`, `/conversations`, support bundle, tools on chat | 200 + real JSON (`data` lists); no `stub` text; tenant create; zip bundle; `conversation_id` in chat |
| **F** UI | GET each Blazor route (smoke) | 200 HTML |
| **G** Unit helpers | `PasswordHasher`, `ApiKeyHasher` | verify/hash consistency |

### Phase F routes

`/`, `/chat`, `/models`, `/jobs`, `/keys`, `/usage`, `/team`, `/adapters`, `/dashboard/metrics`, `/logs`, `/diagnostics`, `/admin/tenants`, `/settings`, `/setup`, `/api`, `/about`, `/login`

## In scope (1.2.0 product)

These are **real** in production; E2E validates HTTP/UI contracts on the mock engine:

- A/B tests (CRUD + vote; routing on `/v1`)
- Multi-tenant CRUD + quotas
- LoRA adapter registry + activate
- Chat `tools`, `conversation_id`, vision (`image_url`) on the worker path
- Embeddings (ONNX or deterministic hash fallback)
- VRAM fit badges on Models (unit-tested separately in `VramFitServiceTests`)

## Out of scope (E2E / CI)

| Item | Notes |
|------|--------|
| Real HF pull completion | E2E only asserts `POST /models/pull` → **202** |
| Real CUDA / EXL3 inference | Use mock engine; GPU tests are manual or separate harness |
| Real LoRA load on GPU | Adapter API contract only in E2E |
| OpenAI images / audio / assistants | **501** by design |
| Signed MSIX | Installer is Inno Setup `.exe` |
| GGUF / Linux / AMD | Product out of scope |

## Execution

Automated: `tests/ExLlamaSharp.Server.Tests/E2eFeatureMatrixTests.cs`

```powershell
dotnet test --filter FullyQualifiedName~E2eFeatureMatrix -c Release
```

Full solution (includes unit + integration):

```powershell
dotnet test ExLlamaSharp.slnx -c Release
```

Manual UX pass before release: [docs/ux-testing-checklist.md](../../docs/ux-testing-checklist.md)
