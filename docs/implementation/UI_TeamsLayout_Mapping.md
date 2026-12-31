# Teams-inspired application layout – mapping

Source: `docs/UI/requirement.md` and `docs/UI/reference/`. Frontend layout only: no change to the backend, routes,
permissions, sign-in logic or business pages (the dashboard is rearranged as required by §2.G).

| Item | Value |
|---|---|
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## 1. Current layout → new layout

| Before | Now | Code (`App/src`) |
|---|---|---|
| Unauthenticated `/` → sign-in | `/` shows the public homepage; signing out also leads there; deep links and expired sessions still go to sign-in | `domains/home`, `domains/landing/components/PublicLanding.tsx` |
| Sign-in card over a photo | Split page: product panel and form (also used by the password and first-time setup pages) | `domains/authentication/components/AuthPageLayout.tsx` |
| Header with page title | No header, by request: logo, name and organisation at the top of the sidebar, user at its bottom, notifications in the footer; phones keep a header with menu button and organisation | `shared/layout/AppHeader.tsx` |
| Global search | Page search opened from the sidebar or with Ctrl+K | `shared/layout/search` |
| Dark side menu, all modules in one tree | One sidebar after `docs/UI/reference/leftnavigator.png`: modules as labelled sections with their groups, System Settings and Audit Log at the bottom; expanded by default, can be collapsed to module icons that list the groups in a popup. The server's "Overview" is shown as "Dashboard" | `shared/layout/sidebar` |
| – | Tabs (pages of the current group) above the page; no breadcrumb, by request | `shared/layout/WorkspaceNavigation.tsx` |
| Phone drawer with the menu tree | Phone drawer with the sidebar | `shared/layout/MobileNavigation.tsx` |

## 2. Rules

- The server menu (`GET /api/v1/me/permissions`) still decides which modules and pages are shown, their titles, order
  and icons. `shared/layout/navigation/menuGroups.ts` only assigns pages to a group; one group = one row of tabs.
- No heading for a single entry, by request: a module with one group shows only that group, and a group with one page is
  shown under the page's name.
- The first three sections with a heading start open, the others closed; the section of the current page is opened.
- A page missing from `menuGroups.ts` appears in a group named after its module. Groups an administrator creates in the
  menu configuration are kept.
- The dashboard lists shortcuts to existing reports. The module a page was opened from is kept in the browser history
  state, so back and forward restore it; a direct URL opens the page in the module that owns it.
- From 768 px: sidebar and workspace. Phone (< 768 px): the sidebar is a drawer.

## 3. Public homepage

Visitors without a session see `domains/home` at `/`: a full-screen page of its own in the look of the Modern theme's menu
(`shared/layout/aura`, whose styles, rings and measures it shares; the menu itself is unchanged). Six jewellery categories on the
orbit; choosing one changes the photo behind the page (a list on phones and tablets); the next one follows by itself after 5 seconds
(`ROTATION_MS`). Top right: Collections,
Contacts (`/#contacts`), About (`/#about`) and Sign In (`/login`). Contacts is a white page
with a wide photo, after page 5 of `docs/UI/reference/YOA.pdf`; below it the studio's details on the left and a message form on the right.
No API receives public messages: the form opens the visitor's email program with the message (`services/contactMail.ts`). About is a white page after page 7 of the brand guide: centred text above a wide picture,
followed by mission, vision and founder (texts from yoajewel.com/about-us); it is longer than the screen and scrolls. The three pages lie below each other: one turn of the mouse wheel,
a swipe or an arrow key slides to the next one (`hooks/usePageScroll.ts`, `SLIDE_MS`), dots at the right edge show the position. With
the system's animations switched off, the pages fade with a short movement instead. Content: `domains/home/models/homeContent.ts`; styles:
`styles/publicHome.css`; photos: from yoajewel.com, in `public/branding/home`. The contact
details are `VITE_CONTACT_PHONE`, `VITE_CONTACT_EMAIL` and `VITE_CONTACT_ADDRESS` in `App/.env`.

### Earlier landing page (no longer shown)

Copy of the reference with the client logo (`docs/UI/logo-owl.png`); the client name and the text below it are `VITE_APP_NAME` and `VITE_APP_TAGLINE` in `App/.env`, the copyright stays NEXORA. All text, prices, ratings, icons and buttons are static; only Sign In is a
control (opens `/login`). Content: `domains/landing/models/landingContent.ts`. Sizes follow the reference's 1344 × 756 px
(`.reference-scale` in `styles/index.css`). Self-hosted fonts: Inter (also on the sign-in pages) and Playfair Display.

## 4. Sign-in page

Copy of `login_page.jpeg` (`domains/authentication/pages/LoginPage.tsx`). Username, password, Forgot password and Sign In
work with the unchanged sign-in logic. Microsoft and Google sign-in, Support and Create an
account only announce the next version when clicked. Remember me asks the server for a longer
session (`IdentityAndAuthentication.md` §1.5); nothing is kept in browser storage. Static: the policy texts. The language is a dropdown with the only language, English (US). By request the first field is
"Login Name" with a person icon (reference: "Work Email", envelope) and neither field has a placeholder.
The left panel replaces the reference by request: one photo and the brand line of the client's guide (`YOA.pdf`), navy, gold and cream.

## 5. Reference elements not shown

| Element | Reason |
|---|---|
| Revenue by category, New transaction, Export on the dashboard | Not in the dashboard API / no such dashboard action |

Images in `App/public/branding` (`landing-*.jpg`) are cut from the landing reference; `login-photo.webp` is
a photo of the client's brand guide. All can be replaced without a rebuild.

## Themes

The user menu offers two themes; sign-in and public pages always keep their own look.

- **Classic**: the layout described above.
- **Modern** (navigation of `docs/UI/reference/sample.jpg`; colours, fonts, pattern, drawings and photos of the
  client's brand guide `docs/UI/reference/YOA.pdf`, exported to `App/public/branding/yoa-*`). A header replaces the sidebar; its menu button (or
  Alt+M) opens the Aura Orbit navigation with the user's own modules, below 992 px as a list. Code:
  `shared/layout/aura`; sizes, images and texts: `orbitMenuData.ts`; colours: `styles/modern.css` and
  `shared/theme/modernTheme.ts`.
- Chart colours follow the theme: `CHART_PALETTES` in `shared/theme/theme.ts`, the same values as `--chart-1..3` in
  `styles/index.css` and `styles/modern.css`.
- The choice lasts until the page is reloaded: browser storage is not allowed and there is no user-preference API.
