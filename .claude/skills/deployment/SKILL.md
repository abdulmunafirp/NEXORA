---
name: deploymenty
description: A standardized skill for defining and executing application deployment strategies across different environments. This skill helps teams plan, automate, and manage deployments with clarity and consistency, covering build pipelines, environment configuration, versioning, and release workflows.
license: Complete terms in LICENSE.txt
---

# Deployment Environment

Deployment Method (decision D7): **Docker is the final production deployment** (Docker Compose for now; images stay compatible with OpenShift-compatible Kubernetes).
**Local development runs without Docker**, on native services started by `tools/local-dev/` (see `docs/implementation/Local_Development_Setup.md`).

## Local development (native services)

- PostgreSQL: existing local service; NEXORA uses its own `nexora` role and `nexora_*` databases (create-only setup)
- RabbitMQ: a separate NEXORA node (`nexora@localhost`, AMQP 127.0.0.1:5673, management 15673, private epmd 4370) started from the installed binaries; never modify or restart other brokers on the machine
- Redis protocol: Garnet on 127.0.0.1:6379 with a password
- Gateway: http://localhost:17000 locally (7000 is reserved by HTTP.sys on the build machine)
- Never modify, stop or reuse the ports of services that NEXORA did not start (the build machine also hosts Lighthouse Nexus)
- Local secrets: `%LOCALAPPDATA%\Nexora\local-dev\credentials.json` and .NET user secrets (written by `configure-secrets.ps1`), `App/.env.local` for the frontend

Configuration Rules:

- Use environment variables
- Do not hardcode secrets
- Use appsettings for configuration
- Non-secret defaults live in `appsettings.json` / `appsettings.{Environment}.json` (backend) and `App/.env` (frontend build-time defaults)
- Secrets (database, RabbitMQ and Redis passwords, signing keys) come only from environment variables, `deploy/.env` (container stack, never committed) or user secrets for `dotnet run`
- Connection strings use the standard names `ConnectionStrings__Database`, `ConnectionStrings__RabbitMq`, `ConnectionStrings__Redis`
- The frontend image reads `NEXORA_API_BASE_URL` at container start (runtime config); the same image is promoted across environments
- Behind a reverse proxy (OpenShift router, ingress controller, load balancer) enable forwarded headers on the gateway so per-client rate limiting and logs see the real client IP: `ForwardedHeaders__Enabled=true` plus the proxy's addresses only, e.g. `ForwardedHeaders__KnownNetworks__0=10.128.0.0/14` (router/ingress pod network) or `ForwardedHeaders__KnownProxies__0=<lb-ip>`; `ForwardedHeaders__ForwardLimit` = number of trusted proxy hops (default 1). Never trust `0.0.0.0/0`: any client could then spoof its IP. Enabling without a trusted proxy fails at startup. Docker published ports (Compose) do not add `X-Forwarded-For`, so keep it disabled there

## Layout

- `deploy/docker-compose.yml`: container stack for the production path (PostgreSQL, RabbitMQ, Redis, OpenTelemetry Collector, Jaeger, services, gateway, frontend)
- `deploy/.env.example`: template for container secrets; copy to `deploy/.env`
- `tools/local-dev/`: native local development scripts (PostgreSQL setup, RabbitMQ and Garnet start/stop, user-secrets configuration)
- `deploy/postgres/init/`: creates one database per service (`NEXORA_DATABASES`)
- `deploy/otel-collector/config.yaml`: telemetry pipeline
- Each service: `Dockerfile` next to its `*.Api` project (build context `Api/`); frontend: `App/Dockerfile` (build context `App/`)

## CLAUDE **Important**
- Every new service gets: its own Dockerfile (multi-stage, non-root user, `EXPOSE 8080` for HTTP and `8081` for gRPC), its own database added to `NEXORA_DATABASES`, its own Compose service, its own Gateway routes (`ocelot.Development.json` and `ocelot.Docker.json`) and a CI image build entry
- Containers listen on 8080 (HTTP) and 8081 (gRPC) internally; host ports are mapped in Compose only
- Database migrations and seed data run automatically at service startup; never run them manually in a deployment step
- Expose `/health/live` and `/health/ready`; Compose and future orchestrators use them for liveness and readiness
- Images must run as non-root and under an arbitrary UID (OpenShift compatibility)
- Pin base image versions; never use `latest`
