This file defines **project-specific development rules, architecture decisions, and technology stack** for this repository.
Claude must follow these instructions when generating or modifying code in this project.

# 1. Project Overview

**Project Name:** NEXORA
**Project Type:** Microservices
**Architecture:** Clean Architecture 

**Purpose:**  
- The application is an Enterprise Resource Planning (ERP) System designed to centralize and streamline an organization's business operations through an integrated, modular, and scalable platform. It provides comprehensive capabilities for financial and accounting management, user administration, access control, and financial reporting, with the flexibility to incorporate additional business modules such as inventory, purchasing, sales, payroll, and manufacturing. Built on a microservices architecture, the application aims to ensure modularity, extensibility, reliability, and seamless integration across all business functions.

# 2. Platform Standards & Technical Baseline (Mandatory)

Technical stack → Follow **architecture/SKILL.md**

# 3. AI Development Workflow (Mandatory)

Claude **must** follow the appropriate skill guide depending on the task type.

Backend tasks → Follow **backend/SKILL.md**  
Frontend tasks → Follow **frontend/SKILL.md**

Do not mix backend and frontend rules unless implementing integration features.

# 4. Business Context (Mandatory)

All business logic context generation **must** follow: @docs/requirements

This file defines:

- Core business rules that needs to be followed
- Critical process flows

# 5. Feature Development Workflow (Mandatory)

When implementing a new feature:

- **Must** check feature requirements in @docs/sprints

# 6. Deployment Standards & Operational Guidelines

Deployment Strategy → Follow **deployment/SKILL.md**

# 7. Instructions for Claude

Claude **must** Do:

- Verify that the application has no build errors
- Ensure that the necessary test cases are included

Claude **must NOT** Do:

- Bypass architecture layers
- Hardcode configuration values
- Ignore validation rules

# 8. Important

- Copyright information **must reference NEXORA** and use the **current calendar year**.
- Author information **must be set as `admin@nexroa.com`** in all package/configuration metadata.
- Client logo **must be sourced from @doc/reference**.
- If a client logo is not provided, refer the existing content in the **Project Requirement** and create a Client logo according to it.
- **MUST NOT** implement unit testcases in both frontend and backend