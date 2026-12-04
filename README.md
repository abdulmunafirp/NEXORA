# Vanilla Templates

A reusable project scaffolding repository maintained by **NEXORA**. It provides a standardized set of configuration files, skill guides, and document templates that every new project should copy and fill in before development begins. Claude Code uses this structure to enforce consistent architecture, coding, and deployment standards across all projects.

---

## Repository Structure

```
Vanilla Templates/
├── CLAUDE.md
├── README.md
├── .claude/
│   └── skills/
│       ├── architecture/
│       │   └── SKILL.md
│       ├── backend/
│       │   └── SKILL.md
│       ├── frontend/
│       │   ├── SKILL.md
│       │   └── Baseline.md
│       └── deployment/
│           └── SKILL.md
├── docs/
│   ├── reference/
│   ├── requirements/
│   │   └── BaseWorkflow.md
│   └── sprints/
│       └── Feature_Name.md
└── prompts/
    └── Feature_Name_Prompt.md
```

---

## File & Folder Descriptions

### `CLAUDE.md`
The primary instruction file for Claude Code. It defines the project name, type, architecture style, and which skill guides Claude must follow for each task category (backend, frontend, deployment). **This file must be filled in for every project before any code generation begins.** Placeholders like `<Project_Name>` must all be replaced with real values.

**Fill in:**
- Project name, type, and architecture
- Author email (`<Project_Name>@nexora.com`)
- Any additional Claude rules specific to the project

---

### `.claude/skills/`
Contains skill guide files loaded by Claude Code to enforce engineering standards. These files are **not edited per feature** — they define global, reusable rules. Update them only when a platform-wide standard changes.

| File | Purpose |
|---|---|
| `architecture/SKILL.md` | Defines the full technology stack — backend language/framework, frontend framework, database, port numbers, and database migration rules. Fill in once per project. |
| `backend/SKILL.md` | Enforces backend coding standards: Clean/Layered Architecture, REST conventions, security (OWASP), async patterns, DTO usage, error handling, and test coverage requirements (≥80%). |
| `frontend/SKILL.md` | Enforces frontend standards: domain-based structure, layered architecture (Presentation → Application → Service → Data), state management, routing, security (XSS/CSRF/OWASP), and test coverage (≥80%). |
| `frontend/Baseline.md` | Defines project-specific UI/UX rules: typography, color system, layout & spacing, component styling, visual elements, interaction/UX patterns, responsiveness, and anti-AI design constraints. Fill in once per project. |
| `deployment/SKILL.md` | Defines deployment method (Docker, IIS, etc.), environment variable rules, and secret management rules. Fill in once per project. |

---

### `docs/`
All project documentation lives here. Claude reads this folder to understand business context before generating or modifying code.

#### `docs/reference/`
Stores client-provided assets such as **logos, brand guidelines, and design references**. If a client logo is available, place it here. Claude will source the logo from this folder when generating UI. If no logo is provided, Claude generates one based on the project requirements document.

#### `docs/requirements/`
Contains business rule documents that apply **across the entire application**. Claude reads these before any code generation to ensure business logic is correctly implemented.

| File | Purpose |
|---|---|
| `BaseWorkflow.md` | Describes the core business flows and general rules that must be respected in all generated code. Fill in with the project's end-to-end process flows and any cross-cutting business constraints. |

#### `docs/sprints/`
Contains feature-level requirement files, one file per feature or sprint. Claude reads the relevant file before implementing a feature.

| File | Purpose |
|---|---|
| `Feature_Name.md` | Template for a single feature specification. Rename this file to the actual feature name (e.g., `UserManagement.md`). Fill in the major feature sections, sub-features, key entities, workflows, business rules, and table designs. |

**Naming convention:** Use `PascalCase` for feature file names (e.g., `OrderManagement.md`, `ReportExport.md`).

---

### `prompts/`
Contains ready-to-use prompt templates that instruct Claude to implement features. Copy the relevant template and paste it into Claude Code after filling in the feature name.

| File | Purpose |
|---|---|
| `Feature_Name_Prompt.md` | Two-line prompt templates — one for backend-only generation and one for frontend generation that respects the backend. Replace `<Feature_Name>` with the actual sprint file name before use. |

---

## Placeholder Reference

Every template file contains `<placeholder>` values that must be replaced before development begins. The tables below list every placeholder grouped by file, with a concrete example for each.

> **Rule:** Replace every `<…>` token before running any code generation prompt. Leaving a placeholder in place causes Claude to treat the literal string as a real value, producing incorrect file names, emails, table names, and copyright headers.

---

### `CLAUDE.md`

| Placeholder | What to Put | Example |
|---|---|---|
| `<Project_Name>` | Short PascalCase project name — also used in the author email and copyright | `Gravience Management System` |
| `<e.g., REST API, SPA, Microservices>` | Application delivery style | `REST API, SPA, Microservices` |
| `<e.g., Clean Architecture, Layered, Hexagonal>` | Structural pattern used across all layers | `Clean Architecture` |
| `<Purpose_Of_Project_In_Short_Description>` | 1–2 sentences describing what the system does | `The system should be able to track the entire life cycle of a gravience from submission till closure.` |
| `<Add_Additional_Ponits_If_Required>` | Extra project-specific Claude rules — remove the line entirely if none | `Enforce multi-tenant data isolation on every database query.` |
| `<Add_Or_Remove_Ponits_If_Required>` | Add extra rules or delete the line — used in the "Must Do / Must Not Do" and "Important" sections | `Never generate seeder scripts for production data.` |

---

### `.claude/skills/architecture/SKILL.md`

**Backend**

| Placeholder | What to Put | Example |
|---|---|---|
| `<Language_Name>` | Backend programming language | `C#` |
| `<Framework>` | Backend web framework and version | `ASP.NET Core 8` |
| `<Port_Number>` | API listening port | `5000` |
| `<Test_Framework>` | Unit/integration test library | `xUnit` |
| `<Architecture_Pattern>` | Layer pattern for the backend | `Clean Architecture` |
| `<Authentication_Pattern>` | Auth mechanism | `JWT Bearer` |
| `<Logging_Framework>` | Logging library | `Serilog` |
| `<Root_Folder_Name>` | Backend root folder name | `API` |

**Frontend**

| Placeholder | What to Put | Example |
|---|---|---|
| `<Language_Name>` | Frontend language | `TypeScript` |
| `<Framework>` | Frontend UI framework and version | `React 18` |
| `<Port_Number>` | Dev server port | `5001` |
| `<CSS_Framework>` | CSS utility or component library | `Tailwind CSS` |
| `<Build_Tool>` | Bundler / build tool | `Vite` |
| `<Root_Folder_Name>` | Frontend root folder name | `App` |

**Database**

| Placeholder | What to Put | Example |
|---|---|---|
| `<Database_Name>` | Database engine and version | `MySQL` |
| `<Add_Or_Remove_Ponits_If_Required>` | Extra database rules, or remove the line | `All migrations must be reviewed before running on staging.` |

---

### `.claude/skills/frontend/Baseline.md`

| Placeholder | What to Put | Example |
|---|---|---|
| `<Template_Name>` | UI component library or design system used as the base | `Ant Design` |
| `<CSS_Framework_Name>` | CSS framework layered on top of the component library | `Tailwind CSS` |
| `<Icon_Package>` | Icon library (only this package should be used) | `@ant-design/icons` |

---

### `.claude/skills/deployment/SKILL.md`

| Placeholder | What to Put | Example |
|---|---|---|
| `<Add_Or_Remove_Ponits_If_Required>` | Deployment-specific rules, or remove the line | `Use Docker multi-stage builds to minimize image size.` |

---

### `docs/requirements/BaseWorkflow.md`

| Placeholder | What to Put | Example |
|---|---|---|
| `<Add_General_Ponits_If_Required>` | Cross-cutting business rules that apply to the whole application, or remove the line | `All monetary values must be stored in USD and displayed with two decimal places.` |

---

### `docs/sprints/Feature_Name.md`

Rename this file to the actual feature name (e.g., `UserManagement.md`) before filling it in.

| Placeholder | What to Put | Example |
|---|---|---|
| `<Feature_Name>` | Feature name — matches the file name | `UserManagement` |
| `<Major_Feature_Name>` | Top-level feature grouping heading | `User Management` |
| `<Sub_Features_1>`, `<Sub_Features_2>` | Sub-feature heading | `Create User`, `Edit User` |
| `<Sub_Feature_Overview_In_Short_Description>` | One sentence describing the sub-feature | `Allows administrators to register new users with role assignments.` |
| `<Describe_Entities_Level_Information_Here>` | Entity/model facts for this sub-feature | `A User has an email, role (Admin/Viewer), and an active flag.` |
| `<Describe_Feature_Specific_Business_Rules_Here>` | Business rules scoped to this feature | `Email must be unique. Deactivated users cannot log in.` |
| `<Table_Name>` | Database table name | `Users` |
| `<Field_Name>` | Column name | `Email` |
| `<Purpose_Of_The_Field>` | Column description | `Unique login identifier` |
| `<Data_Type>` | SQL data type | `VARCHAR(255)` |
| `<Yes_Or_No>` | Whether the column is nullable | `No` |
| `<Reference_Table>` | Foreign key target table, or leave blank | `Roles` |

---

### `prompts/Feature_Name_Prompt.md`

| Placeholder | What to Put | Example |
|---|---|---|
| `<Feature_Name>` | Must match the sprint file name exactly | `UserManagement` |

---

## How to Use This Repository for a New Project

1. **Copy the entire repository** into the new project root.
2. **Fill in `CLAUDE.md`** — replace all `<placeholder>` values with project-specific information.
3. **Fill in `.claude/skills/architecture/SKILL.md`** — specify the exact tech stack (language, framework, database, ports).
4. **Fill in `.claude/skills/deployment/SKILL.md`** — specify the deployment method and environment.
5. **Add the client logo** to `docs/reference/` if available.
6. **Fill in `docs/requirements/BaseWorkflow.md`** with the core business flows.
7. **For each feature or sprint:**
   - Duplicate `docs/sprints/Feature_Name.md` and rename it to the feature name.
   - Fill in all sections (entities, workflow, business rules, table design).
8. **To generate code**, copy the matching prompt from `prompts/Feature_Name_Prompt.md`, replace the feature name placeholder, and submit it to Claude Code.

---

## Guidelines for Going Forward

### Adding a New Feature
- Always create a new file under `docs/sprints/` for each feature — do not reuse or overwrite existing sprint files.
- The sprint file must be complete before asking Claude to generate code. Incomplete specs produce incomplete code.

### Updating Business Rules
- Global rules belong in `docs/requirements/BaseWorkflow.md`.
- Feature-specific rules belong in the relevant `docs/sprints/<Feature>.md` file.
- Never duplicate rules across both locations.

### Updating Skill Guides
- The `backend/SKILL.md` and `frontend/SKILL.md` files define **platform-wide standards** and should rarely change.
- `architecture/SKILL.md` and `deployment/SKILL.md` are **project-specific** and must be filled in once per project.
- Changes to skill guides apply to all future code generation in that project.

### Naming Conventions
| Artifact | Convention |
|---|---|
| Sprint files | `PascalCase` (e.g., `UserManagement.md`) |
| Prompt files | Match the sprint file name |
| Author email | `<ProjectName>@nexora.com` |
| Copyright | NEXORA — current calendar year |

### Claude Code Constraints (from `CLAUDE.md`)
Claude is configured to:
- Always verify builds have no errors before completing a task
- Include necessary test cases in all generated code
- Show execution plan before modifying existing code (per sprint file rule)

Claude will **not**:
- Bypass architecture layers
- Hardcode configuration values
- Ignore validation rules
- Mix backend and frontend rules unless implementing an integration feature

---