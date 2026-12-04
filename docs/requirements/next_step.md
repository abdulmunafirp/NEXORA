# Task: Application-Wide Typography Audit and Standardization

## Objective

I will provide a Reference Application URL https://yoa.abinschandran.in/. Analyze the typography and font design system used throughout that application and apply a consistent, equivalent typography system across the entire Nexora Accounting Application.

The objective is to achieve the same professional look, readability, visual hierarchy, and typography consistency as the reference application.

## 1. Reference Application Analysis

First, inspect the provided Reference URL https://yoa.abinschandran.in/ and identify its typography specifications.

Analyze the following:

- Font family and font fallbacks.
- Font size for different UI elements.
- Font weight (Regular, Medium, Semibold, Bold).
- Font color and text contrast.
- Line height and letter spacing.
- Text alignment and text rendering.
- Typography hierarchy and consistency.

## 2. Identify Typography by UI Component

Examine how typography is used in different parts of the reference application.

Specifically analyze:

### Page Titles
- Main page headings.
- Page subtitles and descriptions.
- Section headings.

### Cards
- Card titles.
- Card values and statistics.
- Card descriptions and supporting text.
- Labels and metadata.

### Tables
- Table header text.
- Table data and row content.
- Column labels.
- Numeric values.
- Empty-state messages.
- Pagination text.

### Forms and Input Controls
- Field labels.
- Input text.
- Placeholder text.
- Dropdown options.
- Validation and error messages.
- Helper text.

### Navigation
- Sidebar menu labels.
- Submenu items.
- Top navigation text.
- Breadcrumbs.
- Tabs.

### Other UI Elements
- Buttons.
- Dialog and modal titles.
- Tooltips.
- Badges and status labels.
- Notifications.
- Filter controls.

## 3. Analyze the Existing Nexora Application

Before making any changes, inspect the existing Nexora frontend codebase.

Identify:

- Currently used font families.
- Existing font-size definitions.
- Font-weight configurations.
- Text color definitions.
- CSS variables and design tokens.
- Global styles and typography configurations.
- Component-specific typography overrides.
- Inconsistent or duplicated typography definitions.

Identify all screens and reusable components that require typography standardization.

## 4. Create a Unified Typography Design System

Based on the reference application, establish a centralized typography system for Nexora.

Define reusable design tokens for:

- Font family.
- Font sizes.
- Font weights.
- Line heights.
- Letter spacing.
- Text colors.
- Heading hierarchy.
- Body text hierarchy.
- Supporting text and metadata.

Use centralized CSS variables or the existing design-token architecture.

Do not introduce unnecessary font families or arbitrary font sizes.

## 5. Application-Wide Implementation

Apply the standardized typography consistently throughout the entire Nexora application.

Prioritize the following:

1. Page titles and section headings.
2. Table headers and table data.
3. Card titles and card values.
4. Form labels and input text.
5. Sidebar and navigation menus.
6. Buttons and action controls.
7. Dialogs, modals and notifications.
8. Reports and other application screens.

Ensure that all existing modules follow the same typography standards.

## 6. Important Implementation Guidelines

- Preserve the existing Nexora layout and component structure.
- Do not redesign the application.
- Do not change existing business logic or functionality.
- Do not modify API contracts or backend services.
- Do not change the existing color theme except where typography-specific text colors need alignment with the reference.
- Avoid unnecessary component rewrites.
- Prefer shared typography tokens over individual component-level overrides.
- Maintain responsive typography across desktop, tablet and mobile.
- Ensure readability and accessibility.
- Ensure numeric values, financial amounts, dates and accounting data remain easy to read.
- Avoid excessive font sizes or font weights.

## 7. Validation

After implementation:

- Verify that all major screens use the new typography system.
- Verify table headers and data consistency.
- Verify page titles and card titles.
- Check that no component retains unintended legacy font styles.
- Check for CSS conflicts and duplicated overrides.
- Ensure there are no layout regressions.
- Run the existing frontend build and relevant tests.

## 8. Final Deliverables

Provide:

1. Reference application's typography analysis.
2. Existing Nexora typography audit.
3. Final centralized typography design tokens.
4. List of modified files and components.
5. Summary of screens updated.
6. Build and test results.
7. Any remaining inconsistencies.

## Execution Rule

First complete the reference analysis and existing application audit. Then establish the typography design system and implement it across the application.

Do not make assumptions about the reference font family or font sizes. Inspect the actual rendered UI and available CSS styles wherever possible.

The final result should make Nexora look like a professionally designed enterprise accounting application with a consistent, clean and modern typography system.

**Reference Application URL:** [INSERT REFERENCE URL HERE]