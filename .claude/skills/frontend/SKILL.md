---
name: frontend
description: Enforces frontend architecture, security, performance, testing and deployment standards when generating frontend code.
license: Complete terms in LICENSE.txt
---

Claude **must** follow ./Baseline.md the appropriate baseline ui guide when generating frontend.

# Frontend Engineering Standards

These rules MUST be followed when generating frontend applications.

---

# 1. Architecture Principles

Frontend systems must separate:

- Presentation (UI rendering)
- Business Logic
- Data Access
- Configuration

UI code must never be tightly coupled with backend communication.

## Core Rules

- Enable strict typing
- Every module/component/service/function must have **one responsibility**
- Maximum **30 lines per function**
- Prefer **reusable components** over duplication
- Applications must be **modular and domain-based**

Example domains:

- authentication
- users
- dashboard
- reports

Each domain should be independently maintainable.

---

# 2. Mandatory Function Pattern (Bouncer Pattern)

Every function must follow this order:

1. Validate input
2. Type validation
3. Business rule validation
4. Main logic

Rules:

- Validation always at the top
- Use **early return**
- Avoid nested if/else

---

# 3. Layered Frontend Architecture

Required architecture:

Presentation → Application → Service → Data

## Presentation Layer

Responsible for:

- UI rendering
- layout
- user interaction

Restrictions:

- No API calls
- No business logic

## Application Layer

Responsible for:

- UI state
- event handling
- workflow orchestration
- navigation logic
- form submissions

## Service Layer

Responsible for:

- API communication
- request/response mapping
- error handling

Rule:

UI must **never call APIs directly**.

## Data Layer

Responsible for:

- data models
- API response mapping
- caching strategies

---

# 4. Domain-Based Project Structure

Applications must be organized by **business domains**, not technical layers.

Example:

application
├ authentication
├ users
├ orders
└ reports

- Each domain contains:

module
├ components
├ services
├ models
├ validations
└ configuration


---

# 5. Component Architecture

## UI Components

Reusable UI elements such as:

- buttons
- modals
- tables
- inputs

Rules:

- must be reusable
- must not contain business logic

## Layout Components

Responsible for application layout.

Examples:

- header
- sidebar
- page layout

---

# 6. State Management

State types:

| Type | Example |
|-----|------|
| Local | form inputs |
| Application | user session |
| Server | API data |

Rules:

- shared state must be centralized
- local state remains inside components
- avoid unnecessary global state

---

# 7. API Communication

All API calls must pass through the **service layer**.

UI components must **never call APIs directly**.

---

# 8. Routing

Routing must be centralized.

Requirements:

- centralized route definitions
- role-based access support
- unauthorized route protection

---

# 9. Error Handling

Error handling must be centralized.

Error types:

| Type | Example |
|-----|------|
| Network | API failure |
| Validation | user input |
| Application | logic errors |

Rules:

- log all errors
- provide meaningful user feedback
- never expose sensitive information

---

# 10. Security Standards

Frontend must implement:

- XSS protection
- CSRF protection
- secure authentication handling
- secure API communication
- client-side input validation
- sensitive data protection
- dependency security
- secure build configuration
- Content Security Policy
- clickjacking protection
- UI security policies
- logging and monitoring

## OWASP Compliance

All frontend must comply with **OWASP Top 10**, including:

- XSS
- broken access control
- sensitive data exposure
- CSRF
- clickjacking
- CORS misuse awareness
- dependency vulnerabilities
- insecure third-party scripts
- DOM-based attacks
- secure build configuration

---

# 11. Performance

Frontend must follow performance best practices:

- lazy loading
- minimize re-renders
- reduce network requests
- implement caching
- optimize asset sizes

---

# 12. Responsiveness & Accessibility

UI must be:

- responsive
- mobile compatible
- readable with proper contrast
- accessible via keyboard navigation

---

# 13. Testing Standards

Testing must include:

| Type | Purpose |
|-----|------|
| Unit | components |
| Integration | feature workflows |
| End-to-end | user journeys |

Coverage requirements:

- Overall coverage: **80%**
- Statements: **80%**
- Branches: **80%**
- Functions: **80%**
- Lines: **80%**

Coverage must exist at:

- project level
- file level (where applicable)

Rules:

- generate coverage reports on every build
- display results in CI pipelines
- code reviews must verify coverage

---

# 14. Build & Deployment

Frontend must support automated pipelines including:

- linting
- build validation
- testing
- security checks

Deployment requirements:

- Docker containerization
- environment-based configuration

Rules:

- never hardcode secrets
- use environment variables

---

# 15. Documentation

Each project must include:

- architecture documentation
- module documentation
- setup instructions
- API integration guide

---

# 16. Forbidden Anti-Patterns

Avoid:

- tightly coupled components
- duplicated UI logic
- direct API calls from UI
- unnecessary complexity
- overengineering
- console.log in production (use logger)

---

# 17. Design Rules

- If a **Figma URL** is provided → follow it exactly
- If a **style guide** is provided → override default styling
- Do not invent UI styles beyond provided designs
- Styling should use **component-level inline styles**