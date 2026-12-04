# Configuration Service – Technical Design (Phase 1, Sprint 5)

| Item | Value |
|---|---|
| Service | `nexora-config` (`Api/src/Services/Configuration`), database `nexora_config`, schema `config`, local HTTP 7141 / gRPC 7142 |
| Requirements | `docs/sprints/ConfigurationSettings.md` §1.1–§1.3 |
| Delivered | Sprint 5, checkpoints C3 (service) and C5 (screen), 2026-11-18 |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

Business settings (formats, policies, feature switches) per organisation without code changes. Infrastructure configuration (connection strings, ports, secrets) stays in appsettings, user secrets and environment variables and is **never** stored here: a definition marked sensitive is rejected.

## 1. Model

| Table | Content |
|---|---|
| `config.setting_definitions` | key (`{module}.{name}`, unique), module, owner service, data type, validation (jsonb), default value (jsonb), allowed levels (`allow_global`, `allow_organization`), description, `active` (boolean; renamed from `is_active` 2026-11-21) |
| `config.setting_values` | one value per (definition, scope, organisation): `Global` (organisation null) or `Organization`; unique with `NULLS NOT DISTINCT`, check constraint "organisation set ⇔ scope Organization"; `xmin` row version |

Data types: `String` (regex, `iana-time-zone` format), `Integer` / `Decimal` (min/max), `Boolean`, `Enum` (values), `Json` (JSON schema – Phase 1 checks `type` and `required` only), `NumberingFormat`.

`NumberingFormat`: tokens `{TYPE}` `{FY}` `{YYYY}` `{MM}` `{BRANCH}` and exactly one `{SEQ:n}` (n = 3–10); literals only letters, digits, `-`, `/`, `_`; 1–100 characters. Only the format is stored – gapless numbers are the Accounting Engine's job (Phase 2, D11). The API returns an example number (`preview`, e.g. `JV-2026-000001`); the Settings screen uses the same rules (ported to TypeScript) for a live preview.

## 2. Catalogue registration

Each owning service declares its settings in code and publishes `SettingCatalogRegisteredV1 { ServiceName, CatalogHash, Definitions[] }` at start-up (and every 60 minutes, S5-Q4). Configuration ignores an unchanged hash, upserts the definitions, marks definitions missing from the latest catalogue inactive (their values are kept, not served) and rejects sensitive definitions.

In Phase 1 only Configuration owns settings (the five seed definitions below). It registers them in-process after `ApplicationStarted` through the same command (`RegisterSettingCatalog`), so the change goes through the outbox like any other; failures are retried every 10 seconds.

| Key | Type | Default | Levels |
|---|---|---|---|
| `general.date-format` | Enum `dd/MM/yyyy`, `MM/dd/yyyy`, `yyyy-MM-dd` | `dd/MM/yyyy` | Global, Organisation |
| `general.time-zone` | String (IANA name) | `UTC` | Global, Organisation |
| `security.login-history-retention-days` | Integer 30–3650 | 365 | Global |
| `numbering.journal.format` | NumberingFormat | `JV-{FY}-{SEQ:6}` | Organisation |
| `numbering.voucher.format` | NumberingFormat | `{TYPE}-{FY}-{SEQ:6}` | Organisation |

## 3. Resolution and API

Effective value = **organisation value → global value → definition default**; the response names the source (`Organization`, `Global`, `Default`).

| Endpoint | Permission | Notes |
|---|---|---|
| `GET /api/v1/settings/effective?organizationId=` | `config.setting.view` | Every active definition with levels, effective value, source and preview |
| `PUT /api/v1/settings/{key}` `{ scope, organizationId?, value, rowVersion? }` | `config.setting.view` + `config.setting.configure` (organisation) or `config.setting.configure-global` (global) | The level is in the body, so the second permission is checked in the use case (`IPermissionGuard`: same 403 + `authz.permission.denied` audit as `[HasPermission]`). `rowVersion` is required when the level already has a value (stale → 409 `concurrency_conflict`). Invalid value → 400 with the broken rule |
| `DELETE /api/v1/settings/{key}?scope=&organizationId=` | as PUT | "Reset to inherited" |
| gRPC `SettingsService.GetSettings(organizationId, keys[])` | authenticated (forwarded user token); organisation data only for the token's organisation, otherwise `PermissionDenied` | For other services |
| gRPC `SettingsService.GetSettingLayer(organizationId?)` | as `GetSettings` | One cache layer (global or one organisation) for `ISettingsProvider` |

Organisation values are only accepted for the **active organisation** of the token, which must be an active financial entity (checked through User Administration's gRPC `OrganizationService`; unreachable → 503 `AUTHORIZATION_UNAVAILABLE`). `OrganizationStatusChangedV1` keeps values of an inactive organisation but stops serving them.

Every change publishes `SettingChangedV1 { Key, Scope, OrganizationId }` and an audit record (`config.setting.changed` / `config.setting.reset`, category `Configuration`, previous/new value) in the same transaction, then evicts the Redis layer.

## 4. Reading settings from another service

```csharp
builder.AddNexoraSettingsProvider();   // section "Settings": ServiceAddress (gRPC 7142), CacheTtlSeconds (600), timeouts
...
var values = await settings.GetAsync(organizationId, ["numbering.journal.format"], cancellationToken);
```

`CachedSettingsProvider` reads the layers `nexora:cfg:global` and `nexora:cfg:{organizationId}` from Redis (TTL 10 minutes; Redis is never the system of record) and falls back to gRPC `GetSettingLayer` with the caller's bearer token when a layer is missing or Redis is down. Wolverine handlers cannot construct factory-registered gRPC clients; the provider and the other gRPC-backed services resolve them from `HttpContext.RequestServices`.

## 5. Configuration

| Key | Local | Notes |
|---|---|---|
| `ConnectionStrings:Database` / `DatabaseOwner` | `nexora_config` (`configure-secrets.ps1`) | Migrations run at start-up |
| `ConnectionStrings:RabbitMq`, `ConnectionStrings:Redis` | NEXORA broker 5673, Garnet 6379 | |
| `Authorization:PermissionServiceAddress` | `http://localhost:7122` | Permission evaluation (Sprint 4) |
| `Configuration:OrganizationServiceAddress` | `http://localhost:7122` | Required; start-up fails without it |
| `Configuration:CallTimeoutSeconds` | 3 | gRPC deadline |

Docker: Compose service, image and gateway Docker route are deferred with the other Docker work.

## 6. UI

**Administration → Settings**: settings of the active organisation grouped by module; effective value with a source tag and the example number; organisation and global value; *Edit organisation* / *Edit global* by permission, with an editor per type (time-zone list, enum select, number limits, JSON text, numbering format with live preview); *Reset* with confirmation. Saving sends the level's row version; a conflict reloads the list.

## 7. Runtime tests

`tests/runtime/Configuration.Tests.ps1` (CF-01..CF-09): catalogue and seed, resolution with source, validation incl. numbering formats (400), organisation-only and global permissions, change visible through gRPC and `ISettingsProvider` + audit + event, sensitive definition rejected, catalogue upsert/inactivation, 409 on a stale row version, organisation status changes. Run with `Invoke-RuntimeTests.ps1 -Suite Configuration`.
