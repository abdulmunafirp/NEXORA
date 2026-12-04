#!/bin/sh
# Creates the Audit runtime login (AuditTrail.md §1.2). Runs only when the PostgreSQL data volume is first initialised.
# The role may log in and connect to nexora_audit only; its table rights (SELECT/INSERT on the audit tables, no
# UPDATE/DELETE/TRUNCATE) are granted by the Audit service migration, which runs as the database owner.
set -eu

if [ -z "${AUDIT_DB_PASSWORD:-}" ]; then
  echo "AUDIT_DB_PASSWORD is not set; skipping the audit runtime role." >&2
  exit 0
fi

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  --set=audit_password="$AUDIT_DB_PASSWORD" <<-'SQL'
  SELECT format('CREATE ROLE nexora_audit_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOINHERIT PASSWORD %L', :'audit_password')
  WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'nexora_audit_app')\gexec
  REVOKE CONNECT ON DATABASE nexora_audit FROM PUBLIC;
  GRANT CONNECT ON DATABASE nexora_audit TO nexora_audit_app;
SQL
