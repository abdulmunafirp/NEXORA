---
name: architecture
description: A reusable, structured skill that defines the standard architecture stack for modern application development. This skill guides teams in selecting, organizing, and implementing frontend, backend, database, and infrastructure components based on project requirements.
license: Complete terms in LICENSE.txt
---

## Architectural Decisions (Mandatory)

Source: `docs/document.md`. These decisions are binding for all generated code.

| Area | Decision |
|------|----------|
| Architecture | Domain-oriented microservices (Clean Architecture) |
| External communication | REST APIs + asynchronous events |
| Internal service communication | gRPC |
| Message broker | RabbitMQ |
| Messaging framework | Wolverine |
| Transactional database | PostgreSQL |
| Database ownership | Database per service |
| In-memory data store | Redis |
| Authentication | Forms login + JWT bearer (ASP.NET Core, NEXORA Identity Service issues RS256 access tokens and rotating refresh tokens); no external identity provider, OIDC or OAuth login (D1 revised 2026-11-17) |
| Authorization | RBAC + permission policies + data-level access |
| Accounting integration | Event-driven centralized posting engine |
| Reporting | Separate read-optimized data store |
| Consistency | Eventual consistency across services; transactional consistency within each service |
| Reliable event publishing | Transactional Outbox Pattern |
| Event failure recovery | Retry + Dead Letter Queue |
| Deployment | Independently deployable containers |
| API documentation | OpenAPI |
| Distributed tracing & observability | OpenTelemetry |

### Rules derived from these decisions

- **Service boundaries:** Each microservice owns one business domain (bounded context). No service may read from or write to another service's database.
- **Communication:**
  - Client/edge-facing APIs are REST, documented with OpenAPI.
  - Synchronous service-to-service calls use gRPC (contracts defined in `.proto` files, versioned).
  - State changes that other services care about are published as integration events over RabbitMQ via Wolverine.
- **Consistency:** Use local ACID transactions inside a service. Cross-service workflows rely on events and eventual consistency (sagas/process managers where coordination is needed) — never distributed transactions.
- **Outbox:** Integration events **must** be persisted in the same transaction as the business data using Wolverine's transactional outbox; never publish directly to the broker inside a business transaction. Use the inbox for idempotent consumption.
- **Failure handling:** Configure retry policies (with backoff) on consumers; messages that exhaust retries go to a Dead Letter Queue. Consumers must be idempotent.
- **Accounting:** Business services do not write ledger entries directly. They publish domain events; the centralized posting engine consumes them and creates journal postings.
- **Reporting:** Reports are served from a separate read-optimized store populated by events/projections — not by querying transactional service databases.
- **Caching:** Use Redis for distributed caching, sessions/tokens where applicable, and short-lived shared state. Redis is never the system of record.
- **Security:** The API Gateway and every service validate the JWT bearer access token issued by the NEXORA Identity Service (issuer, audience, lifetime, RS256 signature with the configured public key). Authorization combines roles (role-based, roles → permissions), policy-based permission checks, and data-level filters (e.g., tenant/branch/ownership scoping).
- **Observability:** Every service emits traces, metrics, and logs through OpenTelemetry, propagating trace context across REST, gRPC, and RabbitMQ messages.
- **Deployment:** Each service is built as its own container image and must be deployable independently (own pipeline, own versioning, own configuration).

## Backend Stack

Language: C# (.NET) — implied by Wolverine
Framework: ASP.NET Core
API Port: 7000
Test Framework: msTest
Architecture: Domain-oriented microservices (Clean Architecture) 
Authentication Type: Forms login + JWT bearer (no OAuth 2.0 / OpenID Connect)
Authorization: RBAC + permission policies + data-level access
API Documentation: OpenAPI (Swagger)
External API Style: REST
Internal Service Communication: gRPC
Messaging Framework: Wolverine
Message Broker: RabbitMQ
Cache / In-memory Store: Redis
Observability: OpenTelemetry
Logging Framework: Serilog
Root Folder Name: Api

## Frontend Stack

Language: React 
Application Port: 7001
Framework: React + TypeScript
Style Sheet: Tailwind CSS
Build Tool: Vite
Report Library: PDFMake 
Root Folder Name: App

## Database

Database Type: PostgreSQL
Ownership: Database per service
Reporting Store: Separate read-optimized data store
Cache: Redis

## Deployment

Packaging: Containers (one image per service)
Strategy: Independently deployable services — see **deployment/SKILL.md**

## CLAUDE **Important**
- Create necessary seed data
- **Must** Automate migration in application start
- Incorporate the necessary database migration procedure and provide seed data whenever any new domains or entities are created, changed, or eliminated
- Migrations and seed data are scoped per service, against that service's own database only
- Every new service must include: OpenAPI docs, OpenTelemetry instrumentation, health checks, Wolverine outbox configuration, retry + DLQ policies, and a Dockerfile
