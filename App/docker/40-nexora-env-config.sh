#!/bin/sh
# Writes the runtime configuration consumed by src/config/env.ts.
# Values come from container environment variables, so the same image runs in every environment.
set -eu

target=/usr/share/nginx/html/env-config.js

# Allow only characters valid in a URL to prevent script injection through the environment.
case "${NEXORA_API_BASE_URL:-}" in
  *[!A-Za-z0-9:/._~%-]*)
    echo "NEXORA_API_BASE_URL contains invalid characters" >&2
    exit 1
    ;;
esac

cat > "$target" <<EOF
window.__NEXORA_CONFIG__ = { apiBaseUrl: "${NEXORA_API_BASE_URL:-}" };
EOF
