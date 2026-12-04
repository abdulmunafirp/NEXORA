# Enterprise Resource Planning (ERP) Platform
## Project Context, Business Workflow, Architecture & Development Guidelines

**Document Purpose:** This document provides the foundational business, functional, architectural, and technical context for the ERP application. All AI-assisted development activities must consider these guidelines before proposing or implementing changes.

**Application Name:** To be finalized  
**Application Type:** Enterprise Resource Planning (ERP)  
**Architecture:** Modular Microservices Architecture  
**Primary Objective:** Integrated Enterprise Business Management

---

# 1. Application Overview

## 1.1 Purpose of the Application

The application is a comprehensive, modular, enterprise-grade Enterprise Resource Planning (ERP) platform designed to centralize and streamline the business operations of organizations.

The primary objective is to provide a unified platform through which organizations can manage their financial, accounting, operational, administrative, and business processes.

The application follows a modular architecture where individual business functions operate as independent modules while sharing common enterprise services and infrastructure.

The system must support organizations of different sizes and business domains. It should be sufficiently flexible to accommodate different business models, accounting requirements, organizational structures, and operational workflows.

The platform should be designed for long-term expansion without requiring fundamental architectural changes whenever a new business module is introduced.

## 1.2 Core Objectives

1. Provide centralized management of enterprise business operations.
2. Maintain a reliable and consistent financial accounting system.
3. Support double-entry bookkeeping and enterprise-level financial management.
4. Provide centralized user administration and access control.
5. Support configurable business workflows and transaction authorization.
6. Enable seamless integration between different business modules.
7. Support modular development, deployment, and future expansion.
8. Provide comprehensive financial, operational, and management reporting.
9. Maintain auditability and traceability of business transactions.
10. Support multiple organizations and business entities where required.
11. Provide a scalable architecture suitable for enterprise deployments.

---

# 2. Application Modules

The application will be developed incrementally. Initially, the focus will be on the following three modules.

## 2.1 User Administration Module

This module manages users, roles, permissions, organizational access, and authorization policies.

Primary responsibilities:

- User creation and management.
- User activation and deactivation.
- Role creation and management.
- Permission definition and assignment.
- User-to-role mapping.
- Role-to-permission mapping.
- Organization and branch-level access control.
- Authentication and identity management.
- Password policies and account security.
- User access auditing.
- Login history and security monitoring.

The User Administration module acts as a common security foundation for all other business modules.

All modules must follow the centralized authorization policies established by this module.

## 2.2 Accounts Module

The Accounts module is the financial backbone of the ERP application.

It must support enterprise-level financial accounting based on the double-entry bookkeeping system.

Primary responsibilities:

- Chart of Accounts management.
- Account group management.
- General Ledger management.
- Journal entry management.
- Voucher management.
- Accounts Receivable.
- Accounts Payable.
- Cash and Bank management.
- Customer and supplier account management.
- Financial period management.
- Opening balance management.
- Trial Balance.
- Profit and Loss Statement.
- Balance Sheet.
- Cash Flow Statement.
- General Ledger reports.
- Financial year closing.
- Financial audit trail.

### Accounting Design Principles

The accounting engine must follow these principles:

1. Every financial transaction must maintain double-entry accounting.
2. Total debits must equal total credits for every posted journal.
3. Financial transactions must be associated with the appropriate organization and financial period.
4. Posted financial transactions must not be silently modified or deleted.
5. Corrections must be performed through appropriate reversal or adjustment transactions.
6. Every financial posting must maintain a reference to its originating business transaction.
7. The accounting engine must be independent of individual operational modules.

### Chart of Accounts

The Chart of Accounts must support a hierarchical structure with multiple levels of account groups and ledger accounts.

Account classification should be based on standard accounting principles.

The fundamental account classifications are:

- Assets
- Liabilities
- Equity
- Income
- Expenses

The system must distinguish between:

- Account type.
- Account group.
- Ledger account.
- Normal balance.
- Financial statement classification.

Account hierarchy and financial reporting classification must be designed independently enough to support flexible enterprise reporting.

Trial Balance and financial statements must be generated based on ledger balances, account classifications, and accounting rules rather than relying on hardcoded account positions.

### Automatic Accounting and Accounting Events

Other business modules must be able to generate accounting transactions automatically.

Examples:

- Sales invoice posting.
- Purchase invoice posting.
- Customer advance receipt.
- Supplier advance payment.
- Inventory receipt.
- Inventory issue.
- Stock valuation adjustment.
- Payroll posting.
- Fixed asset depreciation.

These activities should generate accounting events.

An accounting event represents a business occurrence that requires one or more financial postings.

The Accounts module must provide a centralized accounting engine that processes these events and generates the corresponding debit and credit entries.

**Important design principle:**

Accounting event definitions should be centrally maintained, while the mapping between accounting events and ledger accounts should be configurable.

For example, a customer advance receipt may generate the following accounting entries:

- Debit: Cash/Bank Account.
- Credit: Customer Advance Liability Account.

The actual ledger accounts must be determined through the organization's accounting configuration rather than hardcoded into individual business modules.

## 2.3 Reporting Module

The Reporting module provides financial and operational reporting capabilities.

Initial reporting requirements:

- Trial Balance.
- Profit and Loss Statement.
- Balance Sheet.
- Cash Flow Statement.
- General Ledger.
- Account Ledger.
- Journal Register.
- Voucher Register.
- Accounts Receivable reports.
- Accounts Payable reports.
- Financial transaction summaries.

Future reporting requirements:

- Inventory reports.
- Sales reports.
- Purchase reports.
- Payroll reports.
- Manufacturing reports.
- Management dashboards.
- Business performance reports.

The Reporting module should retrieve information from appropriate services without directly accessing another microservice's internal database.

Reports must respect the user's organization, branch, and data-access permissions.

---

# 3. Future Business Modules

The architecture must allow additional business modules to be introduced without redesigning the existing core platform.

The following modules are planned for future implementation.

## 3.1 Inventory Management

- Item and product master management.
- Item categories.
- Warehouses and storage locations.
- Stock receipts and issues.
- Stock transfers.
- Stock adjustments.
- Inventory valuation.
- Batch and serial number tracking.
- Perpetual inventory accounting.

## 3.2 Purchasing

- Supplier management.
- Purchase requisitions.
- Purchase orders.
- Goods receipt notes.
- Purchase invoices.
- Purchase returns.
- Supplier advances.
- Purchase approvals.

## 3.3 Sales

- Customer management.
- Quotations.
- Sales orders.
- Delivery notes.
- Sales invoices.
- Sales returns.
- Customer receipts.
- Customer advances.
- Sales approvals.

## 3.4 Payroll

- Employee management.
- Salary structures.
- Payroll processing.
- Salary deductions.
- Allowances.
- Statutory deductions.
- Payroll accounting integration.

## 3.5 Manufacturing

- Bill of Materials.
- Production planning.
- Material consumption.
- Work orders.
- Production execution.
- Finished goods receipts.
- Production costing.
- Manufacturing accounting integration.

---

# 4. Application Architecture

## 4.1 Architectural Approach

The application will follow a modular microservices architecture.

Each major business capability should be implemented as an independent service or group of closely related services.

The architecture must support:

- Independent service development.
- Independent service deployment.
- Independent service scaling.
- Well-defined service boundaries.
- Controlled communication between services.
- Independent database ownership.
- Extensibility through new business modules.

The architecture should avoid creating a tightly coupled monolithic application distributed across multiple services.

## 4.2 Core Infrastructure Services

The following infrastructure services are expected to support the application.

| Service | Responsibility |
|---|---|
| API Gateway | Central entry point for client requests |
| Identity Service | Authentication and identity management |
| User Administration Service | Users, roles and permissions |
| Accounting Configuration Service | Configuring COA, Configuration mappings etc |
| Accounting Engine Service | Financial accounting engine |
| Reporting Service | Centralized Financial and operational reporting |
| Notification Service | Email and application notifications |
| Audit Service | Audit trail and activity tracking |
| Configuration Service | Centralized configuration management |
| Document Service | Centralized file management |
| Workflow Service | Centralized application workflow management |
| Payment Integration Service | Centralized payment management |

Additional services may be introduced as the application evolves.

## 4.3 Service Communication

The application should support two primary communication patterns.

### Synchronous Communication

Used when a service needs an immediate response from another service.

Examples:

- Retrieving user information.
- Validating permissions.
- Retrieving account master information.
- Validating business configuration.

HTTP-based REST APIs should be considered the default approach.

gRPC may be considered for internal service-to-service communication where strongly typed contracts and performance are important.

### Asynchronous Communication

Used when services need to communicate without requiring the originating service to wait for the receiving service to complete its processing.

RabbitMQ is the planned message broker.

Examples:

- Sales invoice posted.
- Purchase invoice posted.
- Inventory transaction completed.
- Payroll processed.
- Accounting event generated.
- Notification requested.

Messages should be based on clearly defined contracts and versioned appropriately.

Services should not depend on the internal implementation details of other services.

### Important Messaging Principles

- Use asynchronous messaging for business events and background processing.
- Distinguish commands from events.
- Implement idempotent message consumers.
- Handle failed messages and retries.
- Consider the transactional outbox pattern for reliable event publishing.
- Avoid duplicate financial postings.
- Maintain traceability through correlation IDs.
- Do not assume that message delivery guarantees exactly-once processing.

## 4.4 Redis Cache

Redis may be used as a distributed caching infrastructure.

Potential use cases:

- Frequently accessed master data.
- User session-related information.
- Permission and authorization caching.
- Application configuration caching.
- Frequently requested reference data.

Redis must not become the primary source of truth for financial transactions or accounting balances.

Appropriate cache invalidation and expiration policies must be implemented.

## 4.5 Database Architecture

Each microservice should own its database or its logically isolated data store.

A service must not directly access another service's internal database.

Cross-service data requirements should be fulfilled through APIs, events, or purpose-built read models.

Financial data must maintain appropriate transaction integrity and auditability.

---

# 5. Authentication, Authorization and Permission Workflow

This is one of the most important areas of the application.

The security architecture must be centralized, consistent, and enforceable across all business modules.

## 5.1 Authentication vs Authorization

Authentication and authorization must be treated as separate concepts.

**Authentication:** Determines who the user is.

**Authorization:** Determines what the authenticated user is allowed to do.

A successful login does not automatically provide permission to access all application functions.

Every protected operation must be authorized.

## 5.2 Proposed Role-Based Access Control (RBAC)

The application should follow a Role-Based Access Control model.

The primary relationships are:

- Users are assigned roles.
- Roles are assigned permissions.
- Permissions determine the operations users can perform.

Conceptually:

User → Role → Permission → Application Resource

Example:

A user may be assigned the Accountant role.

The Accountant role may have permissions to:

- View ledger accounts.
- Create journal entries.
- Edit unposted journal entries.
- Submit journal entries for approval.
- View Trial Balance.

However, the same role may not have permission to:

- Approve their own journal entries.
- Delete posted transactions.
- Modify accounting configuration.
- Access payroll information.

## 5.3 Permission Granularity

Permissions should be defined at a sufficiently granular level.

The system should support permissions such as:

| Permission | Description |
|---|---|
| View | View information |
| Create | Create new records |
| Edit | Modify permitted records |
| Delete | Delete eligible records |
| Submit | Submit transactions for approval |
| Approve | Approve transactions |
| Reject | Reject transactions |
| Cancel | Cancel eligible transactions |
| Post | Post financial or operational transactions |
| Reverse | Reverse eligible posted transactions |
| Export | Export information |
| Print | Print documents |
| Configure | Modify application configuration |

The above permissions are examples. Each module should define the actual permission set required for its business operations.

Permissions must be associated with application resources such as modules, menus, screens, APIs, and business operations.

## 5.4 Proposed Permission Hierarchy

The application should support a hierarchical permission structure.

Example:

Application
- Administration
  - User Management
    - View Users
    - Create User
    - Edit User
    - Deactivate User
  - Role Management
    - View Roles
    - Create Role
    - Assign Permissions
- Accounts
  - Chart of Accounts
    - View Account Groups
    - Create Account Group
    - Edit Account Group
    - View Ledger Accounts
    - Create Ledger Account
  - Journal Management
    - Create Journal
    - Edit Journal
    - Submit Journal
    - Approve Journal
    - Post Journal
  - Financial Reports
    - Trial Balance
    - Profit and Loss
    - Balance Sheet

The hierarchy should be configurable through application administration rather than requiring code changes for every new menu or screen.

## 5.5 Authorization Workflow

The following workflow should be followed when a user accesses the application.

1. User enters login credentials.
2. Identity Service validates the credentials.
3. An authentication token is issued.
4. The client application uses the token for subsequent requests.
5. The API Gateway validates the token.
6. The requested service identifies the authenticated user.
7. The service evaluates the required permission.
8. The service evaluates applicable organization, branch, and data-access restrictions.
9. If authorization succeeds, the operation is executed.
10. If authorization fails, access is denied and the attempt may be audited.

Authorization must be enforced on the server side.

Hiding a menu or disabling a button in the frontend is not sufficient security.

## 5.6 Data-Level Authorization

The application must support data access restrictions beyond menu-level permissions.

Examples:

- Organization-level access.
- Branch-level access.
- Department-level access.
- Warehouse-level access.
- Own-record access.
- Assigned-record access.

For example, a user may have permission to view sales invoices but may only be allowed to view invoices belonging to an assigned branch.

Permission to access a particular operation must not automatically grant access to all underlying business records.

## 5.7 Transaction Authorization and Approval Workflow

Business permissions and transaction approval must be treated separately.

A user may have permission to create a transaction but may not have permission to approve or post it.

Example journal workflow:

Draft → Submitted → Under Approval → Approved → Posted

Possible alternative transitions:

- Submitted → Rejected
- Draft → Cancelled
- Approved → Posted
- Posted → Reversed through a separate reversal process

The workflow must support configurable approval rules where appropriate.

Approval policies may consider:

- Transaction type.
- Transaction amount.
- Organization.
- Branch.
- User role.
- Approval level.
- Financial period.

The system should support segregation of duties.

For example, a user who creates a financial transaction should not automatically be allowed to approve the same transaction when the applicable policy requires independent approval.

Posted financial transactions must not be edited or deleted directly.

---

# 6. Accounting Integration Across Modules

The Accounts module must function as a centralized financial accounting engine.

Operational modules should not implement their own independent general ledger accounting engines.

Instead, they should generate business events that are processed by the Accounts module.

## 6.1 Accounting Integration Flow

Example: Sales Invoice

1. Sales module creates a sales invoice.
2. The invoice undergoes applicable validation and approval.
3. The invoice is posted.
4. The Sales module generates a Sales Invoice Posted event.
5. The event is published through RabbitMQ.
6. The Accounts module receives the event.
7. The Accounts module identifies the corresponding accounting event configuration.
8. The system resolves the appropriate ledger account mappings.
9. The accounting engine generates debit and credit entries.
10. The accounting transaction is validated.
11. The journal is posted according to the configured accounting policy.
12. The accounting reference is made available to the originating business transaction.

Example accounting entry:

| Account | Debit | Credit |
|---|---:|---:|
| Customer Receivable | 1,000 | - |
| Sales Revenue | - | 1,000 |

The actual accounting treatment must depend on the applicable business configuration, taxes, discounts, and other accounting rules.

## 6.2 Accounting Event Configuration

Accounting events should be defined centrally.

Examples:

- SALES_INVOICE_POSTED
- SALES_RETURN_POSTED
- CUSTOMER_ADVANCE_RECEIVED
- PURCHASE_INVOICE_POSTED
- SUPPLIER_ADVANCE_PAID
- STOCK_RECEIPT_POSTED
- STOCK_ISSUE_POSTED
- PAYROLL_PROCESSED

Each event should have an associated accounting mapping configuration.

The mapping should identify the debit and credit ledger accounts or the rules needed to resolve them.

The mapping may depend on:

- Organization.
- Branch.
- Transaction type.
- Item category.
- Customer or supplier category.
- Warehouse.
- Tax configuration.
- Other relevant business dimensions.

The application must avoid hardcoding ledger account IDs inside individual business modules.

## 6.3 Reliability of Financial Integration

Financial integration requires particular care.

The system must address:

- Duplicate message delivery.
- Message processing failures.
- Database transaction consistency.
- Missing accounting mappings.
- Invalid financial periods.
- Unbalanced journal entries.
- Reprocessing of failed transactions.
- Reconciliation between operational and accounting records.

A transaction must not generate duplicate financial postings when a message is delivered more than once.

---

# 7. Multi-Organization and Enterprise Support

The platform should be designed with multi-organization capabilities in mind.

Potential organizational structures include:

- Enterprise.
- Legal Entity.
- Company.
- Business Unit.
- Branch.
- Department.
- Warehouse.

The actual hierarchy should be configurable according to business requirements.

Financial transactions must be associated with the appropriate organization and accounting context.

The architecture should consider future support for:

- Multiple companies.
- Multiple branches.
- Multiple currencies.
- Multiple financial years.
- Multiple financial periods.
- Intercompany transactions.
- Consolidated financial reporting.

Organization-level data isolation must be enforced consistently.

---

# 8. Audit and Traceability

Auditability is a fundamental requirement.

The system should maintain appropriate audit information for critical business operations.

Examples:

- User login and logout.
- User creation and modification.
- Role and permission changes.
- Master data modifications.
- Financial transaction creation.
- Transaction approval and rejection.
- Transaction posting.
- Transaction reversal.
- Configuration changes.

Audit records should capture, where applicable:

- User ID.
- Organization ID.
- Operation.
- Entity or transaction reference.
- Previous value.
- New value.
- Timestamp.
- Source or correlation reference.

Audit records must be protected against unauthorized modification.

Financial audit history must remain traceable throughout the lifecycle of a transaction.

---
# 9. Development and Implementation Strategy

The application should be developed incrementally.

The proposed development sequence is:

### Phase 1 – Foundation

- Solution and repository structure.
- Common infrastructure.
- Identity and authentication.
- User Administration.
- Role and permission management.
- Organization management.
- Audit infrastructure.

### Phase 2 – Accounting Foundation

- Chart of Accounts.
- Account group hierarchy.
- Ledger accounts.
- Financial years and periods.
- Journal management.
- Voucher management.
- General Ledger.
- Trial Balance.
- Financial statement generation.

### Phase 3 – Reporting

- Financial reports.
- Reporting APIs.
- Reporting permissions.
- Export and printing.
- Management dashboards.

### Phase 4 – Operational Modules

- Inventory.
- Purchasing.
- Sales.
- Customer and supplier management.
- Automatic accounting integration.

### Phase 5 – Advanced Enterprise Modules

- Payroll.
- Manufacturing.
- Fixed assets.
- Advanced costing.
- Intercompany accounting.
- Consolidated financial reporting.
- Advanced workflow and approval management.

The implementation sequence may be adjusted based on business priorities.

---

# 10. Instructions for Claude

Claude must treat this document as the primary source of business and architectural context for the application.

Before making code changes or proposing architectural modifications, consider the following guidelines.

## 10.1 Understand the Business Context First

Do not approach the application as a collection of unrelated CRUD screens.

Understand the business purpose of the functionality being implemented.

For example, creating a ledger account is not merely inserting a record into a database. It affects account classification, financial reporting, accounting mappings, and potentially other business modules.

Always consider the wider business impact.

## 10.2 Preserve Architectural Consistency

Before introducing a new service, component, or library:

- Understand the existing architecture.
- Identify the appropriate service boundary.
- Check whether an existing service already provides the required functionality.
- Avoid unnecessary duplication.
- Consider future module integration.

Do not introduce architectural complexity without a valid business or technical reason.

## 10.3 Respect the Authorization Model

All new modules and features must consider:

- Authentication.
- Role-based authorization.
- Permission requirements.
- Organization and branch restrictions.
- Data-level authorization.
- Transaction approval requirements.

Never assume that authenticated users are authorized to perform every operation.

Never rely solely on frontend permission checks.

## 10.4 Preserve Accounting Integrity

Any feature that creates or modifies financial information must consider its accounting implications.

Always verify:

- Debit and credit balancing.
- Account classification.
- Financial period validity.
- Transaction posting status.
- Approval requirements.
- Audit trail.
- Duplicate posting prevention.
- Reversal and correction procedures.

Do not introduce financial posting logic directly into operational modules when the centralized Accounts engine should handle it.

## 10.5 Prefer Configurable Business Rules

Avoid hardcoding business-specific values, ledger mappings, approval rules, and organizational settings.

Prefer configurable mechanisms wherever business flexibility is required.

However, do not make fundamental accounting rules configurable in ways that compromise accounting correctness.

## 10.6 Do Not Make Unapproved Architectural Assumptions

This document establishes the overall direction but does not define every technical implementation detail.

Some areas will require further design decisions.

When a requirement is unclear:

1. Review the existing implementation.
2. Identify the missing business or technical requirement.
3. Explain the available approaches.
4. Recommend the approach most appropriate for an enterprise-grade ERP.
5. Identify the implications of the proposed approach.
6. Seek clarification before implementing changes that materially affect the architecture or business rules.

Do not silently introduce assumptions that could affect financial correctness, security, or data integrity.

## 10.7 Maintain Documentation

For significant features and architectural changes, maintain appropriate documentation.

This should include:

- Business requirements.
- Technical design.
- Database design.
- API contracts.
- Permission requirements.
- Business workflows.
- Integration requirements.
- Deployment considerations.

Update this document or the relevant supporting documentation when established architectural decisions change.

---

# 11. Important Architectural Principles – Summary

The following principles should guide all major design and implementation decisions.

1. **Modularity:** Every business module should have a clearly defined responsibility.
2. **Extensibility:** New modules must be introduced without fundamental redesign.
3. **Centralized Accounting:** The Accounts module is the authoritative financial accounting engine.
4. **Double-Entry Accounting:** Every posted financial journal must maintain debit-credit equality.
5. **Centralized Security:** Authentication and authorization must follow a consistent application-wide model.
6. **Granular Permissions:** Permissions must support both functional and data-level restrictions.
7. **Configurable Workflows:** Approval and business processes should support configuration where appropriate.
8. **Loose Coupling:** Microservices should communicate through well-defined APIs and messaging contracts.
9. **Data Ownership:** Each microservice owns its data and controls access to it.
10. **Reliability:** Financial integrations must be reliable, traceable, and idempotent.
11. **Auditability:** Critical business and financial operations must be traceable.
12. **Scalability:** The system should support enterprise-level workloads and future expansion.
13. **Portability:** The application should support container-based deployments and OpenShift compatibility.
14. **Maintainability:** All implementations should follow established software engineering practices.
15. **Financial Integrity:** No architectural or technical shortcut should compromise the correctness of financial information.

---

# 12. Final Project Vision

The ultimate goal is to develop a comprehensive enterprise management ecosystem in which all business functions operate through a unified platform.

The Accounts module will provide the central financial foundation, while operational modules such as Inventory, Purchasing, Sales, Payroll, and Manufacturing will manage their respective business processes and integrate with the centralized accounting engine.

The User Administration module will provide consistent identity, permission, and authorization management across the entire platform.

The Reporting module will provide consolidated visibility into the organization's financial and operational performance.

The system should evolve into a flexible, scalable, configurable, and extensible ERP platform suitable for organizations across different industries.

**Core Vision: One Integrated Platform. Multiple Business Modules. Centralized Control. Unified Financial Management.**