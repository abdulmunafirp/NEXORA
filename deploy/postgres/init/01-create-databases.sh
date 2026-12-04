#!/bin/sh
# Creates one database per service, listed in NEXORA_DATABASES (comma-separated).
# Runs only when the PostgreSQL data volume is first initialised.
set -eu

if [ -z "${NEXORA_DATABASES:-}" ]; then
  exit 0
fi

for database in $(echo "$NEXORA_DATABASES" | tr ',' ' '); do
  echo "Creating database '$database'"
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres <<-SQL
    SELECT 'CREATE DATABASE "$database"'
    WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = '$database')\gexec
SQL
done
