// NEXORA demo data: fills an isolated demo company through the running services (see README.md in this folder).
// Usage: node tools/demo-data/seed-demo-data.mjs [masters | ledger | purchases | sales | finish]
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
import { log } from './lib.mjs';
import { seedMasters } from './masters.mjs';

const only = process.argv[2];
await seedMasters();
if (only !== 'masters') {
  const { seedOperations } = await import('./operations.mjs');
  await seedOperations(only);
}
log('done');
