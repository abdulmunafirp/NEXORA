import type { ScreenHelp } from '../models/helpModels';

/** Help of Administration → Settings. */
export const settingsHelp: ScreenHelp = {
  screen: 'Settings',
  summary: 'Business settings of the active organisation, resolved organisation value → global value → default.',
  purpose: [
    'Settings controls how NEXORA behaves without code changes: date format and time zone, document numbering formats, login-history retention and more. Each service registers its own settings with a default.',
    'A setting can have a global value (all organisations) and, where allowed, an organisation value that overrides it for the active organisation. The effective value and its source are shown for every setting.',
  ],
  permissions: [
    { title: 'View (config.setting.view)', description: 'Open the screen and see effective values and their source.' },
    { title: 'Organisation values (config.setting.configure)', description: 'Set or reset the value of the active organisation.' },
    { title: 'Global values (config.setting.configure-global)', description: 'Set or reset the global value used by every organisation without its own value.' },
    { title: 'Export (config.setting.export)', description: 'Export the settings list as CSV or PDF.' },
  ],
  features: [
    { title: 'Settings table', description: 'Module, setting with its description, effective value, source (Organisation, Global or Default), and the organisation and global values (or "not allowed" where a level is not used). Search, sort and filter by module or source.' },
    { title: 'Row actions', description: 'Edit organisation (pencil), Edit global (globe), Reset organisation / Reset global (undo arrow); only the actions you are allowed to use and the setting allows are shown.' },
    { title: 'Validated editing', description: 'Each setting type has its own input (list, text, number, time zone, numbering format) and rules; invalid values are refused with an explanation.' },
  ],
  tasks: [
    { title: 'Change the date format for this organisation', steps: ['Find general.date-format (search "date").', 'Click Edit organisation, choose the format (e.g. yyyy-MM-dd) and save.', 'All dates in the application and in exports follow it immediately for this organisation.'] },
    { title: 'Set a global default', steps: ['Click Edit global on the setting and save the value.', 'It applies to every organisation that has no own value.'] },
    { title: 'Undo an override', steps: ['Click Reset organisation (or Reset global).', 'The setting falls back to the next level: global value, then default.'] },
    { title: 'Define a numbering format', steps: ['Numbering formats are set per organisation: click Edit organisation on numbering.voucher.format or numbering.journal.format.', 'Combine fixed text with the tokens {TYPE}, {FY}, {FY:yy-yy} (financial year as 26-27), {YYYY}, {MM}, {BRANCH} and exactly one {SEQ:n} (sequence with n = 3–10 digits), e.g. JV-{FY}-{SEQ:6}.'] },
  ],
  workflows: [
    { title: 'Organisation set-up', description: 'After creating a company, set its date format, time zone and numbering formats if they differ from the global values.' },
    { title: 'Localisation', description: 'Date format and time zone are applied to every screen, export and PDF for the organisation.' },
    { title: 'Governance', description: 'Every change records the previous and new value in the Audit log (category Configuration).' },
  ],
  insights: [
    { title: 'Configuration overview', description: 'Filter by source to see which settings are overridden per organisation or globally, and which still use the default.' },
    { title: 'Documentation export', description: 'Export the effective configuration (CSV/PDF) as a record of how an organisation is set up.' },
    { title: 'Change history', description: 'The Audit log shows who changed which setting, when and from what value.' },
  ],
  tips: [
    'Switching the active organisation (header) shows that organisation’s effective values.',
    'Some settings use only one level – e.g. login-history retention is global only and numbering formats are per organisation only; the actions for the other level are not offered.',
  ],
  related: [
    { path: '/administration/organizations', label: 'Organisations' },
    { path: '/administration/audit-log', label: 'Audit log' },
  ],
};
