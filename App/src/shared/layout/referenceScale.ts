/** A length of the design references (1344 × 756 px) in the page's own scale; see `.reference-scale` in styles/index.css. */
export const u = (pixels: number): string => `calc(var(--u) * ${pixels})`;
