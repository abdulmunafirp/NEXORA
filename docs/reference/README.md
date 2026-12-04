# Client reference assets

Source of record for the client artwork used in PDF exports (CLAUDE.md: the client logo is sourced from this folder).
The application serves copies from `App/public/branding/`; the company details and PDF layout are in
`App/public/config/pdf-settings.json`. To brand the application for another client, replace those files – no code
change or rebuild is needed (see `docs/implementation/Phase1_PdfExport_Plan.md`).

| File | Content | Origin |
|---|---|---|
| `logo.png` | Client logo (YOA Jewel Designs), transparent background | Cropped from `docs/ClientPDF.pdf` (header band image) |
| `header-accent.png` | Gold leaf mark, transparent background | Cropped from `docs/ClientPDF.pdf` |
| `header-background.jpg` | Patterned header band with the logo and leaf removed | Cropped from `docs/ClientPDF.pdf`, logo/leaf areas covered with nearby pattern |
| `extract_assets.py` | The script that produced the three files from the reference page image (Pillow) | – |

Extracted 2026-11-21 at the user's request (decision PDF-2). The reference invoice's customer data is not used anywhere.
