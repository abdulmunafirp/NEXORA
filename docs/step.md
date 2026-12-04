# NEXORA — Running the Application Locally (step by step)

| Item | Value |
|---|---|
| Purpose | Short step-by-step guide to set up and run NEXORA on a developer machine |
| Full reference | `docs/implementation/Local_Development_Setup.md` |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

Run every command in **PowerShell**, starting from the repository root (`D:\YOA`).

If the machine is already set up, skip to **Part B**. Part A is only needed on a new machine or after a reset.

---

## Part A — First-time setup (once per machine)

### Step 1 – Check the tools

```powershell
dotnet --version   # must be 10.x
node --version
npm --version
```

PostgreSQL 18 and RabbitMQ (binaries only) must be installed. Garnet (the Redis server) is installed automatically in step A4.

### Step 2 – Create the PostgreSQL roles and databases

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-postgres.ps1
```

The script asks once for the `postgres` admin password. It creates `nexora_sample`, `nexora_identity`, `nexora_useradmin`, `nexora_audit` and `nexora_config`.

### Step 3 – Create the login signing keys

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\setup-jwt-keys.ps1
```

### Step 4 – Start the message broker and the cache

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-redis.ps1
```

### Step 5 – Write the connection strings and secrets

```powershell
powershell -ExecutionPolicy Bypass -File tools\local-dev\configure-secrets.ps1
```

### Step 6 – Install the frontend packages and build the backend

```powershell
cd App; npm install; cd ..
dotnet build Api\Nexora.slnx
```

---

## Part B — Running the application (every time)

### Step 1 – Start RabbitMQ and Redis

```powershell
cd D:\YOA
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\start-redis.ps1
```

### Step 2 – Start the services

Start each service in its own terminal window, in this order. Wait until each one prints `Now listening on…` before you start the next. Identity must be first, because its message queues have to exist before User Administration sends its first user events.

| Terminal | Command (run from `D:\YOA\Api`) | Port |
|---|---|---|
| 1 | `dotnet run --project src\Services\Identity\Nexora.Identity.Api` | 7111 |
| 2 | `dotnet run --project src\Services\Audit\Nexora.Audit.Api` | 7131 |
| 3 | `dotnet run --project src\Services\UserAdmin\Nexora.UserAdmin.Api` | 7121 / 7122 |
| 4 | `dotnet run --project src\Services\Sample\Nexora.Sample.Api` | 7101 / 7102 |
| 5 | `dotnet run --project src\Services\Configuration\Nexora.Configuration.Api` | 7141 / 7142 |
| 6 | `dotnet run --project src\Gateway\Nexora.Gateway` | 17000 |

### Step 3 – Start the frontend (terminal 7)

```powershell
cd D:\YOA\App
npm run dev
```

### Step 4 – Open the app

Go to <http://localhost:7001>.

### Step 5 – Sign in

- Username: `admin`. Pwd: 'Nexoradm@123'
- Password: open `%LOCALAPPDATA%\Nexora\local-dev\credentials.json` yourself and use the value of `BootstrapAdminPassword`. Do not paste the password anywhere else.
- On a brand-new database there is no `BootstrapAdminPassword` yet. Sign in with `IdentityBootstrapAdminPassword` from the same file; the app then asks you to choose a new password.

### Step 6 – Use the app

Everything is under **Administration**:

- Organisations
- Users, including the **Data access** tab
- Roles
- Audit log
- Settings
- Menu configuration

The organisation switcher is in the header, and **My profile** is in the user menu at the top right.

---

## Stopping

1. Press `Ctrl+C` in each service terminal and in the frontend terminal.
2. Stop the broker and the cache:

```powershell
cd D:\YOA
powershell -ExecutionPolicy Bypass -File tools\local-dev\stop-rabbitmq.ps1
powershell -ExecutionPolicy Bypass -File tools\local-dev\stop-redis.ps1
```

---

## Good to know

- **Lighthouse Nexus is not affected.** NEXORA's RabbitMQ runs on port 5673 with its own node. Lighthouse keeps ports 5671, 25672 and 4369.
- **Automated tests:** `tests\runtime\Invoke-RuntimeTests.ps1` starts and stops its own copies of the services. Stop the services you started by hand first, or their ports will be in use.
- **Troubleshooting:**
  - A service does not start: check that Part B step 1 ran and that Part A step 5 was done once.
  - The login page reports an error: make sure Identity, User Administration and the gateway are all running.
