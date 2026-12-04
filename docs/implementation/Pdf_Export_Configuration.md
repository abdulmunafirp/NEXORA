# PDF export configuration (per client)

| Item | Value |
|---|---|
| Applies to | Every PDF the frontend produces (today: *Export as PDF* of all data tables – Users, Roles, Unit types, Audit log, Settings, own login history) |
| Configuration file | `App/public/config/pdf-settings.json` (served as `/config/pdf-settings.json`) |
| Images | `App/public/branding/` (served as `/branding/…`); source of record in `docs/reference/` |
| Code | `App/src/shared/pdf/` (generic), `App/src/shared/components/data-table/export/pdfWriter.ts` (table content) |
| Plan / decisions | `docs/implementation/Phase1_PdfExport_Plan.md` |
| Author | admin@nexroa.com |
| Copyright | © 2026 NEXORA |

## 1. Switching to another client

1. Put the client's images in `App/public/branding/` (PNG or JPEG; transparent PNG for the logo and the accent mark) and keep the originals in `docs/reference/`.
2. Edit `App/public/config/pdf-settings.json`: company details, image paths, page and header settings (section 2).
3. Reload the application in the browser. The file is read once per page load and always revalidated, so no rebuild and no code change is needed.

For a built bundle (`App/dist`) or a container, replace the same two files in the served folder (`/config/pdf-settings.json`, `/branding/*`), e.g. by mounting them as volumes. The Content Security Policy needs no change: the files are fetched from the application's own origin.

The file is validated field by field. A missing or wrong value is ignored (the default applies) and a warning is logged in the browser console; a missing or unreadable file falls back to the built-in default (no header band, the application name above the report, A4 landscape – the output before this feature). An export never fails because of the configuration.

## 2. File reference

```json
{
  "company": {
    "name": "YOA Jewel Designs Pvt Ltd",
    "logo": "/branding/logo.png",
    "addressLines": ["INKEL Limited Educity", "Oorakam, Melmuri (PO),", "Karathode, Panakkad,", "Malappuram, Kerala - 676519"],
    "phone": "+91 9207500 916",
    "email": "designs@yoajewel.com",
    "website": null,
    "taxId": { "label": "GSTIN", "value": "32AACCY0122C1Z6" },
    "extraLines": []
  },
  "page": { "size": "A4", "orientation": "landscape", "marginsMm": { "top": 11, "right": 11, "bottom": 14, "left": 11 } },
  "header": {
    "visible": true, "layout": "logo-left", "heightMm": 46,
    "backgroundColor": "#FBEDE0", "backgroundImage": "/branding/header-background.jpg", "accentImage": "/branding/header-accent.png",
    "logoWidthMm": 46, "detailsWidthMm": 72, "textColor": "#1B2533", "fontSize": 9,
    "show": { "name": true, "address": true, "contact": true, "taxId": true }
  },
  "footer": { "text": "© {year} {company}. All rights reserved.", "pageNumbers": true },
  "exports": {}
}
```

### company

| Field | Type | Rules | Default |
|---|---|---|---|
| `name` | text | 1–200 characters; header (when `show.name`), footer `{company}`, PDF author | `NEXORA` |
| `logo` | path or `null` | same-origin `/….png`, `/….jpg` or `/….jpeg` | `null` (no logo) |
| `addressLines` | list of text | up to 10 lines, 200 characters each | `[]` |
| `phone`, `email`, `website` | text or `null` | up to 200 characters; phone is printed as `Ph : …` | `null` |
| `taxId` | `{ "label", "value" }` or `null` | label ≤ 40, value ≤ 60 characters, e.g. GSTIN, TRN, VAT | `null` |
| `extraLines` | list of text | printed under the contact details (e.g. a licence number) | `[]` |

### page

| Field | Values | Default |
|---|---|---|
| `size` | `A4` (210 × 297 mm), `A5` (148 × 210 mm) | `A4` |
| `orientation` | `portrait`, `landscape` | `landscape` |
| `marginsMm.top` / `right` / `bottom` / `left` | 0–60 mm each (any subset) | 11 / 11 / 14 / 11 |

### header (first page only)

| Field | Values | Default |
|---|---|---|
| `visible` | `true`, `false` | `false` without a file |
| `layout` | `logo-left` (the reference: logo left, details right, tax id between), `logo-right` (mirrored), `centered` (logo on top, details in compact centred lines) | `logo-left` |
| `heightMm` | 10–120: height of the full-width band; page 1's content starts 6 mm below it | 24 |
| `backgroundColor` | `#RRGGBB` or `null` | `null` |
| `backgroundImage` | same-origin PNG/JPEG or `null`; scaled to cover the whole band | `null` |
| `accentImage` | same-origin PNG/JPEG or `null`; small mark (12 mm) in the corner opposite the logo | `null` |
| `logoWidthMm` | 5–120 (the logo keeps its proportions within the band) | 40 |
| `detailsWidthMm` | 30–200: width of the details column (at most half the page) | 80 |
| `textColor` | `#RRGGBB` | `#1B2533` |
| `fontSize` | 5–16 pt; reduced automatically when the details would not fit the band | 9 |
| `show.name` / `address` / `contact` / `taxId` | `true`, `false` | all `true` |

The tax id is centred in the gap between logo and details when it fits there; otherwise it is printed with the details.

### footer (every page)

| Field | Values | Default |
|---|---|---|
| `text` | text with the placeholders `{year}` and `{company}`; `""` = no text | `© {year} {company}. All rights reserved.` |
| `pageNumbers` | `true` (`Page x of y`), `false` | `true` |

### exports (per-export overrides)

`exports` maps an export key to `page`, `header` and/or `footer` values (same fields and rules as above, any subset). The key of a data-table export is its file name stem: `users`, `roles`, `unit-types`, `audit-log`, `settings`, `my-login-history` (see each table's `fileName`).

```json
"exports": {
  "audit-log": { "page": { "orientation": "landscape" } },
  "roles": { "page": { "size": "A5", "orientation": "portrait" }, "header": { "layout": "centered" } }
}
```

## 3. Precedence

Lowest first – each level changes only the fields it sets:

1. Built-in fallback (`FALLBACK_PDF_SETTINGS` in `shared/pdf/pdfSettingsModel.ts`).
2. The file's `page`, `header`, `footer` (and `company`).
3. The component's own preference in code (`useTableExport({ …, pdf: { page: { orientation: 'portrait' } } })`).
4. The file's `exports.<key>` entry – so a client can always change any export without a code change.

## 4. For developers: adding a new PDF

Build only the content and call `createPdf` (`shared/pdf/pdfDocument.ts`) with an `exportKey`; never set page size, margins, logo or company text in the component:

```ts
const blob = await createPdf({ exportKey: 'invoice', title: 'Tax invoice', generatedAt: new Date(), content: [/* pdfmake content */] });
```

`pdfSettingsFor(exportKey)` returns the effective settings when the content needs them (e.g. `printableWidthMm(settings.page)` to size a table).
