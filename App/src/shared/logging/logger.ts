/* eslint-disable no-console -- the logger is the single place allowed to write to the console. */

type LogLevel = 'debug' | 'info' | 'warn' | 'error';

interface LogEntry {
  readonly level: LogLevel;
  readonly message: string;
  readonly context?: Record<string, unknown>;
  readonly timestamp: string;
}

const MAX_BUFFERED_ENTRIES = 100;
const bufferedEntries: LogEntry[] = [];

function remember(entry: LogEntry): void {
  bufferedEntries.push(entry);
  if (bufferedEntries.length > MAX_BUFFERED_ENTRIES) {
    bufferedEntries.shift();
  }
}

function write(level: LogLevel, message: string, context?: Record<string, unknown>): void {
  const entry: LogEntry = { level, message, timestamp: new Date().toISOString(), ...(context ? { context } : {}) };
  remember(entry);
  if (!import.meta.env.DEV) {
    return;
  }
  console[level](`[${entry.timestamp}] ${message}`, context ?? '');
}

/**
 * Central logger. Writes to the console in development only; in production entries are kept in memory
 * (recentEntries) so a monitoring endpoint can be added later without touching callers.
 */
export const logger = {
  debug: (message: string, context?: Record<string, unknown>) => write('debug', message, context),
  info: (message: string, context?: Record<string, unknown>) => write('info', message, context),
  warn: (message: string, context?: Record<string, unknown>) => write('warn', message, context),
  error: (message: string, context?: Record<string, unknown>) => write('error', message, context),
  recentEntries: (): readonly LogEntry[] => [...bufferedEntries],
};
