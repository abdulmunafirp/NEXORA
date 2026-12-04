This file defines **Configuration Settings** requirements for this project.
Claude must follow these requirement specifications when generating application.

| Item | Value |
|---|---|
| Work package | 1.8 Configuration Service (MVP) (settings screen in 1.9) |
| Service | Configuration (`nexora_config`, schema `config`, 7141/7142) |
| Status | **Approved 2026-11-17** (all proposed defaults Q1–Q13 accepted; revised for `next_step.md` the same day) |
| Depends on | `OrganizationManagement.md`, `RolePermissionManagement.md`, `AuditTrail.md` |
| Requirements | `BaseWorkflow.md` §10.5 (prefer configurable business rules), §8 (configuration changes audited); plan §4 (Configuration Service), WP 1.8 |

---

## 1. Configuration Settings

### 1.1 Setting definitions
Business settings (numbering formats, policies, feature flags) are configurable per organisation without code changes. Infrastructure configuration (connection strings, ports, secrets) stays in appsettings/environment variables and is **not** managed here.

#### Key Entities
- **SettingDefinition**: key, owning module, data type, validation rules, default value, allowed scopes, description. Declared in code by the owning service and registered at startup, like permissions.

#### Workflow / Process
1. Each service declares its settings in a static catalogue and publishes `SettingCatalogRegisteredV1` `{ ServiceName, CatalogHash, Definitions[] }` at startup (only when the hash changes).
2. Configuration upserts the definitions; definitions missing from the latest catalogue are marked inactive (values kept).
3. Phase 1 seed definitions (examples, owned by Configuration until their modules exist):

| Key | Type | Default | Scope |
|---|---|---|---|
| `general.date-format` | Enum (`dd/MM/yyyy`, `MM/dd/yyyy`, `yyyy-MM-dd`) | `dd/MM/yyyy` | Global, Organisation |
| `general.time-zone` | String (IANA zone, validated) | `UTC` | Global, Organisation |
| `security.login-history-retention-days` | Integer 30–3650 | 365 | Global |
| `numbering.journal.format` | NumberingFormat | `JV-{FY}-{SEQ:6}` | Organisation |
| `numbering.voucher.format` | NumberingFormat | `{TYPE}-{FY}-{SEQ:6}` | Organisation |

The numbering keys only store **formats**; gapless sequence allocation is the Accounting Engine's job in Phase 2 (D11).

#### Business Rules
- Key format `{module}.{name}` (lower-case, dots and hyphens), unique, owned by one service.
- Data types: `String`, `Integer`, `Decimal`, `Boolean`, `Enum`, `NumberingFormat`, `Json` (with JSON schema).
- `NumberingFormat` tokens: `{TYPE}`, `{FY}`, `{YYYY}`, `{MM}`, `{BRANCH}`, `{SEQ:n}` (n = 3–10, exactly one `{SEQ}` required); literals limited to letters, digits, `-`, `/`, `_`.
- `is_sensitive` definitions are rejected: secrets never go into the Configuration Service.

#### Table Design

TableName :setting_definitions

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| key | Setting key (unique) | varchar(150) | Yes | | |
| module | Owning module | varchar(50) | Yes | | |
| owner_service | Service that declares the setting | varchar(100) | Yes | | |
| data_type | Value type | varchar(30) | Yes | | |
| validation | Rules: min/max, regex, enum values or JSON schema | jsonb | No | | |
| default_value | Value used when nothing is set (JSON-encoded) | jsonb | Yes | | |
| allow_global | Can be set globally | boolean | Yes | true | |
| allow_organization | Can be set per organisation | boolean | Yes | true | |
| description | Purpose shown to administrators | varchar(500) | Yes | | |
| active | Present in the owner's latest catalogue | boolean | Yes | true | |

### 1.2 Setting values and resolution
#### Key Entities
- **SettingValue**: a value for one definition at `Global` scope or for one organisation.

#### Workflow / Process
1. Effective value for (key, organisation) = organisation value → global value → definition default.
2. `GET /api/v1/settings/effective?organizationId=` (`config.setting.view`): all active keys with effective value and source (`Organization`, `Global`, `Default`).
3. `PUT /api/v1/settings/{key}` `{ scope, organizationId?, value }`: organisation scope needs `config.setting.configure` in that organisation; global scope needs `config.setting.configure-global`.
4. `DELETE /api/v1/settings/{key}?scope=&organizationId=` removes an override (falls back to the next level).
5. Each change publishes `SettingChangedV1` `{ Key, Scope, OrganizationId }` and an audit record with previous/new value; the Redis cache `cfg:{organizationId}` (and `cfg:global`) is evicted.
6. gRPC `SettingsService.GetSettings(organizationId, keys[])` for other services, behind an `ISettingsProvider` client in the Infrastructure building block (Redis first, TTL 10 minutes, gRPC fallback).

#### Business Rules
- Values are validated against the definition (type, rules, allowed scope); invalid → 400 with the rule that failed.
- Optimistic concurrency on updates (`xmin`); a stale update → 409.
- Organisation values only for active financial-entity units the caller is assigned to.

#### Table Design

TableName :setting_values

| Field | Purpose | Data Type | Mandatory | Default | Reference Table |
|---|---|---|---|---|---|
| id | Primary key | uuid | Yes | | |
| definition_id | Setting | uuid | Yes | | setting_definitions |
| scope | `Global`, `Organization` | varchar(30) | Yes | | |
| organization_id | Organisation for `Organization` scope (null for global) | uuid | No | | User Administration `organization_units` (by id) |
| value | JSON-encoded value | jsonb | Yes | | |

Unique (`definition_id`, `scope`, `organization_id`) (nulls not distinct).

### 1.3 Permissions, events and UI
- Permissions: `config.setting.view`, `config.setting.configure`, `config.setting.configure-global`.
- Events: publishes `SettingChangedV1`, `PermissionCatalogRegisteredV1`; consumes `SettingCatalogRegisteredV1`, `OrganizationStatusChangedV1` (values of inactive organisations are kept but not served).
- UI `Administration → Settings`: grouped by module; each row shows effective value and source; edit at organisation or global level (by permission); *Reset to inherited*; numbering format editor with a live preview (example number).

---

## 2. Acceptance criteria
- Effective value resolution returns organisation → global → default with the correct source.
- An invalid numbering format (no `{SEQ}`, unknown token) → 400.
- A user with `config.setting.configure` but not `config.setting.configure-global` can change organisation values only.
- A change is visible through gRPC/`ISettingsProvider` on the next read (cache evicted) and appears in the audit trail with previous and new values.
- A definition marked sensitive is rejected at registration.

## CLAUDE **Important**
- Claude **must** show the execution task plans before directly modifying the existing code for any changes
- Never store secrets, connection strings or infrastructure configuration in the Configuration Service
- Services read business settings only through `ISettingsProvider`; they never query the Configuration database directly
