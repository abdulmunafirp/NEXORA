# NEXORA product brochure

`NEXORA_Product_Brochure.pdf` is made from the files in this folder. Needs Node.js 22 or later and Microsoft Edge (or Chrome); no packages.

| To change | Edit |
|---|---|
| Text, pages, order | `src/brochure.html` (one `<section class="page">` per page; opens directly in a browser) |
| Contact details, edition, copyright | `src/settings.js` (empty values are not printed) |
| Colours, type, spacing | `src/brochure.css` |
| Logo, background, icons, fonts | `assets/` |
| Which screens are photographed | the `SHOTS` list in `tools/capture.mjs` |

## Make the PDF

```
node tools/build.mjs
```

The build stops with an error when text runs over a page, an icon is unknown or a crop lies outside its picture.

## Take the screenshots again

1. Start the services and load the demo company: `tools/demo-data/README.md`.
2. Start the app under the product name, in `App`: PowerShell `$env:VITE_APP_NAME='NEXORA'; $env:VITE_APP_TAGLINE=' '; npm run dev`
3. `node tools/capture.mjs` for all screens, or `node tools/capture.mjs stock invoices` for some.

The tool signs in as `nxj.manager` of the invented demo company and answers the replaceable logo file with the NEXORA mark. Never take
brochure pictures from a client's company. `guide-*.jpg` are pictures from `docs/guide/NEXORA_User_Guide.pdf` (screens the demo user may not open).

## Add a module

1. Add a line to `SHOTS` and take the picture.
2. Copy a page in `src/brochure.html`; `data-s` names the picture and `data-c="x,y,width,height"` the part to show, in its pixels.
3. Update the module overview, the numbers on "Why choose NEXORA" and the report list. Describe only what the application does today.
4. Build and look at every page.

Author: admin@nexroa.com · Copyright © 2026 NEXORA
