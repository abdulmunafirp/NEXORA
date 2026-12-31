This file defines **project-specific UI/UX rules** for this repository.
Claude must follow these requirement rules when generating or modifying ui code in this project.

# 1. UI/UX Design Standards

- The application must resemble a professionally designed enterprise product, not an AI-generated prototype.
- UI must follow modern SaaS design principles with clean layout, strong hierarchy, and consistent spacing.
- Avoid overly flashy, inconsistent, or template-like designs.

## Typography

- Font Family (Mandatory): Primary: 'Inter Variable', sans-serif (self-hosted via @fontsource-variable/inter)
- Font Usage Rules: Headings: 600–700 weight, Body text: 400–500 weight, Maintain clear typographic hierarchy (H1 → H6 → body → caption)
- Avoid mixing multiple font families.

## Color System

- Use a minimal and professional color palette:
- Primary color: client navy `#000916` (hover `#1f3358`); navigation on light neutral `#eceff3`
- Secondary color: subtle neutral grey scale (canvas `#f4f6f9`, borders `#e3e8ef`, text `#1b2533` / `#5b6778`)
- Accent color: limited and purposeful usage; status colours only (success `#2e7d4f`, warning `#b7791f`, error `#b42318`)
- Design tokens are defined once in `App/src/shared/theme/theme.ts` (Ant Design) and `App/src/styles/index.css` (Tailwind); do not hardcode colours in components
- Ensure WCAG contrast compliance for readability.

**Critical:** Avoid: Neon colors, Random gradients, Over-saturated palettes

## Layout & Spacing

- Follow consistent spacing system (8px grid).
- Avoid cluttered UI or cramped layouts.

**Critical:** Use: Adequate padding (16px–24px), Clear section separation, Proper alignment and whitespace

## Components & Styling

- **Must use** Ant Design components as base, enhanced with Tailwind CSS (layout and spacing utilities).
- Custom styling **should**: Be minimal and purposeful, Not override Ant Design behavior unnecessarily
- Use: Rounded corners (8px; 6px–10px max), Soft shadows (not heavy drop shadows)

## Visual Elements

- Images and icons **must**: Be high-quality and relevant, Follow consistent style (flat / minimal / outline)
- Avoid: Generic stock images that look artificial, Irrelevant illustrations
- Use icons from @ant-design/icons only (outlined style).

## Interaction & UX

- **Must** ensure: Clear hover, focus, and active states, Smooth transitions (150–250ms)
- Maintain predictable UX patterns aligned with enterprise apps.

## Responsiveness

- UI **must** be fully responsive: Desktop-first but mobile-compatible
- Use Tailwind CSS responsive utilities (sm, md, lg, xl).

## Anti-AI Design Constraints (Critical)

**Critical:** UI must NOT: 
- Look like a template or auto-generated layout
- Use inconsistent spacing or typography
- Mix too many colors or styles
- Include placeholder-like content in final UI