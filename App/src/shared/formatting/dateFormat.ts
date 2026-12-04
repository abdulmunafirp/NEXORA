import dayjs, { type Dayjs } from 'dayjs';
import timezone from 'dayjs/plugin/timezone';
import utc from 'dayjs/plugin/utc';

dayjs.extend(utc);
dayjs.extend(timezone);

/** The organisation's display settings (Configuration: `general.date-format`, `general.time-zone`). */
export interface DisplayPreferences {
  /** .NET-style pattern from the setting, e.g. `dd/MM/yyyy`. */
  readonly dateFormat: string;
  /** IANA time zone, e.g. `Asia/Dubai`. */
  readonly timeZone: string;
}

const TIME_PATTERN = 'HH:mm';
const DEFAULTS: DisplayPreferences = { dateFormat: 'dd/MM/yyyy', timeZone: 'UTC' };
let current: DisplayPreferences = DEFAULTS;

/** Converts the setting's .NET tokens (`dd`, `MM`, `yyyy`) to dayjs tokens (`DD`, `MM`, `YYYY`). */
export function toDayjsPattern(dotNetPattern: string): string {
  return dotNetPattern.replace(/y/g, 'Y').replace(/d/g, 'D');
}

/** Whether the browser knows the time zone (an unknown zone falls back to UTC instead of throwing). */
function isKnownZone(zone: string): boolean {
  try {
    new Intl.DateTimeFormat(undefined, { timeZone: zone });
    return true;
  } catch {
    return false;
  }
}

/** Replaces the preferences used by every formatter (called by the display-preferences provider). */
export function setDisplayPreferences(preferences: DisplayPreferences): void {
  current = { dateFormat: preferences.dateFormat || DEFAULTS.dateFormat, timeZone: isKnownZone(preferences.timeZone) ? preferences.timeZone : DEFAULTS.timeZone };
}

export function displayPreferences(): DisplayPreferences {
  return current;
}

/** The date pattern for date pickers (dayjs tokens). */
export function datePattern(): string {
  return toDayjsPattern(current.dateFormat);
}

function inZone(value: string | number | Date | Dayjs): Dayjs {
  return dayjs(value).tz(current.timeZone);
}

/** A date in the organisation's format and time zone; '—' for no value. */
export function formatDate(value: string | number | Date | Dayjs | null | undefined): string {
  return value === null || value === undefined || value === '' ? '—' : inZone(value).format(datePattern());
}

/**
 * An accounting date (`yyyy-MM-dd`, no time zone – Phase2A_Overview.md §4.2) in the organisation's format. Never shifted
 * by the time zone, so 2026-01-31 stays the 31st everywhere; '—' for no value.
 */
export function formatAccountingDate(value: string | null | undefined): string {
  return value ? dayjs(value).format(datePattern()) : '—';
}

/** Date and time (24 h) in the organisation's format and time zone; '—' for no value. */
export function formatDateTime(value: string | number | Date | Dayjs | null | undefined): string {
  return value === null || value === undefined || value === '' ? '—' : inZone(value).format(`${datePattern()} ${TIME_PATTERN}`);
}

/** Like {@link formatDateTime} but empty instead of '—' (for exports). */
export function formatDateTimeOrEmpty(value: string | null | undefined): string {
  return value ? formatDateTime(value) : '';
}
