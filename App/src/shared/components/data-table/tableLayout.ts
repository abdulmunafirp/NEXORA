/**
 * Maximum height of a table's scrolling body. The header stays fixed at the top of the table and only the rows scroll.
 * Sized to the viewport minus the shell header and footer, page heading, toolbar, table header and pagination, with a
 * floor so short windows (phones in landscape) still show several rows. `dvh` follows mobile browser bars.
 */
export const TABLE_BODY_MAX_HEIGHT = 'max(240px, calc(100dvh - 445px))';

/** Body height for compact tables shown inside drawers and modals. */
export const COMPACT_TABLE_BODY_MAX_HEIGHT = 'max(200px, calc(100dvh - 360px))';
