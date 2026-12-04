# NEXORA — Phase 0: Platform Foundation

| Item | Value |
|---|---|
| Status | Implemented 2026-11-14 |
| Plan reference | `NEXORA_Implementation_Plan.md` §9, Phase 0 (WP 0.1–0.9) |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

Decisions applied: D6 Ocelot gateway, D7 Docker is the production deployment (local development runs on native services, see `Local_Development_Setup.md`), D8 Ant Design + Tailwind CSS + `@ant-design/icons`, D12 and `CLAUDE.md` §8: automated testing is not part of the current stage.

---

## 1. What was built

| WP | Deliverable | Location |
|---|---|---|
| 0.1 | Solution skeleton: .NET 10 (LTS), `Nexora.slnx`, central package versions, shared build settings (warnings as errors, author/copyright metadata), `.editorconfig`, local `dotnet-ef` tool | `Api/`, `.editorconfig` |
| 0.2 | Building blocks (see §2) | `Api/src/BuildingBlocks/` |
| 0.3 | Contracts: versioned integration events (`IIntegrationEvent`, `SampleItemCreatedV1`) and gRPC `.proto` contracts | `Api/src/Contracts/` |
| 0.4 | API Gateway (Ocelot): config-driven routes, JWT validation per route, per-IP rate limiting (ASP.NET Core rate limiter, `Gateway:RateLimiting`), CORS, correlation ID, security headers, health | `Api/src/Gateway/Nexora.Gateway/` |
| 0.5 | Container stack for the production path: PostgreSQL (one DB per service), RabbitMQ, Redis, OpenTelemetry Collector, Jaeger, services, frontend. Native local development scripts (added 2026-11-17) | `deploy/`, `tools/local-dev/` |
| 0.6 | Sample service, the template for every future service (see §3) | `Api/src/Services/Sample/` |
| 0.7 | CI pipeline: backend build, frontend lint and build, dependency audits, container images | `.github/workflows/ci.yml` |
| 0.8 | Frontend shell: React 19 + TypeScript + Vite + Ant Design 6 + Tailwind 4, routing, runtime config, HTTP client, error handling, layout, theme, gateway status page | `App/` |
| 0.9 | Filled templates: `deployment/SKILL.md`, `frontend/Baseline.md` | `.claude/skills/` |

## 2. Building blocks

| Library | Provides |
|---|---|
| `Nexora.BuildingBlocks.Domain` | `Entity`, `AggregateRoot`, `AuditableAggregateRoot`, `ValueObject`, `IOrganizationScoped`, `DomainException` |
| `Nexora.BuildingBlocks.Application` | `ApiResponse` envelope, `PagedResult` + paging validation, `NotFound/Conflict/ForbiddenAccess` exceptions, `ICurrentUser`, `IUnitOfWork`, `IIntegrationEventPublisher`, `IProcessedEventStore`, `ICacheService` |
| `Nexora.BuildingBlocks.Infrastructure` | PostgreSQL conventions (snake_case, migrations history table), audit-field interceptor, migrations + idempotent seeders at startup (with retry while the DB starts), Redis cache, readiness checks |
| `Nexora.BuildingBlocks.Messaging` | Wolverine setup: PostgreSQL durable outbox and inbox, RabbitMQ conventional routing for integration events (exchange per event, queue per consuming service), retry with cooldown, then scheduled retries, then dead-letter; FluentValidation middleware; EF outbox unit of work; processed-event store for idempotent consumers; RabbitMQ health check |
| `Nexora.BuildingBlocks.Security` | JWT bearer validation (RS256; Phase 0 used issuer discovery and `dotnet user-jwts` dev tokens in Development. **Since Phase 1 Sprint 2 (C4):** only Identity Service tokens, validated with `Authentication:Issuer` + configured public signing keys, `typ=at+jwt`, key by `kid`, required claims `sub`/`sid`/`org`/`jti`; no dev-token fallback in any environment; 401 bodies `UNAUTHENTICATED` / `TOKEN_EXPIRED`, D1 revised), `[HasPermission("module.resource.action")]` policies, fail-closed `IPermissionEvaluator` (**replaced in Phase 1 Sprint 4:** effective permissions per user and organisation from User Administration, cached in Redis, 403 `FORBIDDEN` audited, 503 `AUTHORIZATION_UNAVAILABLE` when they cannot be determined; the Development grant-all evaluator is no longer used by default and remains only behind `Security:DevelopmentGrantAll`, off by default and refused outside Development, see `Phase1_Sprint4_Plan.md`), default "authenticated user required" policy, `HttpCurrentUser` |
| `Nexora.BuildingBlocks.Observability` | Serilog JSON logs (+ OTLP export), OpenTelemetry traces (ASP.NET Core, HttpClient/gRPC, Npgsql, Wolverine) and metrics, `X-Correlation-ID` middleware |
| `Nexora.BuildingBlocks.Web` | `AddNexoraServiceDefaults` / `UseNexoraServiceDefaults`: global exception handler (envelope, no internal details), security headers, HSTS, CORS from config, `/health/live` and `/health/ready`, OpenAPI + Swagger UI (config switch), `ApiControllerBase` |

## 3. Sample service (service template)

The Sample service shows every pattern a NEXORA service must follow:

- **Layers:** `Domain` (aggregate and rules) ← `Application` (commands, queries, validators, handlers; no infrastructure references) ← `Infrastructure` (DbContext, repository, migrations, seeder) ← `Api` (controllers, gRPC, composition root).
- **REST:** `GET/POST /api/v1/sample-items`, `GET /api/v1/sample-items/{id}`, protected by `sample.item.view` / `sample.item.create`.
- **gRPC:** `nexora.sample.v1.SampleItems/GetSampleItem` on port 8081 (HTTP/2).
- **Outbox:** `CreateSampleItem` saves the item and `SampleItemCreatedV1` in one transaction; Wolverine sends the event to RabbitMQ after commit.
- **Idempotent consumer:** `SampleItemCreatedHandler` checks the processed-event store, marks the item `Acknowledged` and records the event id. A redelivered event is skipped.
- **Startup:** migrations and the seeder (`Platform foundation check` item) run automatically before message processing starts.

### Dead letters and replay (F7 design)

| Stage | Behaviour |
|---|---|
| Outbox → RabbitMQ | Each event gets a Wolverine envelope id (= RabbitMQ `message_id`); the event body carries `EventId` and `CorrelationId` |
| Inbox | The durable inbox stores every received envelope by id; a redelivery of an id it still holds is discarded |
| Handler | Idempotent consumer: skips an `EventId` already in `processed_integration_events` (permanent business-level protection) |
| Retry | Transient failures: 3 cooldown retries, then 4 scheduled retries (`Messaging:*RetryDelays*`); validation/domain/not-found/conflict/forbidden failures are not retried |
| Dead letter | After the last retry the envelope moves to **Wolverine's database dead-letter storage** (`wolverine.wolverine_dead_letters`). In the same database batch its inbox row is deleted. RabbitMQ native dead-lettering is disabled (`DisableDeadLetterQueueing()`) |
| Replay | `POST /api/v1/admin/dead-letters/{id}/replay` (permission `platform.dead-letter.replay`) sets `replayable = true` with a conditional update: of concurrent requests exactly one gets 202, the others 409. Wolverine's durability agent then moves the message back into the inbox **with its original envelope id and body** (headers, `CorrelationId`), deletes the dead-letter row and increments `replay_count` in `wolverine_dead_letter_history`. A replay that fails again follows the normal retry policy and returns to dead-letter storage |
| Listing | `GET /api/v1/admin/dead-letters` (permission `platform.dead-letter.view`) |

Why it works without weakening idempotency: the original id is only re-admitted after Wolverine has removed it from the inbox because it failed permanently. A successfully handled id stays in the inbox for its retention window, and the handler's `EventId` check blocks business duplicates permanently (including a new-id copy followed by an original-id replay).

Root cause of F7: RabbitMQ native dead-lettering marked the inbox row `Handled` (the same status as success), so the inbox discarded an original-id replay as a duplicate during the inbox retention window (~5 minutes; after that it would have been accepted unchecked).

### Adding a new service

1. Copy `Api/src/Services/Sample` to `Api/src/Services/<Name>` and rename the projects and namespaces.
2. Replace the domain, use cases, permissions and DbContext. Delete the sample migrations and run
   `dotnet ef migrations add InitialCreate --project src/Services/<Name>/Nexora.<Name>.Infrastructure --startup-project src/Services/<Name>/Nexora.<Name>.Infrastructure --output-dir Persistence/Migrations`.
3. Add the database name to `NEXORA_DATABASES` (and `$NexoraDatabases` in `tools/local-dev/common.ps1`), a Compose service, Gateway routes in `ocelot.Development.json` and `ocelot.Docker.json`, and a CI image entry.
4. Keep the Wolverine rules from the template:
   - `Program.cs` ends with `return await app.RunJasperFxCommands(args);` (needed for `codegen write`).
   - `appsettings.json` sets `Messaging:CodeGeneration` to `Static`; `appsettings.Development.json` sets `Dynamic`.
   - The Dockerfile runs `dotnet run … -- codegen write` (placeholder connection strings) before `dotnet publish`. Never commit `Internal/Generated/`.
   - Every implementation a handler depends on (repositories, services) must be `public`; Wolverine's generated code cannot use internal types.
   - Integration events always travel through RabbitMQ, even when the publishing service also consumes them (local routing is disabled in the building block).
   - `Program.cs` calls `app.MapNexoraDeadLetterEndpoints();` so operators can list and replay the service's dead letters.
   - Wolverine's generated handler code cannot construct services registered through a factory (gRPC clients from `AddGrpcClient`). A service a handler uses resolves such a client from `HttpContext.RequestServices` (see `PermissionGuard`, `GrpcOrganizationDirectory`).
5. **Data scopes (Sprint 5, DataAccessScopes.md §1.2):** every business entity that belongs to an organisation unit implements `IOrganizationScoped` + `IUnitScoped` (and `IOwnedRecord` / `IAssignedRecord` where it has a creator / assignee). The DbContext calls `ApplyNexoraDataScopeFilters()` and the service `AddNexoraDataScope()` + `app.UseNexoraDataScope()`: reads are filtered by the named query filter `nexora-data-scope`, writes outside the scope get 403 `data_scope.denied` (audited). Consumers, seeders and jobs run without a request scope and must say so with `IgnoreDataScope("reason")`. Never disable the filter to make a test pass.
6. Settings the service needs at runtime (business rules, formats) are declared as setting definitions and read through `ISettingsProvider`, not appsettings (see `Phase1_Configuration_Service.md`).
7. Run the runtime test suite (`tests/runtime/Invoke-RuntimeTests.ps1`) and extend it for the new service's messages.

## 4. Running the platform

Decision D7: **Docker is the production deployment. Local development runs on native services, without Docker.** Both paths use the same code and configuration keys; only the source of the values differs.

### 4.1 Local development (native services, default)

Full instructions: `docs/implementation/Local_Development_Setup.md`. In short:

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1      # once, interactive
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-redis.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\configure-secrets.ps1   # once, or after a reset
cd Api
dotnet run --project src\Services\Sample\Nexora.Sample.Api
dotnet run --project src\Gateway\Nexora.Gateway
cd ..\App; npm install; npm run dev
```

| URL | What |
|---|---|
| http://localhost:7001 | Frontend (Overview shows gateway readiness) |
| http://localhost:17000/health/ready | Gateway readiness (7000 is reserved by HTTP.sys on the current build machine) |
| http://localhost:7101/swagger | Sample service API documentation |
| http://localhost:15673 | NEXORA RabbitMQ management (separate from the Lighthouse Nexus broker) |

`configure-secrets.ps1` writes the connection strings, the gateway port and the signing-key paths to .NET user secrets; nothing secret is stored in `appsettings*.json`. **Since Phase 1 Sprint 2:** tokens come from the Identity Service (`POST http://localhost:17000/api/auth/login`); `dotnet user-jwts` tokens are rejected. See `Local_Development_Setup.md` §5. **Since Phase 1 Sprint 4:** permissions come from the user's roles in every environment, Development included (grant-all only through the local escape hatch `Security:DevelopmentGrantAll`, off by default); the bootstrap administrator holds the System Administrator role.

Tracing (Jaeger / OpenTelemetry Collector) is not part of the native setup; set `Observability:OtlpEndpoint` when a collector is available.

### 4.2 Production path (Docker)

```bash
cd deploy
cp .env.example .env          # set passwords; never commit .env
docker compose up --build
```

Containers listen on 8080 (HTTP) and 8081 (gRPC); the stack adds PostgreSQL, RabbitMQ, Redis, OpenTelemetry Collector and Jaeger. Images must also run on OpenShift-compatible Kubernetes (non-root, arbitrary UID). The Phase 1 services (Identity, User Administration, Audit) are not yet verified on the Docker stack; Docker work is deferred for now (user, 2026-11-17).

## 5. Verification performed

| Check | Result |
|---|---|
| `dotnet build Nexora.slnx` (warnings as errors) | ✅ 0 warnings, 0 errors |
| EF Core initial migration for the Sample service | ✅ Generated; contains only `sample_items` and `processed_integration_events` (Wolverine tables excluded) |
| Gateway run: `/health/live`, `/health/ready` | ✅ 200, JSON status |
| Gateway security headers (CSP, X-Frame-Options, X-Content-Type-Options) and `X-Correlation-ID` echo | ✅ |
| Gateway CORS preflight from `http://localhost:7001` | ✅ 204 with allow-origin |
| Gateway protected route without or with an invalid token | ✅ 401 |
| Gateway protected route with a valid dev token | ✅ authenticated and proxied (502 because the Sample service was not running) |
| Unknown gateway route | ✅ 404 |
| Frontend `tsc -b`, `eslint`, `vite build` | ✅ clean |
| npm production dependencies audit | ✅ 0 vulnerabilities |

## 6. Not yet verified and open items

| Item | Detail | Action |
|---|---|---|
| Runtime behaviour with PostgreSQL, RabbitMQ and Redis | ✅ Verified 2026-11-17 on native local services: P1–P6 and R1–R5 pass after fixes F1–F6 (§7) | R6 tracing optional, not run |
| Event correlation id (F8) | ✅ Fixed 2026-11-17 | — |
| Error response bodies (F9) | ✅ Fixed 2026-11-17 | — |
| Error log accuracy (F12) | ✅ Fixed 2026-11-17 | — |
| Dead-letter replay (F7) | ✅ Fixed 2026-11-17 (database dead-letter storage + replay endpoint, see §3) | Route `/api/v1/admin/*` through the gateway only when an admin UI needs it |
| Forwarded headers | ✅ Implemented 2026-11-17 (see §7.1 F14). Disabled by default | At deployment set `ForwardedHeaders__Enabled=true` and the router/ingress network (`deployment/SKILL.md`) |
| Client IP in services | ✅ Partly done in Phase 1 Sprint 2: the gateway adds `X-Forwarded-For` on the Identity routes and the Identity Service trusts the gateway (Development: loopback), so login history and security audit see the client IP | Other services still see the gateway's address; add the same header transform + trusted proxy when their audit needs it |
| Docker Compose stack and container images | Docker is not installed on the build machine (Docker is the production path, D7), so Compose and the images have not been run | Run `docker compose up --build` on a machine with Docker before the first deployment and repeat §7 there |
| Port 7000 on the build machine | Held by Windows HTTP.sys (PID 4) | Local gateway uses 17000 (set by `configure-secrets.ps1`) |
| npm dev tooling audit | 7 moderate findings in `minimatch` under `typescript-eslint` (lint-time only; no fixed version yet) | Update when typescript-eslint ships a fix |
| Authentication (D1, revised 2026-11-17) | ✅ Done in Phase 1 Sprint 2 (C4): NEXORA Identity Service (forms login + JWT bearer, port 7111); `Nexora.BuildingBlocks.Security` switched from `Authentication:Authority` discovery to `Authentication:Issuer` + configured public signing keys (`docs/sprints/IdentityAndAuthentication.md` §1.3) | — |
| Client logo | Not supplied (D9); a text wordmark is used | Add the logo to `docs/reference/` |

## 7. Runtime verification checklist (P1–P6, R1–R6)

Run on native local services (`Local_Development_Setup.md`) and repeat on the Docker stack before the first deployment. "P" checks prove the happy path; "R" checks prove resilience. R6 is optional.

| # | Check | How | Expected | Result |
|---|---|---|---|---|
| P1 | Startup migrations and seeding | Start the Sample service against an empty `nexora_sample` database, then restart it | `__ef_migrations_history` has `InitialCreate`; tables `sample_items`, `processed_integration_events` (schema `sample`) and the `wolverine` schema exist; seeded item `Platform foundation check` exists exactly once after the restart | ✅ 2026-11-17 |
| P2 | Readiness with all dependencies | `GET /health/ready` on the Sample service (7101) and the gateway | 200; database, rabbitmq and redis checks `Healthy` | ✅ ~5 ms per probe after F6 |
| P3 | REST through the gateway | Dev token; `POST`, then `GET /api/v1/sample-items` and `/{id}` via the gateway | 201 / 200 in the `{ success, statusCode, data, message, errors[] }` envelope; `X-Correlation-ID` echoed; no token → 401 | ✅ after F1 + F2; also 400 validation, 404 unknown id, 409 duplicate name, 401 invalid token |
| P4 | Outbox → RabbitMQ → inbox round trip | Create an item, then read it again | Item becomes `Acknowledged` within seconds; one row in `processed_integration_events`; no envelope left in the outgoing table | ✅ after F3: received from `rabbitmq://queue/nexora-sample.…SampleItemCreatedV1`, acknowledged in ~0.35 s |
| P5 | gRPC | `nexora.sample.v1.SampleItems/GetSampleItem` on 7102 with the dev token | Returns the item; unknown id → `NotFound` | ✅ also `InvalidArgument` for a bad id, `Unauthenticated` without a token |
| P6 | RabbitMQ topology (conventional routing) | `tools\local-dev\rabbitmqctl.ps1 list_exchanges / list_queues / list_bindings -p nexora` | One exchange per event type; queue `nexora-sample.<event>` bound to it, with a consumer | ✅ durable fanout exchange per event, bound queue `nexora-sample.Nexora.Contracts.IntegrationEvents.Sample.SampleItemCreatedV1` with 1 consumer; since F7 no native dead-letter exchange (dead letters are stored in the database) |
| R1 | Outbox recovery after a broker outage | Stop the NEXORA broker, create an item (request still succeeds), start the broker | Event stays in the outbox while the broker is down, is delivered after restart, item becomes `Acknowledged`; no event lost | ✅ 201 while down; 1 envelope waited in `wolverine_outgoing_envelopes`; delivered after restart (~22 s incl. broker boot); outbox empty |
| R2 | Duplicate event handling | Republish an already-processed event (same `EventId`) to the event exchange | Handler logs "already processed; skipping duplicate"; still one `processed_integration_events` row; no error | ✅ two layers: same envelope id → discarded by the Wolverine inbox; new envelope id + same `EventId` → skipped by the handler |
| R3 | Retry → dead-letter | (a) Publish a malformed payload; (b) make the handler fail persistently (INSERT temporarily revoked on `processed_integration_events`) | Unprocessable messages are dead-lettered without blocking later messages; failing messages are retried per policy, then dead-lettered | ✅ (a) dead-lettered immediately (`JsonException`), next message processed; (b) 1 + 3 cooldown + 4 scheduled attempts, then dead-lettered with `DbUpdateException`; replay with the original id acknowledged the item. Since F7 both land in `wolverine.wolverine_dead_letters` (originally RabbitMQ `wolverine-dead-letter-queue`) |
| R4 | Readiness when a dependency is down | Stop Garnet (then the broker) while the service runs | `/health/ready` → 503 naming the failed check; `/health/live` stays 200; back to 200 after restart | ✅ redis and rabbitmq each reported `Unhealthy` (503); liveness 200; API kept serving with Redis down; recovered automatically |
| R5 | Gateway rate limiting | More than 20 requests within 1 s from one IP to one API resource | Excess requests → 429; normal again after the window | ✅ after F4: burst of 30 → 20 × 200 and 10 × 429 (envelope, `Retry-After: 1`); health endpoints not limited |
| R6 | Tracing (optional) | Set `Observability:OtlpEndpoint` to a collector | One trace spans gateway → service → database → broker → consumer | Not run (optional; no collector in the native setup) |

Also verified: `Messaging:CodeGeneration=Static` with code from `codegen write` (as in the Dockerfile) loads the pre-generated registry from `Nexora.Sample.Api` (4 handlers, no scan) and completes a round trip.

### 7.0 Automated runtime test suite

`tests/runtime/Invoke-RuntimeTests.ps1` automates this checklist against the live local stack (runtime/integration tests, not unit tests; usage in `Local_Development_Setup.md` §6a). Last full run 2026-11-17 with `-IncludeOutageTests`: **30 passed, 0 failed** (Regression 15, DeadLetterReplay 11, ForwardedHeaders 4). Asynchronous assertions wait for the observable outcome (inbox status, log line) instead of fixed sleeps, so "processed once" checks are only made after the replay or duplicate was actually handled.

| Suite | Tests |
|---|---|
| Regression | P1, P2, P3, P4, P5 (via `tests/runtime/GrpcProbe`), P6; R1, R2, R3, R4, R5; guards for F8, F9, F11, F12 |
| ForwardedHeaders (F14) | FH-01 disabled: `X-Forwarded-For` ignored, shared quota · FH-02 trusted proxy: two forwarded clients get 20 + 20 of 25 each, `clientIp` logged · FH-03 untrusted sender: header ignored (no spoofing) · FH-04 enabled without proxies / invalid CIDR: gateway refuses to start with a clear message |
| DeadLetterReplay (F7) | F7-01 dead-lettered to database storage with original id, inbox row removed · F7-02 list endpoint · F7-03 401 without token · F7-04 **original-id replay processed and acknowledged** (inbox `Handled` with the same id, `replay_count = 1`) · F7-05 correlation id and metadata preserved · F7-06 second replay → 404, nothing reprocessed · F7-07 genuine duplicates still rejected (inbox + handler) · F7-08 8 concurrent replay requests → exactly one 202, processed once · F7-09 replay that fails again → full retry policy (≥ 8 attempts) → dead-lettered again, later replay succeeds (`replay_count = 2`) · F7-10 new-id replay processed, later original-id replay skipped by the handler · F7-11 unknown id → 404 |

**Phase 1 Sprint 2 update:** the checklist tests now run with a token from the Identity Service (the runner signs in as the bootstrap administrator) instead of a `dotnet user-jwts` dev token; "dev token" in the table above means such a login token. The 401 envelope code is `UNAUTHENTICATED` and the 429 code `RATE_LIMITED` (IdentityAndAuthentication.md §1.7). The suite has grown with the Phase 1 suites (Audit, Organization, Identity); current totals are in `Phase1_Sprint2_Plan.md` §5a.

With database dead-letter storage, R3's malformed message also lands in `wolverine.wolverine_dead_letters` (`JsonException`), no longer in a RabbitMQ queue.

### 7.1 Findings from the runtime verification (2026-11-17)

| # | Severity | Finding | Root cause | Resolution |
|---|---|---|---|---|
| F1 | Blocker | Sample service crashed at startup | WolverineFx 6.x no longer ships the runtime compiler; default `TypeLoadMode.Dynamic` had no code generator | Hybrid (approved): `WolverineFx.RuntimeCompilation`; new setting `Messaging:CodeGeneration` (`Dynamic` in Development, `Static` by default); Dockerfile runs `codegen write`; `Program.cs` uses `RunJasperFxCommands`; generated code is git-ignored. Wolverine's `ApplicationAssembly` is set to the service entry assembly so Static mode finds the generated code |
| F2 | Blocker | Every handler call returned 500 | `SampleItemRepository` was `internal`; Wolverine's generated code cannot reference it and service location is disabled | Made `public`. **Rule:** implementations that handlers depend on must be public |
| F3 | Critical | Integration events never reached RabbitMQ | Wolverine routes a message to an in-process local queue when the publisher also handles it, so the broker was bypassed and other services would never receive events | `Policies.DisableConventionalLocalRouting()` in the Messaging building block (approved). All integration events now go outbox → RabbitMQ → inbox |
| F4 | High | Gateway rate limiting had no effect | Ocelot 25.0.2 ignores the `RateLimiting.ByIP` block (only header-based client-ID limiting is implemented) | ASP.NET Core rate limiter in the gateway (approved): fixed window per client IP + API resource, `Gateway:RateLimiting` settings, 429 envelope + `Retry-After`; inert Ocelot blocks removed |
| F5 | Low | Duplicate/missing-item log lines showed `{ Id: …, Name: "LogDuplicate" }` instead of the event id | The `{EventId}` placeholder collides with the logger's own EventId property | Renamed to `{IntegrationEventId}` |
| F6 | Low (local) | Readiness probes took 2–5 s | `localhost` resolved to `::1` first while RabbitMQ and Garnet listen on 127.0.0.1 | Local connection strings use `127.0.0.1` (`configure-secrets.ps1`) |
| F7 | High | Replaying a dead-lettered message with its original message id was silently discarded | RabbitMQ native dead-lettering marked the inbox row `Handled` (same status as success), so the inbox treated the replay as a duplicate during its retention window | ✅ Verified end to end 2026-11-17. Dead letters now go to Wolverine's database storage (`DisableDeadLetterQueueing()`), which deletes the inbox row in the same batch; new building-block endpoints `GET /api/v1/admin/dead-letters` and `POST …/{id}/replay` (permissions `platform.dead-letter.view` / `.replay`, conditional update so concurrent requests cannot double-replay); Wolverine moves the message back with its original id, body and correlation id and counts replays in `wolverine_dead_letter_history`. One-time migration for brokers with the old queues: delete the empty `nexora-*` queues and `wolverine-dead-letter-queue` (Local_Development_Setup §9). Tests F7-01…F7-11 |
| F14 | Medium (deployment) | Behind a reverse proxy every client would share the proxy's IP for rate limiting and logs | The gateway only knew the TCP peer address | `ForwardedHeaders` settings in the Web building block (gateway and services): off by default; when enabled honours `X-Forwarded-For` / `X-Forwarded-Proto` (not `X-Forwarded-Host`) **only** from configured `KnownProxies` / `KnownNetworks` (implicit loopback trust removed); empty or invalid lists fail at startup; runs first in the pipeline. Request log gains `clientIp`. Tests FH-01…FH-04 |
| F13 | Tooling | The runtime test run hung after restarting Garnet | `start-redis.ps1` started Garnet with `-RedirectStandardOutput`, so Garnet inherited the caller's output pipe | Garnet now starts through a shell-executed `cmd` (no handle inheritance); PID taken from the port owner |
| F8 | Medium | Integration event `correlationId` was `null` even when the request carried `X-Correlation-ID` | The publisher did not copy the request correlation id into the event | ✅ `ICorrelationContext` (Application) implemented in Observability (trace baggage, then the request); `EfOutboxEventPublisher` stamps events that have no correlation id. Verified: header value and generated ids both arrive in the event, via RabbitMQ |
| F9 | Medium | Error responses without a body (gateway 401 from Ocelot, service 401/404/405, unmatched routes) | Authentication challenges, routing and Ocelot set only the status code | ✅ `UseNexoraStatusCodeEnvelope()` in the Web building block (gateway and every service): empty error responses get the standard envelope; existing bodies and gRPC calls are untouched; gateway 401 now also carries `WWW-Authenticate: Bearer` |
| F11 | High | Every business error (400 validation, 404, 409) took ~1.8 s | The catch-all retry policy also applied to inline `InvokeAsync` calls, and only FluentValidation/Domain exceptions were excluded | ✅ Retry rule now filtered: validation, domain, not-found, conflict and forbidden exceptions are never retried (consumers dead-letter them immediately). Warm latency ~70–140 ms, one attempt per request |
| F12 | Low | Expected business errors (400/404/409) were logged as `Error`, twice, and the request log said "responded 500" | Request logging ran inside the exception handler (it saw the exception, not the final 4xx); Wolverine logs every failed inline `InvokeAsync` at Error; its level is per handler, not per exception type | ✅ Request logging moved before the exception handler with levels 5xx/exception → Error, 4xx → Information; `GlobalExceptionHandler` logs one Information line `Request {Method} {Path} rejected with {StatusCode} ({ErrorCode})` (no stack); a Serilog filter drops only Wolverine's inline "Invocation of {Message} failed!" when the exception is a business failure. Shared classifier `BusinessFailures.IsBusinessFailure` (Application) is also used by the retry policy. Real failures and consumer failures stay at Error (asserted in F7-01). Test F12 |
| F10 | Tooling | `stop-rabbitmq.ps1` did not stop the private epmd; `configure-secrets.ps1` failed on Windows PowerShell 5.1 | `epmd.exe` is under `erts-*\bin`; PS 5.1 stdin piping to native commands | Both scripts fixed |
