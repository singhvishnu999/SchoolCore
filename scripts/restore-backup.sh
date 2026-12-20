#!/usr/bin/env bash
# Restore (or just check) an encrypted SchoolCore database backup made by .github/workflows/backup.yml.
#
#   bash scripts/restore-backup.sh [--dry-run] [--force] [--expect FILE]... BACKUP_FILE [TARGET_DATABASE_URL]
#   bash scripts/restore-backup.sh --summary DATABASE_URL
#
# BACKUP_FILE          schoolcore-YYYY-MM-DD.dump.gpg (encrypted) or an already decrypted .dump
# TARGET_DATABASE_URL  postgresql://user:pass@host:port/db  (or set RESTORE_DATABASE_URL). The database must already
#                      exist; it must be EMPTY unless --force is given.
#
# --dry-run    Decrypt and read the backup (proves the passphrase and the file are good), check the target if one is
#              given (reachable? empty?) and say what a restore would do. Changes nothing.
# --force      Restore into a database that already has tables: objects in the backup are dropped and re-created
#              (pg_restore --clean --if-exists). Everything else in that database stays. Think twice.
# --expect F   After restoring, compare the restored database with a summary file written by --summary (row count of
#              every table + latest migration). Give it twice (taken before and after the dump of a live database) to
#              allow for rows written meanwhile: each count must lie between the two. Exit 4 when it does not match.
# --summary    Print "table<TAB>row count" for every table in the public schema and "@latest_migration<TAB>id", then
#              exit. Only counts and the migration id: no data.
#
# The passphrase comes from BACKUP_PASSPHRASE, or is asked for (not echoed). It is handed to gpg on a file descriptor,
# never on the command line. Database URLs are never printed. The decrypted dump lives in a private temp directory and
# is deleted on exit.
#
# Needs PostgreSQL 17 client tools (pg_restore, psql) and gpg. Set PG_BIN to their directory if they are not on PATH.
# Exit codes: 0 ok, 1 error, 2 usage, 3 refused (target not empty), 4 verification failed.
set -euo pipefail
umask 077

die() { echo "restore-backup: $*" >&2; exit 1; }
usage() { sed -n '2,8p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }

# ---------------------------------------------------------------- tools

find_pg_bin() {
  if [ -n "${PG_BIN:-}" ]; then echo "$PG_BIN"; return; fi
  for dir in /usr/lib/postgresql/17/bin "/c/Program Files/PostgreSQL/17/bin" /opt/homebrew/opt/postgresql@17/bin /usr/local/opt/postgresql@17/bin; do
    if [ -x "$dir/pg_restore" ] || [ -x "$dir/pg_restore.exe" ]; then echo "$dir"; return; fi
  done
  if command -v pg_restore >/dev/null 2>&1; then dirname "$(command -v pg_restore)"; return; fi
  die "PostgreSQL 17 client tools not found (install postgresql-client-17, or set PG_BIN)"
}
PGBIN="$(find_pg_bin)"
PSQL="$PGBIN/psql"
PG_RESTORE="$PGBIN/pg_restore"
export PGCONNECT_TIMEOUT="${PGCONNECT_TIMEOUT:-20}"

psql_q() { # psql_q URL SQL  -> unaligned, tuples only; errors abort
  "$PSQL" -X -q -A -t -F $'\t' -v ON_ERROR_STOP=1 -d "$1" -c "$2"
}

# ---------------------------------------------------------------- summary (counts only)

summary() { # summary URL
  local url="$1"
  psql_q "$url" "
    select table_name,
           (xpath('/row/c/text()', query_to_xml(format('select count(*) as c from %I.%I', table_schema, table_name), false, true, '')))[1]::text
    from information_schema.tables
    where table_schema = 'public' and table_type = 'BASE TABLE'
    order by table_name collate \"C\";" | tr -d '\r'
  local has_history
  has_history="$(psql_q "$url" "select to_regclass('public.\"__EFMigrationsHistory\"') is not null" | tr -d '\r')"
  if [ "$has_history" = "t" ]; then
    printf '@latest_migration\t%s\n' "$(psql_q "$url" 'select coalesce(max("MigrationId"), '"''"') from "__EFMigrationsHistory"' | tr -d '\r')"
  else
    printf '@latest_migration\t\n'
  fi
}

user_table_count() { # user_table_count URL -> tables outside the system schemas
  psql_q "$1" "select count(*) from pg_catalog.pg_tables where schemaname not in ('pg_catalog', 'information_schema') and schemaname not like 'pg\_%'" | tr -d '\r'
}

# compare ACTUAL_FILE EXPECT_FILE... -> prints a table of counts, returns 4 on mismatch
compare() {
  local actual="$1"; shift
  awk -F'\t' -v nexp="$#" '
    FNR == 1 { file++ }
    file <= nexp {
      key = $1; val = $2
      seen[key] = 1
      if (key == "@latest_migration") {
        if ((key in mig) && mig[key] != val) { conflicting = 1 }
        mig[key] = val
        next
      }
      v = val + 0
      if (!(key in lo) || v < lo[key]) lo[key] = v
      if (!(key in hi) || v > hi[key]) hi[key] = v
      count[key]++
      next
    }
    {
      key = $1; val = $2
      got[key] = val; inactual[key] = 1; seen[key] = 1
    }
    END {
      bad = 0
      printf "%-34s %12s %25s  %s\n", "table", "restored", "expected", "result"
      n = 0
      for (k in seen) keys[++n] = k
      # simple insertion sort for stable output
      for (i = 2; i <= n; i++) { t = keys[i]; j = i - 1; while (j > 0 && keys[j] > t) { keys[j + 1] = keys[j]; j-- } keys[j + 1] = t }
      for (i = 1; i <= n; i++) {
        k = keys[i]
        if (k == "@latest_migration") continue
        if (!(k in inactual)) { printf "%-34s %12s %25s  %s\n", k, "-", range(k), "MISSING"; bad = 1; continue }
        if (!(k in lo)) { printf "%-34s %12s %25s  %s\n", k, got[k], "-", "UNEXPECTED TABLE"; bad = 1; continue }
        if (count[k] < nexp) { printf "%-34s %12s %25s  %s\n", k, got[k], range(k), "NOT IN EVERY SUMMARY"; bad = 1; continue }
        g = got[k] + 0
        ok = (g >= lo[k] && g <= hi[k])
        printf "%-34s %12s %25s  %s\n", k, got[k], range(k), ok ? "ok" : "MISMATCH"
        if (!ok) bad = 1
      }
      m = "@latest_migration"
      if (conflicting) { print "latest migration: the expected summaries disagree"; bad = 1 }
      else if (got[m] != mig[m]) { printf "latest migration: restored %s, expected %s  MISMATCH\n", got[m], mig[m]; bad = 1 }
      else printf "latest migration: %s  ok\n", got[m]
      exit (bad ? 4 : 0)
    }
    function range(k) { return lo[k] == hi[k] ? lo[k] "" : lo[k] ".." hi[k] }
  ' "$@" "$actual"
}

# ---------------------------------------------------------------- arguments

DRY_RUN=0
FORCE=0
EXPECTS=()
POSITIONAL=()
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) DRY_RUN=1 ;;
    --force) FORCE=1 ;;
    --expect) [ $# -ge 2 ] || usage; [ -r "$2" ] || die "cannot read summary file: $2"; EXPECTS+=("$2"); shift ;;
    --summary) [ $# -eq 2 ] || usage; summary "$2"; exit 0 ;;
    -h|--help) usage ;;
    --) shift; POSITIONAL+=("$@"); break ;;
    -*) echo "restore-backup: unknown option $1" >&2; usage ;;
    *) POSITIONAL+=("$1") ;;
  esac
  shift
done
[ ${#POSITIONAL[@]} -ge 1 ] && [ ${#POSITIONAL[@]} -le 2 ] || usage
BACKUP_FILE="${POSITIONAL[0]}"
TARGET_URL="${POSITIONAL[1]:-${RESTORE_DATABASE_URL:-}}"
[ -r "$BACKUP_FILE" ] || die "cannot read backup file: $BACKUP_FILE"
if [ "$DRY_RUN" -eq 0 ] && [ -z "$TARGET_URL" ]; then die "no target database (give TARGET_DATABASE_URL or set RESTORE_DATABASE_URL)"; fi

WORK="$(mktemp -d "${TMPDIR:-/tmp}/schoolcore-restore.XXXXXX")"
cleanup() {
  if [ -f "$WORK/backup.dump" ]; then
    if command -v shred >/dev/null 2>&1; then shred -u "$WORK/backup.dump" 2>/dev/null || true; fi
  fi
  rm -rf "$WORK"
}
trap cleanup EXIT INT TERM

# ---------------------------------------------------------------- 1. decrypt

case "$BACKUP_FILE" in
  *.gpg)
    if [ -z "${BACKUP_PASSPHRASE:-}" ]; then
      [ -t 0 ] || die "BACKUP_PASSPHRASE is not set and there is no terminal to ask for it"
      read -r -s -p "Backup passphrase: " BACKUP_PASSPHRASE; echo >&2
      [ -n "$BACKUP_PASSPHRASE" ] || die "empty passphrase"
    fi
    echo "Decrypting backup..."
    # printf is a shell builtin: the passphrase reaches gpg through a pipe, never through a process argument or a file.
    if ! printf '%s' "$BACKUP_PASSPHRASE" | gpg --batch --yes --quiet --pinentry-mode loopback --passphrase-fd 0 \
         --decrypt -o "$WORK/backup.dump" "$BACKUP_FILE" 2>"$WORK/gpg.err"; then
      sed 's/^/  gpg: /' "$WORK/gpg.err" >&2
      die "could not decrypt the backup (wrong passphrase, or not a backup file)"
    fi
    ;;
  *) cp "$BACKUP_FILE" "$WORK/backup.dump" ;;
esac
unset BACKUP_PASSPHRASE

# ---------------------------------------------------------------- 2. read the archive

"$PG_RESTORE" --list "$WORK/backup.dump" >"$WORK/toc.txt" 2>"$WORK/list.err" \
  || { cat "$WORK/list.err" >&2; die "the decrypted file is not a pg_dump custom-format archive"; }
tables="$(grep -E '^[0-9]+; [0-9]+ [0-9]+ TABLE ' "$WORK/toc.txt" | grep -vc ' TABLE DATA ' || true)"
data="$(grep -c -E '^[0-9]+; [0-9]+ [0-9]+ TABLE DATA ' "$WORK/toc.txt" || true)"
dumped_on="$(sed -n 's/^;[[:space:]]*Archive created at \(.*\)$/\1/p' "$WORK/toc.txt" | head -1 | tr -d '\r')"
echo "Backup OK: created ${dumped_on:-at an unknown time}, $tables tables, $data table-data entries."
[ "$tables" -gt 0 ] || die "the backup contains no tables"

# ---------------------------------------------------------------- 3. check the target

if [ -n "$TARGET_URL" ]; then
  existing="$(user_table_count "$TARGET_URL")" || die "cannot connect to the target database"
  if [ "$existing" -gt 0 ] && [ "$FORCE" -eq 0 ]; then
    echo "restore-backup: REFUSED: the target database already has $existing tables." >&2
    echo "  Restore into a new, empty database (safest), or re-run with --force to overwrite the objects in the backup." >&2
    exit 3
  fi
fi

if [ "$DRY_RUN" -eq 1 ]; then
  if [ -z "$TARGET_URL" ]; then
    echo "Dry run: no target given; nothing restored."
  elif [ "$existing" -gt 0 ]; then
    echo "Dry run: would restore with --force into a database that has $existing tables (objects in the backup re-created)."
  else
    echo "Dry run: the target is reachable and empty; a restore would go ahead."
  fi
  exit 0
fi

# ---------------------------------------------------------------- 4. restore (one transaction: all or nothing)

restore_args=(--no-owner --no-privileges --exit-on-error --single-transaction)
if [ "${existing:-0}" -gt 0 ]; then restore_args+=(--clean --if-exists); fi
echo "Restoring..."
if ! "$PG_RESTORE" "${restore_args[@]}" -d "$TARGET_URL" "$WORK/backup.dump" 2>"$WORK/restore.err"; then
  sed 's/^/  pg_restore: /' "$WORK/restore.err" | head -40 >&2
  die "restore failed; the transaction was rolled back, the target database is unchanged"
fi
echo "Restore finished."

# ---------------------------------------------------------------- 5. verify

summary "$TARGET_URL" >"$WORK/restored.tsv"
restored_tables="$(grep -vc '^@' "$WORK/restored.tsv" || true)"
[ "$restored_tables" -gt 0 ] || die "verification failed: the restored database has no tables"
if [ ${#EXPECTS[@]} -gt 0 ]; then
  if compare "$WORK/restored.tsv" "${EXPECTS[@]}"; then
    echo "Verification passed: every table's row count and the latest migration match."
  else
    echo "restore-backup: VERIFICATION FAILED (see the table above)." >&2
    exit 4
  fi
else
  printf '%-34s %12s\n' "table" "rows"
  grep -v '^@' "$WORK/restored.tsv" | awk -F'\t' '{ printf "%-34s %12s\n", $1, $2 }'
  echo "latest migration: $(sed -n 's/^@latest_migration\t//p' "$WORK/restored.tsv")"
fi
