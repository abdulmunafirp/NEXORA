# Login page redesign – execution plan

Source: user request 2026-11-21, visual reference `docs/Login.png`. Procedure (context.md §2): zip snapshot → change →
frontend tsc/lint/build/rule check → browser check (headless Edge, desktop / tablet / phone) → complete runtime suite
→ checkpoint log → wait for the user's review. No unit tests (CLAUDE.md).

## 1. Reference → NEXORA

| Reference element | NEXORA implementation |
|---|---|
| Soft light background, large rounded split card with shadow | `bg-canvas` page with a subtle light gradient; card = white surface, theme radius ×2, soft shadow; max width ~1080 px |
| Left brand panel: navy, building photo, gold curve | `sidebarGradient` (the navigation's brand gradient) with an inline SVG skyline in translucent white lines (no external image – CSP `img-src 'self' data:`); the curved divider in translucent white over a brand-blue edge (no gold: not in the palette) |
| Monogram + "Nexora" wordmark + gold underline | The application's `BrandMark` style (white rounded square with the initial) enlarged, `appConfig.appName` wordmark in Roboto semibold with the existing letter spacing; underline bar in light brand tint |
| Tagline "Smarter Solutions. Greater Possibilities." | Same text, Roboto light, white 85 % |
| Three feature badges | `SafetyCertificateOutlined` Secure & reliable, `ThunderboltOutlined` Fast performance, `ApartmentOutlined` Built for your business – white icons, dividers |
| "Welcome Back!" + subtitle + accent bar | antd `Typography.Title` level 2 "Welcome back", secondary text "Sign in to continue to NEXORA", short brand-colour bar |
| Large inputs with icons, placeholders, show/hide password | antd `Input` / `Input.Password` size large with the existing icons and placeholders; accessible names kept (`aria-label`) |
| Sign In button with arrow | antd primary button (global brand gradient), size large, `ArrowRightOutlined` at the end |
| Footer with info icon | `InfoCircleOutlined` + "© year NEXORA. All rights reserved." |
| Remember me, Forgot password, "or" + Sign in with Windows | **Not shown** – they do not exist in NEXORA: an external/Windows sign-in is excluded by decision D1 (forms login only); remember-me and self-service reset would be new authentication features, not a redesign. |

The forced password change page uses the same layout (`AuthPageLayout`), so both public pages stay consistent.
Functionality unchanged: `useLoginForm`, validations, the generic failure message, session-expired notice,
rate-limit message, redirect to the forced change and to the return URL.

## 2. Responsive
- Desktop (≥ lg): split card, brand panel ~46 %.
- Tablet (md–lg): split card, narrower brand panel (no feature badges text wrapping issues: badges stack 3 columns).
- Phone (< md): brand panel hidden; compact brand header (mark + name) above a full-width form card.

## 3. Checkpoint log
| Checkpoint | Date | Result |
|---|---|---|
| C1 | 2026-11-21 | **Done, awaiting review (runtime suite pending).** Snapshot `YOA-pre-LOGIN-C1-20261121-140552.zip`. `AuthPageLayout` rebuilt as the split card (light gradient page, white card with large radius and soft shadow, footer with info icon and copyright); new `AuthBrandPanel` (navigation brand gradient, monogram + wordmark + accent bar, tagline, three feature badges, curved edge) and `AuthSkylineArt` (inline SVG skyline, no image file); `LoginPage`: "Welcome back" / "Sign in to continue to NEXORA", large inputs with icons and placeholders (accessible names kept), Sign in with arrow, notices with proper spacing. Not shown: Remember me, Forgot password, Sign in with Windows (do not exist; Windows/external sign-in excluded by D1). `useLoginForm`, validations and messages unchanged. Browser check (headless Edge against the running dev stack): desktop 1440×900 and 1280×720, tablet 834×1112, phone 390×844 – no horizontal scroll, brand panel hidden on phones; empty submit → both field messages; wrong password → "Invalid username or password."; valid sign-in → `/`; forced change-password page uses the same layout. Frontend tsc, lint, build, rule check clean. **Runtime suite not run:** the user's stack (started elevated at 14:02) holds the service ports; the suite needs them free. Backend unchanged since the last 154/154 run. |
| C2 | 2026-11-23 | **Done, awaiting review.** User request: layout after `docs/sample-login.jpeg`, background `docs/reference/background.jpeg` (copied to `App/public/branding/login-background.jpeg`, replaceable per client without a rebuild). Snapshot `YOA-pre-LoginUI-20261123-085101.zip`. `AuthPageLayout`: full-page photo, navy rail with the gold monogram, brand panel (gold serif monogram + name, tagline "Smarter • Simpler • Stronger", description; desktop only), white form card on the right with serif "Welcome Back" / "Sign in to your NEXORA account" and a gold rule, copyright bottom right; phones and tablets show the card with a compact brand. Navy primary button and 56 px fields on the sign-in pages only (scoped `ConfigProvider` + `.auth-page` CSS variables); theme `brandColors.accent` (gold). `AuthSkylineArt` removed. The forced change-password page uses the same layout. Still not shown (do not exist, D1): Remember me, Forgot password, Sign in with Windows, Contact support. Frontend typecheck, lint, build, rule check clean; headless screenshot 1536×1024 compared with the sample. Backend unchanged. |
