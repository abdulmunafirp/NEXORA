-- GetHead benchmark (C2 remediation item 3). Session-only TEMP tables: nothing is created in any NEXORA database.
-- psql -v n=<rows>. Shape mirrors engine.gl_entries (same columns, ~290 bytes/row, the four org-leading indexes).
\set ON_ERROR_STOP 1
SET temp_buffers = '128MB';          -- same size as shared_buffers on this server
SET max_parallel_workers_per_gather = 2;
\timing off

-- 20 companies: company 1 = 40 % of the rows (large), company 20 = 1 % (small), the rest share 59 %.
CREATE TEMP TABLE org AS
SELECT i AS n, ('00000000-0000-4000-8000-' || lpad(i::text, 12, '0'))::uuid AS id FROM generate_series(1, 20) i;

CREATE TEMP TABLE gl (
  id uuid NOT NULL, journal_id uuid NOT NULL, journal_line_id uuid NOT NULL, line_no int NOT NULL,
  journal_number varchar(30) NOT NULL, journal_type varchar(20) NOT NULL, organization_id uuid NOT NULL,
  organization_unit_id uuid NOT NULL, ledger_account_id uuid NOT NULL, period_id uuid NOT NULL, year_id uuid NOT NULL,
  posting_date date NOT NULL, debit numeric(18,4) NOT NULL, credit numeric(18,4) NOT NULL, currency_code char(3) NOT NULL,
  exchange_rate numeric(18,8) NOT NULL, base_debit numeric(18,4) NOT NULL, base_credit numeric(18,4) NOT NULL,
  description varchar(500) NOT NULL, source_module varchar(50) NOT NULL, source_document_type varchar(50),
  source_document_id varchar(100), created_at timestamptz NOT NULL, created_by varchar(256) NOT NULL);

-- Rows in posting order over two years (append-only table: heap order = time order).
INSERT INTO gl
SELECT gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), (s % 4) + 1,
       'JV-' || lpad((s / 4)::text, 9, '0'), 'General', o.id,
       ('10000000-0000-4000-8000-' || lpad((s % 5)::text, 12, '0'))::uuid,
       ('20000000-0000-4000-8000-' || lpad((s % 300)::text, 12, '0'))::uuid,
       ('30000000-0000-4000-8000-' || lpad(((s * 24) / :n)::text, 12, '0'))::uuid,
       ('40000000-0000-4000-8000-' || lpad(((s * 2) / :n)::text, 12, '0'))::uuid,
       date '2025-01-01' + ((s * 730) / :n)::int,
       CASE WHEN s % 2 = 0 THEN 100.25 ELSE 0 END, CASE WHEN s % 2 = 1 THEN 100.25 ELSE 0 END, 'USD', 1,
       CASE WHEN s % 2 = 0 THEN 100.25 ELSE 0 END, CASE WHEN s % 2 = 1 THEN 100.25 ELSE 0 END,
       'Benchmark posting line with a typical narration text for the general ledger row ' || s, 'Accounting', 'Invoice', 'INV-' || s,
       timestamptz '2025-01-01 00:00:00+00' + make_interval(secs => s * (63072000.0 / :n)), 'bench.user@nexora.local'
FROM generate_series(1::bigint, :n::bigint) s
JOIN org o ON o.n = CASE WHEN (s * 7919) % 100 < 40 THEN 1 WHEN (s * 7919) % 100 = 99 THEN 20 ELSE 2 + ((s * 7919) % 100) % 18 END;

ALTER TABLE gl ADD PRIMARY KEY (id);
CREATE INDEX ix_ledger ON gl (organization_id, ledger_account_id, posting_date, journal_number, line_no);
CREATE INDEX ix_org_unit ON gl (organization_id, organization_unit_id);
CREATE INDEX ix_org_period ON gl (organization_id, period_id);
VACUUM ANALYZE gl;

SELECT 'rows=' || count(*) || ' heap=' || pg_size_pretty(pg_relation_size('gl')) || ' total=' || pg_size_pretty(pg_total_relation_size('gl')) AS size FROM gl;
SELECT o.n AS company, count(*) AS rows FROM gl JOIN org o ON o.id = gl.organization_id WHERE o.n IN (1, 20) GROUP BY o.n ORDER BY o.n;

\echo '=== Q0 current GetHead, large company (40 %)'
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
\echo '=== Q0 current GetHead, small company (1 %)'
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000020';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000020';

\echo '=== Option C: covering index (organization_id) INCLUDE (created_at)'
CREATE INDEX ix_org_inc_created ON gl (organization_id) INCLUDE (created_at);
VACUUM ANALYZE gl;
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000020';
SELECT 'C index size=' || pg_size_pretty(pg_relation_size('ix_org_inc_created'));
DROP INDEX ix_org_inc_created;

\echo '=== Option A: index (organization_id, created_at); pending-only count since the head minus 5 min, and the max'
CREATE INDEX ix_org_created ON gl (organization_id, created_at);
VACUUM ANALYZE gl;
SELECT max(created_at) - interval '5 minutes' AS since FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001' \gset
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001' AND created_at > :'since';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001' AND created_at > :'since';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
\echo '=== Option A worst case: Reporting one day behind'
SELECT max(created_at) - interval '1 day' AS since1d FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001' \gset
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001' AND created_at > :'since1d';
\echo '=== Current full query with the A index present (planner choice)'
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT count(*), max(created_at) FROM gl WHERE organization_id = '00000000-0000-4000-8000-000000000001';
SELECT 'A index size=' || pg_size_pretty(pg_relation_size('ix_org_created'));
DROP INDEX ix_org_created;

\echo '=== Option B: per-company counter kept with the balances (300 accounts x 5 branches x 24 periods per company)'
CREATE TEMP TABLE bal AS
SELECT organization_id, ledger_account_id, organization_unit_id, period_id, count(*)::bigint AS entry_count, max(created_at) AS last_created_at
FROM gl GROUP BY 1, 2, 3, 4;
ALTER TABLE bal ADD PRIMARY KEY (organization_id, ledger_account_id, organization_unit_id, period_id);
VACUUM ANALYZE bal;
SELECT 'balance rows=' || count(*) FROM bal;
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT sum(entry_count), max(last_created_at) FROM bal WHERE organization_id = '00000000-0000-4000-8000-000000000001';
EXPLAIN (ANALYZE, BUFFERS, COSTS OFF) SELECT sum(entry_count), max(last_created_at) FROM bal WHERE organization_id = '00000000-0000-4000-8000-000000000001';
