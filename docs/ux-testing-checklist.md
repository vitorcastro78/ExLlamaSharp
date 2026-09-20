# UX Testing Checklist (Small Business)

**Release target:** 1.2.0  
Run with a non-technical admin before each stable release.

## 5-minute install
- [ ] Run Check-Requirements.ps1
- [ ] Install service / start `dotnet run --project src/ExLlamaSharp.Server`
- [ ] Open http://127.0.0.1:14563
- [ ] Complete `/setup` wizard (admin, models path, network, optional download)
- [ ] Dashboard shows healthy status

## Models
- [ ] Library cards show **Fits / Tight / Too large** VRAM badge
- [ ] Download / import flow shows progress (real EXL3 convert / HF pull)
- [ ] Activate model without editing config files
- [ ] EXL3 repos on bitrate branches (e.g. `4.0bpw`) download weights, not README-only

## Team & keys
- [ ] Invite team member from `/team`
- [ ] Create API key from `/keys` with scopes and limits
- [ ] Copy key once and use in `/api` curl example

## Chat & diagnostics
- [ ] `/chat` streams a reply (mock engine OK for CI)
- [ ] Retry button appears on 429/503
- [ ] `/diagnostics` Run Health Check + Test Inference
- [ ] Export support bundle works

## Advanced (sidebar toggle)
- [ ] `/adapters` — register PEFT folder, set Active, generate uses adapter
- [ ] `/dashboard/metrics` — A/B tab: create test, `/v1` routes to model A or B
- [ ] `/admin/tenants` — create tenant; multi-tenancy toggle in Settings
- [ ] `/logs` — live tail + filter

## Progressive disclosure
- [ ] Simple dashboard by default
- [ ] Advanced metrics toggle
- [ ] Onboarding tour can be skipped and restarted

## Automated regression (developers)

```powershell
dotnet test --filter FullyQualifiedName~E2eFeatureMatrix -c Release
```

See [tests/e2e/PLAN.md](../tests/e2e/PLAN.md) for the full feature matrix.

## Pass criteria
Admin completes first successful OpenAI request in under 5 minutes without editing JSON/env files.
