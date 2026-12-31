/**
 * Maximum height of a table's scrolling body. The header stays fixed at the top of the table and only the rows scroll.
 * Sized to the viewport minus the shell's tabs and footer (and header on phones), page heading, toolbar, table header
 * and pagination (`--table-page-space` in styles/index.css), with a
 * floor so short windows (phones in landscape) still show several rows. `dvh` follows mobile browser bars.
 */
export const TABLE_BODY_MAX_HEIGHT = 'max(240px, calc(100dvh - var(--table-page-space)))';

/** Body height for compact tables shown inside drawers and modals. */
export const COMPACT_TABLE_BODY_MAX_HEIGHT = 'max(200px, calc(100dvh - 360px))';
