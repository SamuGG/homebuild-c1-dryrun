#!/usr/bin/env bash
# C11 Lab 3: psql in the AppHost's PostgreSQL container (replaces `docker compose exec postgres psql`).
# Aspire names a persistent container after the resource plus a suffix: postgres-xxxxxxxx. Pass psql arguments through;
# SQL can also come on standard input (-i), so secrets never appear on a command line.
set -euo pipefail
container=$(docker ps --filter "name=^postgres-" --filter "ancestor=postgres:19" --format '{{.Names}}' | head -1)
[ -n "$container" ] || { echo "The AppHost's PostgreSQL isn't running (start it with: dotnet aspire run)" >&2; exit 1; }
# Aspire gives the superuser a generated password (POSTGRES_PASSWORD in the container) and requires it even on the socket.
exec docker exec -i "$container" sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" exec psql -U postgres -d homebuild -v ON_ERROR_STOP=1 "$@"' psql "$@"
