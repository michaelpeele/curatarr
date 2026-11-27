#!/usr/bin/env bash
# Full pipeline test through the API: real files on disk -> register root ->
# scan -> approve -> reconcile -> verify the created symlink target resolves
# through the configured path mappings (longest FromPrefix wins), never the
# raw container path.
#
# Sandbox only. Defaults to BASE=http://localhost:5001 and REFUSES to run
# against port 5000 (prod) -- see the guard below.
#
#   BASE=http://localhost:5001 ./test-scan-pipeline.sh
#
# The sandbox API container sees host media at /media (read-only, backed by
# MEDIA_HOST_DIR) and can only write inside the container (its /output mount
# is root-owned), so the virtual library's output path lives in the
# container's /tmp and the on-disk symlink is verified with `docker exec`.
# Set API_CONTAINER="" to verify on the host filesystem instead (for a
# locally `dotnet run` API whose files really are on this host).
#
# Env:
#   BASE                            default http://localhost:5001
#   ADMIN_EMAIL / ADMIN_PASSWORD    sandbox admin credentials
#   API_CONTAINER                   container for on-disk checks
#                                   (default curatarr-sandbox-api; "" = host FS)
#   MEDIA_HOST_DIR                  host dir backing the container's /media
#                                   (default /Volumes/data)
#   CURATARR_TEST_ALLOW_PROD_PORT   set to 1 to (deliberately) allow port 5000
set -euo pipefail

BASE="${BASE:-http://localhost:5001}"
ADMIN_EMAIL="${ADMIN_EMAIL:-michael@example.com}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-Passw0rd!123}"
API_CONTAINER="${API_CONTAINER-curatarr-sandbox-api}"
MEDIA_HOST_DIR="${MEDIA_HOST_DIR:-/Volumes/data}"

# ── Prod guard ──────────────────────────────────────────────────────────────
# Port 5000 is prod's published port (curatarr-api). This suite mutates data
# (source root, library, path mappings) -- it must never run against prod by
# accident, so it refuses and explains the override.
case "$BASE" in
  *:5000|*:5000/*)
    if [ "${CURATARR_TEST_ALLOW_PROD_PORT:-0}" != "1" ]; then
      echo "REFUSING to run: BASE='$BASE' targets port 5000 (prod). This suite"
      echo "creates source roots, libraries and path mappings. Run it against"
      echo "the sandbox instead:  BASE=http://localhost:5001 $0"
      echo "(deliberate local-dotnet-run override: CURATARR_TEST_ALLOW_PROD_PORT=1)"
      exit 2
    fi ;;
esac

COOKIES=$(mktemp)
PASS_FILE=$(mktemp)
FAIL_FILE=$(mktemp)
trap cleanup EXIT

section() { echo; echo "=== $1 ==="; }
ok()   { echo "  -> PASS: $1"; printf 'x\n' >> "$PASS_FILE"; }
fail() { echo "  -> FAIL: $1"; printf 'x\n' >> "$FAIL_FILE"; exit 1; }

# ── Run layout ───────────────────────────────────────────────────────────────
# Container paths (what the API sees) vs host paths (what this script reads).
RUN_TAG="curatarr-mapping-test-$$"
CT_TEST_ROOT="/media/$RUN_TAG"            # = $MEDIA_HOST_DIR/$RUN_TAG in the container
CT_SOURCE_DIR="$CT_TEST_ROOT/media/movies"
CT_OUTPUT_DIR="/tmp/$RUN_TAG/kids-movies" # container-writable; verified via docker exec
HOST_TEST_ROOT="$MEDIA_HOST_DIR/$RUN_TAG"
MOVIE_TITLE="Mapping Probe Movie $RUN_TAG"
MOVIE_DIR_NAME="$MOVIE_TITLE (2007)"
REL_PATH="$MOVIE_DIR_NAME/$MOVIE_DIR_NAME.mkv"
RAW_TARGET="$CT_SOURCE_DIR/$REL_PATH"     # untranslated container path -- must NOT be the target

# State created through the API, for cleanup.
ROOT_ID=""
LIBRARY_ID=""
MAPPING_A_ID=""
MAPPING_B_ID=""

cleanup() {
  rc=$?
  set +e
  echo
  if [ "$rc" -ne 0 ]; then echo "=== FAILED (exit $rc) -- cleaning up created state ==="; fi
  [ -n "$MAPPING_B_ID" ] && curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/path-mappings/$MAPPING_B_ID"
  [ -n "$MAPPING_A_ID" ] && curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/path-mappings/$MAPPING_A_ID"
  [ -n "$LIBRARY_ID" ]   && curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$LIBRARY_ID"
  [ -n "$ROOT_ID" ]      && curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/source-roots/$ROOT_ID"
  rm -rf "$HOST_TEST_ROOT"
  if [ -n "$API_CONTAINER" ]; then
    docker exec "$API_CONTAINER" rm -rf "/tmp/$RUN_TAG" >/dev/null 2>&1
  else
    rm -rf "/tmp/$RUN_TAG"
  fi
  rm -f "$COOKIES" "$PASS_FILE" "$FAIL_FILE"
  exit "$rc"
}

disk_readlink() { # disk_readlink <container-or-host path> -> link target or empty
  if [ -n "$API_CONTAINER" ]; then
    docker exec "$API_CONTAINER" readlink "$1" 2>/dev/null
  else
    readlink "$1" 2>/dev/null
  fi
}

section "0) Preflight: API reachable + on-disk verification path available"
BOOT=$(curl -s "$BASE/api/bootstrapped")
echo "$BOOT"
echo "$BOOT" | grep -q '"isBootstrapped":true' || fail "API at $BASE is not bootstrapped (run the sandbox first)"
if [ -n "$API_CONTAINER" ]; then
  docker exec "$API_CONTAINER" true 2>/dev/null || fail "docker exec into '$API_CONTAINER' failed -- is the sandbox API container up?"
  echo "  -> on-disk checks run inside container $API_CONTAINER"
else
  echo "  -> API_CONTAINER empty: on-disk checks run on the host filesystem"
fi

section "1) Create the fake movie on shared storage"
mkdir -p "$HOST_TEST_ROOT/media/movies/$MOVIE_DIR_NAME"
echo "fake video bytes" > "$HOST_TEST_ROOT/media/movies/$MOVIE_DIR_NAME/$MOVIE_DIR_NAME.mkv"
echo "  -> host: $HOST_TEST_ROOT/media/movies/$MOVIE_DIR_NAME/$MOVIE_DIR_NAME.mkv"
echo "  -> container path: $RAW_TARGET"

section "2) Log in as admin ($ADMIN_EMAIL)"
curl -s -c "$COOKIES" -X POST "$BASE/api/auth/login" -H "Content-Type: application/json" \
  -d "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}" | tee /dev/stderr; echo
curl -s -b "$COOKIES" "$BASE/api/me" | grep -q '"Admin"' || fail "login did not yield the Admin role"

section "3) Register the source root via the API"
ROOT_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-roots" -H "Content-Type: application/json" \
  -d "{\"name\":\"Mapping Test $RUN_TAG\",\"path\":\"$CT_SOURCE_DIR\",\"mediaType\":\"Movie\"}")
echo "$ROOT_JSON"
ROOT_ID=$(echo "$ROOT_JSON" | python3 -c 'import sys,json; print(json.load(sys.stdin)["id"])')
[ -n "$ROOT_ID" ] || fail "could not create the source root"
ok "source root created ($ROOT_ID)"

section "4) Trigger a scan"
SCAN_OUT=$(curl -s -b "$COOKIES" -X POST "$BASE/api/scan")
echo "$SCAN_OUT"
echo "$SCAN_OUT" | grep -q '"scanned"' || fail "POST /api/scan did not return a scan summary"

section "5) Find the scanned item"
ITEM_ID=$(curl -s -b "$COOKIES" "$BASE/api/source-items" \
  | python3 -c 'import sys,json; rid=sys.argv[1]; items=json.load(sys.stdin); m=[i for i in items if i["id"].startswith(rid+":")]; print(m[0]["id"] if m else "")' "$ROOT_ID")
echo "  -> item id: $ITEM_ID"
[ -n "$ITEM_ID" ] || fail "scanned item for '$MOVIE_TITLE' not found under the new root"
ok "scanned item found"

section "6) Create a virtual library (output inside the container)"
LIB_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" -H "Content-Type: application/json" \
  -d "{\"name\":\"Mapping Test Lib $RUN_TAG\",\"mediaType\":\"Movie\",\"outputPath\":\"$CT_OUTPUT_DIR\"}")
echo "$LIB_JSON"
LIBRARY_ID=$(echo "$LIB_JSON" | python3 -c 'import sys,json; print(json.load(sys.stdin)["id"])')
[ -n "$LIBRARY_ID" ] || fail "could not create the virtual library"
ok "virtual library created ($LIBRARY_ID)"

section "7) Create TWO overlapping path mappings (different prefix lengths)"
# A: short prefix (matches the whole test root)
# B: long prefix  (matches the source dir inside it) -- must win
# The sandbox DB also carries /media -> /mnt/data, which both shadow.
MA_OUT=$(curl -s -b "$COOKIES" -X POST "$BASE/api/path-mappings" -H "Content-Type: application/json" \
  -d "{\"fromPrefix\":\"$CT_TEST_ROOT\",\"toPrefix\":\"$CT_TEST_ROOT/mapped-short\"}")
MAPPING_A_ID=$(echo "$MA_OUT" | python3 -c 'import sys,json; print(json.load(sys.stdin)["id"])')
echo "  A: $CT_TEST_ROOT -> $CT_TEST_ROOT/mapped-short  (id $MAPPING_A_ID)"
MB_OUT=$(curl -s -b "$COOKIES" -X POST "$BASE/api/path-mappings" -H "Content-Type: application/json" \
  -d "{\"fromPrefix\":\"$CT_SOURCE_DIR\",\"toPrefix\":\"$CT_TEST_ROOT/mapped-long\"}")
MAPPING_B_ID=$(echo "$MB_OUT" | python3 -c 'import sys,json; print(json.load(sys.stdin)["id"])')
echo "  B: $CT_SOURCE_DIR -> $CT_TEST_ROOT/mapped-long  (id $MAPPING_B_ID)"
[ -n "$MAPPING_A_ID" ] && [ -n "$MAPPING_B_ID" ] || fail "could not create both path mappings"
PM_LIST=$(curl -s -b "$COOKIES" "$BASE/api/path-mappings")
if echo "$PM_LIST" | python3 -c 'import sys,json; ids={m["id"] for m in json.load(sys.stdin)}; sys.exit(0 if sys.argv[1] in ids and sys.argv[2] in ids else 1)' "$MAPPING_A_ID" "$MAPPING_B_ID"; then
  ok "both overlapping mappings listed"
else
  fail "created mappings missing from GET /api/path-mappings"
fi

section "8) Approve the movie into the library"
APPROVE_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$LIBRARY_ID/approve" \
  -H "Content-Type: application/json" -d "{\"sourceItemId\":\"$ITEM_ID\"}")
[ "$APPROVE_CODE" = "200" ] || fail "approve returned HTTP $APPROVE_CODE (expected 200)"
ok "approve returned 200"

section "9) Reconcile"
RECONCILE_OUT=$(curl -s -b "$COOKIES" -X POST "$BASE/api/reconcile")
echo "$RECONCILE_OUT" | head -c 600; echo
echo "$RECONCILE_OUT" | python3 -c 'import sys,json; r=json.load(sys.stdin); sys.exit(0 if len(r["created"])>=1 else 1)' \
  || fail "reconcile report shows no created links"

section "10) Longest-prefix mapping wins"
EXPECTED_TARGET="$CT_TEST_ROOT/mapped-long/$REL_PATH"
ACTUAL_TARGET=$(disk_readlink "$CT_OUTPUT_DIR/$REL_PATH")
echo "  link path:        $CT_OUTPUT_DIR/$REL_PATH"
echo "  expected target:  $EXPECTED_TARGET"
echo "  actual target:    ${ACTUAL_TARGET:-<none>}"
if [ "$ACTUAL_TARGET" = "$EXPECTED_TARGET" ]; then
  ok "symlink target resolves through the LONGEST prefix mapping"
else
  fail "symlink target is '$ACTUAL_TARGET', expected '$EXPECTED_TARGET'"
fi
if [ "$ACTUAL_TARGET" = "$RAW_TARGET" ]; then
  fail "symlink target is the raw container path -- path mapping was not applied"
fi
ok "target is not the raw container path"

section "11) Observation: delete the LONGER mapping, re-reconcile (stale-target probe)"
# Known gap (analysis): the existing-record check compares only LinkPath and
# VirtualRootPath, so removing the winning mapping does NOT retarget the
# already-created symlink. Expected stale target: mapped-long. If this ever
# starts printing mapped-short, the defect has been fixed -- update PROGRESS.md.
DEL_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/path-mappings/$MAPPING_B_ID")
[ "$DEL_CODE" = "200" ] || fail "delete mapping B returned HTTP $DEL_CODE (expected 200)"
MAPPING_B_ID=""
curl -s -o /dev/null -b "$COOKIES" -X POST "$BASE/api/reconcile"
STALE_TARGET=$(disk_readlink "$CT_OUTPUT_DIR/$REL_PATH")
echo "  observed target after deleting mapping B + re-reconcile: ${STALE_TARGET:-<none>}"
if [ "$STALE_TARGET" = "$CT_TEST_ROOT/mapped-long/$REL_PATH" ]; then
  echo "  -> OBSERVED: target stayed on the deleted mapping (stale-target gap CONFIRMED)"
elif [ "$STALE_TARGET" = "$CT_TEST_ROOT/mapped-short/$REL_PATH" ]; then
  echo "  -> OBSERVED: target re-resolved through the remaining mapping (gap FIXED -- record in PROGRESS.md)"
else
  echo "  -> OBSERVED: unexpected target '$STALE_TARGET' -- record in PROGRESS.md"
fi

echo
PASS_TOTAL=$(wc -l < "$PASS_FILE" | tr -d ' ')
FAIL_TOTAL=$(wc -l < "$FAIL_FILE" | tr -d ' ')
echo "PASS $PASS_TOTAL / FAIL $FAIL_TOTAL"
echo "ALL SECTIONS PASSED."
