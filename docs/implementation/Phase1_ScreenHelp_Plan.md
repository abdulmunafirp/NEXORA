# Phase 1 – contextual help for menu screens – execution plan

Source: user request 2026-11-21 (contextual Help icon on menu-based screens only). Procedure per checkpoint
(context.md §2): zip snapshot → change → frontend tsc/lint/build/rule check → complete runtime suite with
`-IncludeOutageTests` → checkpoint log → wait for the user's review. No unit tests (CLAUDE.md).

## 1. Scope

Menu-based screens = the navigation routes of `App/src/app/routes.json` (the menu may only point to these), without
the Overview dashboard:

| Route | Screen | Permission |
|---|---|---|
| `/administration/users` | Users | `admin.user.view` |
| `/administration/organizations` | Organisations | `admin.organization.view` |
| `/administration/roles` | Roles | `admin.role.view` |
| `/administration/audit-log` | Audit log | `audit.record.view` |
| `/administration/settings` | Settings | `config.setting.view` |
| `/administration/menu` | Menu configuration | `admin.menu.configure` |

**No help icon** on: the app shell (header, side navigation, footer), shared components, the Overview dashboard, and
non-menu pages (My profile, Access denied, Sign in, Change password).

## 2. Design

- **Content** – one typed file per screen in `App/src/domains/help/content/` (`usersHelp.ts`, …), all with the same
  structure (`ScreenHelp`): purpose; who can use it (permissions); features and actions; how-to tasks (numbered
  steps); related business workflows; reports, insights and analysis; tips; related screens. Plain data, no logic –
  easy to review and extend.
- **Registry** – `App/src/domains/help/helpRegistry.ts` maps each menu route to its content. The page asks the registry
  by its own route; no route = no icon.
- **Presentation** – `ScreenHelpButton` (question-mark icon with tooltip "Help for this screen") next to the page
  title; it opens `ScreenHelpDrawer` (right side, `useDrawerSize`, full width on phones) that renders every screen's
  content with the same layout: sections with headings, collapsible how-to tasks, links to related screens. Pages
  pass the button to `PageHeader` through a generic `titleExtra` slot; `PageHeader` itself stays help-agnostic.
- **Maintainability guard** – `tests/frontend/Check-FrontendRules.ps1` fails when a navigation route (except `/`) has
  no registry entry, or the registry names a route that is not a navigation route. Adding a menu screen therefore
  forces its help content.
- **Accessibility** – the icon is a real button with an accessible name; the drawer is keyboard-navigable (antd).

## 3. Checkpoints

- **C1** Help domain (model, registry, button, drawer), content for the six screens, icon on the six pages, rule check
  extension.
- **C2** Docs: `context.md` convention, `docs/phase1_chk.md` new section, how to add help for a new screen.

## 4. Decisions

| # | Topic | Decision |
|---|---|---|
| HELP-1 | Presentation | **Right-side drawer** (user, 2026-11-21): full width on phones, sections with collapsible how-to tasks and links to related screens. |

## 5. Checkpoint log

| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-21 | **Done, awaiting review.** Snapshot `YOA-pre-HELP-C1-20261121-132508.zip`. New domain `App/src/domains/help/`: `models/helpModels.ts` (`ScreenHelp`: summary, purpose, permissions, features, how-to tasks, workflows, reports/insights, tips, related screens), `content/` (users, organisations, roles, audit log, settings, menu configuration – checked against the screens' labels, permissions and rules), `helpRegistry.ts` (route → content), `components/ScreenHelpButton.tsx` (question-mark icon, finds the help of the current route, renders nothing elsewhere) and `ScreenHelpDrawer.tsx` (right-side drawer, full width on phones, same sections for every screen, collapsible tasks, related-screen links that close the drawer). `PageHeader` got a generic `titleExtra` slot; the six menu pages pass `<ScreenHelpButton />`. `Check-FrontendRules.ps1` now fails when a menu route has no help or no icon, the registry names a non-menu route, or the dashboard / a shell-only page shows the icon (negative test: all three cases detected). Verified in the real app (headless Edge, signed in as admin): no icon on Overview; icons on Users and Roles; drawer "Help: Users" with all eight sections; related link navigates and closes; phone width full-screen drawer. Frontend tsc, lint, build, rule check clean; runtime **154/154 incl. outage tests**. |
| C2 | – | – |
