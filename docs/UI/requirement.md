# NEXORA – Microsoft Teams Inspired Layout Changes Only

Redesign ONLY the overall frontend application layout of NEXORA, following the navigation and workspace layout patterns of Microsoft Teams.

## 1. Scope – Layout Only

This task is strictly limited to:
- Application layout.
- Primary navigation.
- Secondary navigation (MUST Follow expand ui @docs/UI/reference/navigator_expand_ui.jpeg, MUST Follow collapse ui @docs/UI/reference/navigator_collapse_ui.jpeg).
- Module navigation.
- Grouped menu navigation.
- Workspace arrangement.
- Horizontal tab placement.
- Responsive layout positioning.

Do not redesign individual page components or existing business screens.

## 2. Required Layout Structure

Implement the following Microsoft Teams-inspired structure:

### A. Landing Page / Public Page

- NEXORA logo.
- Use static content and image.
- MUST use this UI with background image: @docs/UI/reference/application_landing_page.jpeg

### B. Login Page

- NEXORA logo.
- MUST use this UI: @docs/UI/reference/login_page.jpeg

### C. Top Application Header

- NEXORA logo.
- Global search.
- Notifications.
- User profile.

### D. Primary Navigation Rail
- Fixed vertical toolbar on the left.
- Display only modules accessible to the logged-in user.
- Minimal icons and labels.
- Light neutral background.
- Subtle active module indicator.
- Consistent width and alignment.

### E. Secondary Navigation Panel
- Open when a module is selected.
- Display logically grouped menus.
- Expandable and collapsible menu groups.
- Highlight selected menu.
- Scroll independently when necessary.

### F. Main Workspace
- Display the selected menu group.
- Breadcrumb navigation.
- Page heading.
- Existing page content.
- Horizontal tabs for related pages.

### G. Dashboard Page

- MUST use this UI: @docs/UI/reference/dashboard_ui.jpeg

Follow Microsoft Teams' navigation hierarchy and workspace arrangement.

## 3. Tab Layout

Place related existing pages into a horizontal tab navigation pattern.

For example:

Customer Management:
Customers | Customer Groups | Customer History | Segments

Tabs must navigate to the existing pages.

Do not create new pages or duplicate existing functionality.

## 4. Responsive Layout

Desktop:
- Fixed primary navigation rail.
- Expandable secondary panel.
- Main workspace.

Tablet:
- Compact navigation rail.
- Collapsible secondary panel.
- Responsive workspace.

Mobile:
- Compact header.
- Hamburger navigation.
- Slide-out navigation panel.
- Responsive tabs.
- Existing page content adapts to available width.

## 5. Preserve Existing UI

CRITICAL: Do not redesign existing individual pages.

Preserve:
- Existing forms.
- Existing tables.
- Existing buttons.
- Existing input fields.
- Existing colors and typography.
- Existing cards.
- Existing dialogs.
- Existing page-level components.
- Existing business workflows.

Only reposition and organize these existing components within the new application layout.

Do not add unnecessary buttons, icons, decorative elements, or visual components.

## 6. Permissions and Routing

- Reuse existing permission information.
- Display only authorized modules and menus.
- Preserve existing route definitions.
- Preserve direct URLs.
- Maintain browser back/forward navigation.
- Do not modify authentication or authorization logic.

## 7. Strict Restrictions

FRONTEND LAYOUT ONLY.

Do not modify:
- Backend code.
- Database.
- API endpoints or contracts.
- Business logic.
- Authentication.
- Authorization.
- Existing individual page designs.
- Existing functionality.

Do not introduce unnecessary dependencies.

## 8. Implementation

First inspect the existing frontend layout and navigation architecture.

Identify the existing application shell, module navigation, routes, permissions, and page components.

Prepare a mapping of the current layout to the proposed Microsoft Teams-inspired layout.

Then implement only the necessary layout-level changes.

Validate desktop, tablet, and mobile responsiveness.

Ensure all existing pages and functionalities continue to work exactly as before.

**Final Requirement: Change how NEXORA is structured and navigated, NOT how its individual business pages are designed.**