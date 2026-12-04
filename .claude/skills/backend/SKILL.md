---
name: backend
description: Backend engineering standards for architecture, coding, security, performance, testing, deployment, and documentation. Use when user prompt for 'backend code','create backend','back-end code','create back-end','generate backend code','generate back-end code','develop backend code','develop back-end code','backend application' and 'back-end application'.
license: Complete terms in LICENSE.txt
---

# Backend Engineering Standards

## Architecture

Use **Clean or Layered Architecture**

Layers

- API / Presentation
- Application / Service
- Domain / Business
- Infrastructure / Persistence

Rules

- Business logic only in **Application/Domain**
- API handles **request/response orchestration only**
- Infrastructure handles **DB, external APIs, file systems**
- Maintain **loose coupling**
- Follow **RESTful API principles**

---

## Coding Standards

General

- Clear meaningful naming
- Follow language naming conventions
- Avoid magic strings / hardcoded values
- Follow **DRY**
- Follow **Single Responsibility Principle**
- Prefer **readable, maintainable code**

Data

- Do **not expose database entities**
- Use **DTOs / response models**

Code Structure

- Controllers / Routes
- Services
- Repositories
- Models / DTOs

Async

- Use **async for I/O operations**
- Avoid **blocking operations**
- Prefer **async database access**

Validation

- **Never trust client input**
- Validate all requests
- Use framework validation when available
- Reject invalid inputs with proper errors
- Prevent:
  - SQL Injection
  - XSS
  - Command Injection

API Response Format

{
"success": true,
"statusCode": 200,
"data": {},
"message": "Operation successful",
"errors": []
}

Error Handling

- Use **global/centralized error handling**
- Avoid repeated try/catch in controllers
- Log errors
- Do **not expose internal details**

---

## Security

Authentication

- JWT / OAuth2 / Session tokens
- Validate token expiration
- Use secure signing keys
- Store secrets securely

Authorization

- Use **role-based or policy-based authorization**
- Protect sensitive endpoints
- Do **not rely on frontend authorization**

Secure Headers

- Content-Security-Policy
- X-Content-Type-Options
- X-Frame-Options
- Referrer-Policy
- Strict-Transport-Security

Data Protection

- Use **HTTPS**
- Encrypt sensitive data when required
- Never log:
  - passwords
  - tokens
  - secret keys

OWASP Compliance

- OWASP Top 10
- OWASP API Security Top 10
- Follow framework/vendor secure coding practices

---

## Performance

- Use pagination for large datasets
- Avoid **N+1 queries**
- Use proper database indexing
- Apply caching where appropriate
- Avoid unnecessary data loading

---

## Testing

- Unit tests for business logic
- Integration tests for APIs
- Target **≥80% code coverage**

---

## Deployment

Applications must support

- Docker containerization
- Environment-based configuration
- Secure secret management

Rules

- Never hardcode secrets
- Use environment variables or secret managers

---

## Documentation

- Provide API documentation
- Prefer **OpenAPI / Swagger**
- Document all endpoints
- Include sample request/response

---

## Post-Generation Verification

Claude **must**

- Run build verification
- Ensure no compile/runtime errors
- Fix detected issues
- Generate **production-quality** code

---

## Restrictions

Claude **must NOT**

- Put business logic in controllers
- Access DB directly from API layer
- Hardcode credentials/secrets
- Use blocking DB calls when async exists
- Expose internal system details in API responses
