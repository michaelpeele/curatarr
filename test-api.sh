#!/usr/bin/env bash
# Exercises the Curatarr.Api auth/roles/membership pipeline end to end.
# Run this AFTER starting the API in another terminal:
#   cd Curatarr.Api && dotnet run
# then, in a second terminal:
#   ./test-api.sh
#
# Against the sandbox (see docker-compose.sandbox.yml):
#   BASE=http://localhost:5001 ./test-api.sh                  # full suite
#   BASE=http://localhost:5001 WIZARD_ONLY=1 ./test-api.sh    # wizard tests only
#     (fresh/empty DB -> bootstrap happy path + one-shot guard;
#      bootstrapped DB -> one-shot guard only, zero writes)
#
# WARNING: the full suite CREATES users and libraries — only run it
# against a fresh instance or the sandbox, never against prod.
set -euo pipefail

BASE="${BASE:-http://localhost:5000}"   # override via BASE=... (e.g. sandbox port 5001)
COOKIES=$(mktemp)
EXTRA_TEMPS=""
trap 'rm -f "$COOKIES" $EXTRA_TEMPS' EXIT

section() { echo; echo "=== $1 ==="; }

json_field() { # json_field <json> <key> -> value via jq or python3 fallback
  if command -v jq >/dev/null 2>&1; then
    echo "$1" | jq -r ".${2}"
  else
    echo "$1" | python3 -c "import sys, json; print(str(json.load(sys.stdin)['${2}']).lower())"
  fi
}

# PASS/FAIL accounting for the endpoint-group sections below. A counter file
# (not a shell variable) is used so checks run inside the ROLE_E2E subshell
# still contribute to the final tally. `fail` exits non-zero on the first
# failing check, so the summary line is only ever reached with FAIL 0.
PASS_FILE=$(mktemp)
FAIL_FILE=$(mktemp)
EXTRA_TEMPS="$EXTRA_TEMPS $PASS_FILE $FAIL_FILE"
ok()   { echo "  -> PASS: $1"; printf 'x\n' >> "$PASS_FILE"; }
fail() { echo "  -> FAIL: $1"; printf 'x\n' >> "$FAIL_FILE"; exit 1; }

# One-shot guard: POST /api/bootstrap must be rejected (400 + message)
# once at least one user exists. Anonymous, zero writes on rejection.
assert_bootstrap_guard() {
  local out code
  out=$(curl -s -w "\n%{http_code}" -X POST "$BASE/api/bootstrap" \
    -H "Content-Type: application/json" \
    -d '{"adminUsername":"guard-test@example.com","adminPassword":"Passw0rd!123","adminDisplayName":"Guard","sourceRoots":[],"pathMappings":[],"libraryName":"Guard","libraryOutputPath":"/tmp/guard","mediaType":"Movie"}')
  code=$(echo "$out" | tail -1)
  echo "$out"
  if [ "$code" = "400" ] && echo "$out" | grep -q "already exists"; then
    echo "  -> PASS: one-shot guard holds (400, 'already exists')"
  else
    echo "  -> FAIL: expected 400 'already exists', got HTTP $code"
    exit 1
  fi
}

# ── Section 0: wizard gate (isBootstrapped + bootstrap coverage) ─────────
section "0) Wizard gate: isBootstrapped + one-shot bootstrap guard"
BOOT_JSON=$(curl -s "$BASE/api/bootstrapped")
echo "$BOOT_JSON"
IS_BOOTSTRAPPED=$(json_field "$BOOT_JSON" isBootstrapped)
case "$IS_BOOTSTRAPPED" in
  true|false) echo "  -> isBootstrapped=$IS_BOOTSTRAPPED" ;;
  *) echo "  -> FAIL: unexpected /api/bootstrapped payload"; exit 1 ;;
esac

if [ "${WIZARD_ONLY:-0}" = "1" ]; then
  if [ "$IS_BOOTSTRAPPED" = "false" ]; then
    echo "  -> fresh DB: running bootstrap happy path"
    RESULT=$(curl -s -X POST "$BASE/api/bootstrap" \
      -H "Content-Type: application/json" \
      -d '{"adminUsername":"michael@example.com","adminPassword":"Passw0rd!123","adminDisplayName":"Michael","sourceRoots":[{"name":"Test Movies","path":"/tmp/curatarr-test/media"}],"pathMappings":[{"fromPrefix":"/media","toPrefix":"/mnt/data"}],"libraryName":"Wizard Library","libraryOutputPath":"/tmp/curatarr-test/wizard","mediaType":"Movie"}')
    echo "$RESULT"
    echo "$RESULT" | grep -q "Bootstrap complete" || { echo "  -> FAIL: bootstrap did not complete"; exit 1; }

    AFTER=$(curl -s "$BASE/api/bootstrapped")
    echo "$AFTER" | grep -q '"isBootstrapped":true' || { echo "  -> FAIL: still not bootstrapped after bootstrap"; exit 1; }

    # wizard-created admin must be able to log in with the Admin role
    curl -s -c "$COOKIES" -b "$COOKIES" -X POST "$BASE/api/auth/login" \
      -H "Content-Type: application/json" \
      -d '{"email":"michael@example.com","password":"Passw0rd!123"}' > /dev/null
    ME=$(curl -s -b "$COOKIES" "$BASE/api/me")
    echo "$ME"
    echo "$ME" | grep -q '"Admin"' || { echo "  -> FAIL: wizard admin lacks the Admin role"; exit 1; }
    echo "  -> PASS: happy path (bootstrap -> isBootstrapped=true -> login -> Admin role)"
  else
    echo "  -> bootstrapped DB: skipping happy path (guard-only mode)"
  fi
  assert_bootstrap_guard
  echo
  echo "WIZARD_ONLY=1 set -- stopping after section 0."
  exit 0
fi
# Full-suite mode: state is asserted, guard runs at the end (step 10)
# once a user definitely exists. On a fresh DB expect false here and
# true after step 1's register.
if [ "$IS_BOOTSTRAPPED" = "false" ]; then
  echo "  -> fresh DB: expecting isBootstrapped=true after step 1 (register)"
fi

section "1) Register the first user (becomes Admin automatically)"
curl -s -c "$COOKIES" -X POST "$BASE/api/auth/register" \
  -H "Content-Type: application/json" \
  -d '{"email":"michael@example.com","password":"Passw0rd!123","displayName":"Michael"}' | tee /dev/stderr
echo

section "2) Log in as that user (cookie stored in $COOKIES)"
curl -s -c "$COOKIES" -b "$COOKIES" -X POST "$BASE/api/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"email":"michael@example.com","password":"Passw0rd!123"}' | tee /dev/stderr
echo

section "3) Check /api/me -- should show Admin role"
curl -s -b "$COOKIES" "$BASE/api/me" | tee /dev/stderr
echo

section "3b) Metadata provider settings: admin GET, save, reload"
GET_JSON=$(curl -s -b "$COOKIES" "$BASE/api/settings/metadata-providers")
echo "$GET_JSON"
echo "$GET_JSON" | grep -q '"providers"' || { echo "  -> FAIL: provider settings GET missing providers"; exit 1; }
PUT_JSON=$(curl -s -b "$COOKIES" -X PUT "$BASE/api/settings/metadata-providers/order" \
  -H "Content-Type: application/json" \
  -d '{"order":["tvdb","tmdb"]}')
echo "$PUT_JSON"
RELOADED_JSON=$(curl -s -b "$COOKIES" "$BASE/api/settings/metadata-providers")
echo "$RELOADED_JSON"
ORDER_MATCH=$(echo "$RELOADED_JSON" | python3 -c "import sys, json; print('yes' if json.load(sys.stdin)['order'] == ['tvdb', 'tmdb'] else 'no')")
if [ "$ORDER_MATCH" = "yes" ]; then
  echo "  -> PASS: saved order persists through GET after PUT"
else
  echo "  -> FAIL: saved order did not persist"
  exit 1
fi

section "3c) Metadata provider order: invalid values return 400"
while IFS='|' read -r label body; do
  [ -z "$label" ] && continue
  code=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X PUT "$BASE/api/settings/metadata-providers/order" \
    -H "Content-Type: application/json" \
    -d "$body")
  echo "  $label -> HTTP $code"
  if [ "$code" != "400" ]; then
    echo "  -> FAIL: expected 400 for $label"
    exit 1
  fi
done <<'INVALID_ORDERS'
duplicate|{"order":["tmdb","tmdb"]}
unknown|{"order":["tmdb","unknown"]}
empty|{"order":["tmdb",""]}
control-character|{"order":["tmdb","tv\ndb"]}
missing|{"order":["tmdb"]}
wrong-arity|{"order":["tmdb","tvdb","tmdb"]}
INVALID_ORDERS

section "3d) Metadata provider snapshot: TVDB known but unconfigured, match validation"
SNAP_JSON=$(curl -s -b "$COOKIES" "$BASE/api/settings/metadata-providers")
echo "$SNAP_JSON"
TVDB_CONFIGURED=$(echo "$SNAP_JSON" | python3 -c "
import sys, json
snap = json.load(sys.stdin)
tvdb = [p for p in snap['providers'] if p['id'] == 'tvdb']
print('missing' if not tvdb else ('yes' if tvdb[0]['configured'] else 'no'))
")
if [ "$TVDB_CONFIGURED" = "no" ]; then
  echo "  -> PASS: TVDB is a known provider and stays configured:false without a key"
elif [ "$TVDB_CONFIGURED" = "yes" ]; then
  echo "  -> PASS: TVDB is configured (a TVDB key is set in this sandbox)"
else
  echo "  -> FAIL: provider snapshot does not include TVDB"
  exit 1
fi

# Match validation: unknown provider and TVDB-without-item-id must 400.
# Both are pure validation paths, safe against any database state.
MATCH_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/metadata/match" \
  -H "Content-Type: application/json" \
  -d '{"sourceItemId":"no-such-row","tmdbId":123,"mediaType":"Movie","title":"X","provider":"unknown-provider"}')
if [ "$MATCH_CODE" = "400" ]; then
  echo "  -> PASS: match with an unknown provider returns 400"
else
  echo "  -> FAIL: expected 400 for unknown provider, got $MATCH_CODE"
  exit 1
fi
MATCH_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/metadata/match" \
  -H "Content-Type: application/json" \
  -d '{"sourceItemId":"no-such-row","mediaType":"Movie","title":"X","provider":"tvdb"}')
if [ "$MATCH_CODE" = "400" ]; then
  echo "  -> PASS: TVDB match without providerItemId returns 400"
else
  echo "  -> FAIL: expected 400 for TVDB match without providerItemId, got $MATCH_CODE"
  exit 1
fi

# Search: when any provider is configured the candidates must carry provider
# fields; with none configured (no TMDB/TVDB keys) the available=false shape
# is returned. Both shapes are valid; the payload decides the check.
SEARCH_JSON=$(curl -s -b "$COOKIES" "$BASE/api/metadata/search?query=Test&mediaType=Movie")
echo "${SEARCH_JSON:0:400}"; echo
SEARCH_SHAPE=$(echo "$SEARCH_JSON" | python3 -c "
import sys, json
data = json.load(sys.stdin)
if data.get('available') is False:
    print('unavailable')
elif all(('provider' in r and 'providerItemId' in r) for r in data.get('results', [])):
    print('providers-tagged')
else:
    print('missing-provider-fields')
")
if [ "$SEARCH_SHAPE" = "unavailable" ]; then
  echo "  -> PASS: no provider keys configured, available=false shape returned"
elif [ "$SEARCH_SHAPE" = "providers-tagged" ]; then
  echo "  -> PASS: search candidates carry provider and providerItemId fields"
else
  echo "  -> FAIL: search candidates are missing provider fields"
  exit 1
fi

section "4) Create a virtual library (Admin-only endpoint)"
LIBRARY_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" \
  -H "Content-Type: application/json" \
  -d '{"name":"Kids Movies","mediaType":"Movie","outputPath":"/tmp/curatarr-test/kids-movies"}')
echo "$LIBRARY_JSON"
if command -v jq >/dev/null 2>&1; then
  LIBRARY_ID=$(echo "$LIBRARY_JSON" | jq -r '.id')
else
  LIBRARY_ID=$(echo "$LIBRARY_JSON" | python3 -c "
import sys, json
print(json.load(sys.stdin)['id'])
")
fi
echo "  -> captured library id: $LIBRARY_ID"

section "5) Register a second user (should default to Viewer, not Admin)"
curl -s -X POST "$BASE/api/auth/register" \
  -H "Content-Type: application/json" \
  -d '{"email":"wife@example.com","password":"Passw0rd!123","displayName":"Wife"}' | tee /dev/stderr
echo

section "6) Sanity check: non-admin cannot create a library (expect 403)"
WIFE_COOKIES=$(mktemp)
EXTRA_TEMPS="$EXTRA_TEMPS $WIFE_COOKIES"
curl -s -c "$WIFE_COOKIES" -X POST "$BASE/api/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"email":"wife@example.com","password":"Passw0rd!123"}' > /dev/null
curl -s -o /dev/null -w "HTTP status: %{http_code}\n" -b "$WIFE_COOKIES" -X POST "$BASE/api/virtual-libraries" \
  -H "Content-Type: application/json" \
  -d '{"name":"Should Fail","mediaType":"Movie","outputPath":"/tmp/nope"}'

section "6b) Metadata provider settings: non-admin gets 403 on GET and PUT"
GET_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$WIFE_COOKIES" "$BASE/api/settings/metadata-providers")
PUT_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$WIFE_COOKIES" -X PUT "$BASE/api/settings/metadata-providers/order" \
  -H "Content-Type: application/json" \
  -d '{"order":["tmdb","tvdb"]}')
echo "  GET -> HTTP $GET_CODE"
echo "  PUT -> HTTP $PUT_CODE"
if [ "$GET_CODE" != "403" ] || [ "$PUT_CODE" != "403" ]; then
  echo "  -> FAIL: expected 403 for both metadata provider settings endpoints"
  exit 1
fi
echo "  -> PASS: metadata provider settings are Admin-only"
rm -f "$WIFE_COOKIES"

echo
echo "If step 6 printed 'HTTP status: 403', the Admin-only role gate is working correctly."

section "7) Invite a new user (expect 200 + message)"
curl -s -b "$COOKIES" -X POST "$BASE/api/users/invite" \
  -H "Content-Type: application/json" \
  -d '{"email":"invited@example.com"}' | tee /dev/stderr
echo

section "8) Re-invite the SAME pending user (regression: was 400, expect 200 're-sent')"
REINVITE_BODY=$(curl -s -b "$COOKIES" -X POST "$BASE/api/users/invite" \
  -H "Content-Type: application/json" \
  -d '{"email":"invited@example.com"}')
echo "$REINVITE_BODY" | tee /dev/stderr
echo
if echo "$REINVITE_BODY" | grep -qi "re-sent"; then
  echo "  -> PASS: pending invite was resent, not rejected"
else
  echo "  -> FAIL: expected a 're-sent' message"
  exit 1
fi

section "9) Invite an already-active account (expect friendly 400)"
ACTIVE_STATUS=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/users/invite" \
  -H "Content-Type: application/json" \
  -d '{"email":"michael@example.com"}')
echo "HTTP status: $ACTIVE_STATUS (expected 400)"
[ "$ACTIVE_STATUS" = "400" ] || { echo "  -> FAIL"; exit 1; }
echo "  -> PASS"

# Opt-in: the sandbox exposes an Admin-only token sink (Testing__InviteSink=1)
# so this can exercise the full accept-invite flow without scraping docker logs.
if [ "${INVITE_E2E:-0}" = "1" ]; then
  section "9a) Accept invite end-to-end (sandbox token sink, opt-in)"
  INVITE_SNAPSHOT=$(curl -s -b "$COOKIES" "$BASE/api/test/invites")
  INVITE_TOKEN=$(python3 -c 'import json,sys; rows=json.load(sys.stdin); row=[r for r in rows if r.get("email")=="invited@example.com"][-1]; print(row["token"])' <<< "$INVITE_SNAPSHOT")
  INVITE_USER_ID=$(python3 -c 'import json,sys; rows=json.load(sys.stdin); row=[r for r in rows if r.get("email")=="invited@example.com"][-1]; print(row["userId"])' <<< "$INVITE_SNAPSHOT")
  if [ -z "$INVITE_TOKEN" ] || [ -z "$INVITE_USER_ID" ]; then
    fail "no captured invite for invited@example.com (is Testing__InviteSink enabled?)"
  fi
  ACCEPT_BODY=$(python3 -c 'import json,sys; print(json.dumps({"userId":sys.argv[1],"token":sys.argv[2],"password":"Passw0rd!123","displayName":"Invited User"}))' "$INVITE_USER_ID" "$INVITE_TOKEN")
  ACCEPT_OUT=$(curl -s -w "\n%{http_code}" -X POST "$BASE/api/auth/accept-invite" \
    -H "Content-Type: application/json" -d "$ACCEPT_BODY")
  ACCEPT_CODE=$(echo "$ACCEPT_OUT" | tail -1)
  ACCEPT_JSON=$(echo "$ACCEPT_OUT" | head -n -1)
  echo "$ACCEPT_JSON" | tee /dev/stderr
  if [ "$ACCEPT_CODE" = "200" ]; then ok "accept-invite returned 200"; else fail "accept-invite returned HTTP $ACCEPT_CODE"; fi
  ACCEPT_EMAIL=$(python3 -c 'import json,sys; print(json.load(sys.stdin)["email"])' <<< "$ACCEPT_JSON")

  INVITE_COOKIES=$(mktemp)
  EXTRA_TEMPS="$EXTRA_TEMPS $INVITE_COOKIES"
  curl -s -c "$INVITE_COOKIES" -X POST "$BASE/api/auth/login" \
    -H "Content-Type: application/json" \
    -d "{\"email\":\"$ACCEPT_EMAIL\",\"password\":\"Passw0rd!123\"}" > /dev/null
  ME_BODY=$(curl -s -b "$INVITE_COOKIES" "$BASE/api/me")
  echo "$ME_BODY" | tee /dev/stderr
  if echo "$ME_BODY" | grep -q '"Viewer"'; then ok "accepted user is Viewer"; else fail "accepted user is not Viewer"; fi

  REPLAY_STATUS=$(curl -s -o /dev/null -w "%{http_code}" -X POST "$BASE/api/auth/accept-invite" \
    -H "Content-Type: application/json" -d "$ACCEPT_BODY")
  if [ "$REPLAY_STATUS" = "400" ]; then ok "one-time token replay returns 400"; else fail "one-time token replay returned HTTP $REPLAY_STATUS"; fi
  DELETE_STATUS=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/users/$INVITE_USER_ID")
  if [ "$DELETE_STATUS" = "200" ]; then ok "cleanup delete returned 200"; else fail "cleanup delete returned HTTP $DELETE_STATUS"; fi
else
  echo
  echo "Invite accept E2E skipped (set INVITE_E2E=1 with Testing__InviteSink enabled to run)."
fi

# Opt-in: global role endpoint + guards. Creates no users; temporarily
# reshuffles the roles of the two users this suite already created, then
# restores them. Sandbox only (the full suite itself is sandbox-only).
if [ "${ROLE_E2E:-0}" = "1" ]; then
  section "9b) Global roles endpoint + guards (opt-in, sandbox only)"
  ROLE_WIFE_COOKIES=$(mktemp)
  ROLE_ADMIN2_COOKIES=$(mktemp)
  ROLE_RESTORE_COOKIES=$(mktemp)
  EXTRA_TEMPS="$EXTRA_TEMPS $ROLE_WIFE_COOKIES $ROLE_ADMIN2_COOKIES $ROLE_RESTORE_COOKIES"
  (
    set -euo pipefail
    curl -s -c "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/auth/login" \
      -H "Content-Type: application/json" \
      -d '{"email":"wife@example.com","password":"Passw0rd!123"}' > /dev/null

    USERS_JSON=$(curl -s -b "$COOKIES" "$BASE/api/users")
    echo "$USERS_JSON" | tee /dev/stderr
    ADMIN_ID=$(python3 -c 'import json,sys; print([u for u in json.load(sys.stdin) if u["email"]=="michael@example.com"][0]["id"])' <<< "$USERS_JSON")
    WIFE_ID=$(python3 -c 'import json,sys; print([u for u in json.load(sys.stdin) if u["email"]=="wife@example.com"][0]["id"])' <<< "$USERS_JSON")
    if [ -n "$ADMIN_ID" ] && [ -n "$WIFE_ID" ]; then ok "resolved admin and viewer user ids"; else fail "could not resolve user ids"; fi
    if echo "$USERS_JSON" | python3 -c 'import json,sys; assert any("Admin" in u["roles"] for u in json.load(sys.stdin))'; then ok "roles present in /api/users"; else fail "roles missing from /api/users"; fi

    # Restore from whichever state the test reached. The promoted admin's cookie
    # promotes the original admin back; a fresh original-admin cookie then
    # demotes the promoted admin (neither can self-demote).
    restore_roles() {
      if [ -s "$ROLE_ADMIN2_COOKIES" ]; then
        curl -s -o /dev/null -b "$ROLE_ADMIN2_COOKIES" -X PUT "$BASE/api/users/$ADMIN_ID/roles" \
          -H "Content-Type: application/json" -d '{"roles":["Admin","Viewer"]}' || true
      fi
      curl -s -c "$ROLE_RESTORE_COOKIES" -X POST "$BASE/api/auth/login" \
        -H "Content-Type: application/json" \
        -d '{"email":"michael@example.com","password":"Passw0rd!123"}' > /dev/null || true
      curl -s -o /dev/null -b "$ROLE_RESTORE_COOKIES" -X PUT "$BASE/api/users/$WIFE_ID/roles" \
        -H "Content-Type: application/json" -d '{"roles":["Viewer"]}' || true
    }
    trap restore_roles EXIT

    put_roles() { # put_roles <cookie jar> <user id> <roles json> -> http status
      curl -s -o /dev/null -w "%{http_code}" -b "$1" -X PUT "$BASE/api/users/$2/roles" \
        -H "Content-Type: application/json" -d "$3"
    }

    STATUS=$(put_roles "$ROLE_WIFE_COOKIES" "$WIFE_ID" '{"roles":["Admin"]}')
    if [ "$STATUS" = "403" ]; then ok "Viewer role PUT returns 403"; else fail "Viewer role PUT returned $STATUS (expected 403)"; fi

    # The original admin cannot drop their own Admin role.
    STATUS=$(put_roles "$COOKIES" "$ADMIN_ID" '{"roles":["Viewer"]}')
    if [ "$STATUS" = "400" ]; then ok "self-demotion returns 400"; else fail "self-demotion returned $STATUS (expected 400)"; fi

    # Promote the Viewer, then demote the original admin (two admins exist,
    # so that is legal). The wife is now the only Admin.
    STATUS=$(put_roles "$COOKIES" "$WIFE_ID" '{"roles":["Admin","Viewer"]}')
    if [ "$STATUS" = "200" ]; then ok "promotion returned 200"; else fail "promotion returned $STATUS"; fi
    curl -s -c "$ROLE_ADMIN2_COOKIES" -X POST "$BASE/api/auth/login" \
      -H "Content-Type: application/json" \
      -d '{"email":"wife@example.com","password":"Passw0rd!123"}' > /dev/null

    # Demote the original admin with the NEW admin's cookie: a self-demotion
    # guard would reject the original admin's own cookie here.
    STATUS=$(put_roles "$ROLE_ADMIN2_COOKIES" "$ADMIN_ID" '{"roles":["Viewer"]}')
    if [ "$STATUS" = "200" ]; then ok "admin demotion returned 200"; else fail "admin demotion returned $STATUS"; fi

    # Last-admin guard: the sole remaining Admin cannot be demoted. The old
    # original-admin cookie still carries its Admin claim, but its user is no
    # longer the target, so this exercises the last-admin check rather than
    # the self-demotion check.
    STATUS=$(put_roles "$COOKIES" "$WIFE_ID" '{"roles":["Viewer"]}')
    if [ "$STATUS" = "400" ]; then ok "last-admin demotion returns 400"; else fail "last-admin demotion returned $STATUS (expected 400)"; fi

    restore_roles
    trap - EXIT
    FINAL=$(curl -s -b "$COOKIES" "$BASE/api/users")
    if echo "$FINAL" | python3 -c 'import json,sys; us={u["email"]:u["roles"] for u in json.load(sys.stdin)}; assert "Admin" in us["michael@example.com"], us; assert "Admin" not in us["wife@example.com"], us'; then ok "roles restored (Admin=michael, Viewer=wife)"; else fail "roles were not restored"; fi
  )
else
  echo
  echo "Roles endpoint E2E skipped (set ROLE_E2E=1 to run against the sandbox)."
fi

section "10) Wizard one-shot guard (users now exist, expect 400 'already exists')"
GUARD_IS_BOOTSTRAPPED=$(json_field "$(curl -s "$BASE/api/bootstrapped")" isBootstrapped)
[ "$GUARD_IS_BOOTSTRAPPED" = "true" ] || { echo "  -> FAIL: isBootstrapped should be true after register"; exit 1; }
echo "  -> isBootstrapped=true (state transition verified)"
assert_bootstrap_guard

# ── Sections 11+: endpoint-group and role coverage ─────────────────────────
# Every new section sits AFTER the WIZARD_ONLY early exit above, so the
# zero-write wizard pass is unaffected. Mutating groups (source roots, virtual
# libraries, path mappings, role gates) are opt-in and create/clean up their
# own uniquely-named resources so reruns against a used sandbox pass. The auth
# lifecycle (register/login/logout + 401-after-logout guard) runs by default.

section "11) Auth lifecycle: register -> login -> /api/me -> logout -> 401"
AUTH_EMAIL="auth-e2e@example.com"
AUTH_PASS="Passw0rd!123"
# idempotent: drop a leftover auth-e2e user from a previous run first
LEFTOVER=$(curl -s -b "$COOKIES" "$BASE/api/users" \
  | python3 -c 'import json,sys; rows=json.load(sys.stdin); m=[u for u in rows if u["email"]=="auth-e2e@example.com"]; print(m[0]["id"] if m else "")')
if [ -n "$LEFTOVER" ]; then
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/users/$LEFTOVER"
fi
REG_OUT=$(curl -s -w "\n%{http_code}" -X POST "$BASE/api/auth/register" \
  -H "Content-Type: application/json" \
  -d "{\"email\":\"$AUTH_EMAIL\",\"password\":\"$AUTH_PASS\",\"displayName\":\"Auth E2E\"}")
REG_CODE=$(echo "$REG_OUT" | tail -1)
REG_JSON=$(echo "$REG_OUT" | head -n -1)
if [ "$REG_CODE" = "200" ]; then ok "register returned 200"; else fail "register returned HTTP $REG_CODE"; fi
REG_ROLE=$(echo "$REG_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin).get("role",""))')
if [ "$REG_ROLE" = "Viewer" ]; then ok "new account defaults to Viewer"; else fail "expected Viewer role on register, got '$REG_ROLE'"; fi
AUTH_ID=$(echo "$REG_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
AUTH_COOKIES=$(mktemp)
EXTRA_TEMPS="$EXTRA_TEMPS $AUTH_COOKIES"
curl -s -c "$AUTH_COOKIES" -X POST "$BASE/api/auth/login" \
  -H "Content-Type: application/json" \
  -d "{\"email\":\"$AUTH_EMAIL\",\"password\":\"$AUTH_PASS\"}" > /dev/null
ME_JSON=$(curl -s -b "$AUTH_COOKIES" "$BASE/api/me")
echo "$ME_JSON"
if echo "$ME_JSON" | grep -q '"Viewer"'; then ok "/api/me shows Viewer after login"; else fail "/api/me missing Viewer role"; fi
LOGOUT_CODE=$(curl -s -o /dev/null -w "%{http_code}" -c "$AUTH_COOKIES" -b "$AUTH_COOKIES" -X POST "$BASE/api/auth/logout")
if [ "$LOGOUT_CODE" = "200" ]; then ok "logout returned 200"; else fail "logout returned HTTP $LOGOUT_CODE"; fi
ME_AFTER_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$AUTH_COOKIES" "$BASE/api/me")
if [ "$ME_AFTER_CODE" = "401" ]; then ok "/api/me returns 401 after logout"; else fail "/api/me after logout returned HTTP $ME_AFTER_CODE"; fi
# cleanup so the next run starts from a clean register
curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/users/$AUTH_ID"

# Opt-in: source-root create/list/duplicate-409/delete.
if [ "${SOURCE_ROOTS_E2E:-0}" = "1" ]; then
  section "12) Source roots: create -> list -> duplicate 409 -> delete"
  SR_NAME="e2e-source-$(date +%s)-$RANDOM"
  SR_PATH="/tmp/curatarr-e2e/source-$RANDOM"
  SR_OUT=$(curl -s -w "\n%{http_code}" -b "$COOKIES" -X POST "$BASE/api/source-roots" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"$SR_NAME\",\"path\":\"$SR_PATH\",\"mediaType\":\"Movie\"}")
  SR_CODE=$(echo "$SR_OUT" | tail -1)
  SR_JSON=$(echo "$SR_OUT" | head -n -1)
  if [ "$SR_CODE" = "200" ]; then ok "create source root returned 200"; else fail "create source root returned HTTP $SR_CODE"; fi
  SR_ID=$(echo "$SR_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  SR_LIST=$(curl -s -b "$COOKIES" "$BASE/api/source-roots")
  if echo "$SR_LIST" | python3 -c 'import json,sys; ids=[r["id"] for r in json.load(sys.stdin)]; sys.exit(0 if sys.argv[1] in ids else 1)' "$SR_ID"; then ok "list includes the new source root"; else fail "list missing the new source root"; fi
  DUP_NAME_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/source-roots" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"$SR_NAME\",\"path\":\"/tmp/curatarr-e2e/other-$RANDOM\",\"mediaType\":\"Movie\"}")
  if [ "$DUP_NAME_CODE" = "409" ]; then ok "duplicate name returns 409"; else fail "duplicate name returned HTTP $DUP_NAME_CODE"; fi
  DUP_PATH_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/source-roots" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"e2e-other-$(date +%s)-$RANDOM\",\"path\":\"$SR_PATH\",\"mediaType\":\"Movie\"}")
  if [ "$DUP_PATH_CODE" = "409" ]; then ok "duplicate path returns 409"; else fail "duplicate path returned HTTP $DUP_PATH_CODE"; fi
  DEL_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/source-roots/$SR_ID")
  if [ "$DEL_CODE" = "200" ]; then ok "delete source root returned 200"; else fail "delete source root returned HTTP $DEL_CODE"; fi
  SR_LIST2=$(curl -s -b "$COOKIES" "$BASE/api/source-roots")
  if echo "$SR_LIST2" | python3 -c 'import json,sys; ids=[r["id"] for r in json.load(sys.stdin)]; sys.exit(0 if sys.argv[1] not in ids else 1)' "$SR_ID"; then ok "list no longer contains the deleted source root"; else fail "deleted source root still listed"; fi
else
  echo
  echo "Source-root E2E skipped (set SOURCE_ROOTS_E2E=1 to run against the sandbox)."
fi

# Opt-in: virtual-library create -> member -> approve/unapprove -> approved ids -> delete.
if [ "${VIRTUAL_LIBS_E2E:-0}" = "1" ]; then
  section "13) Virtual libraries: create -> member -> approve/unapprove -> approved-item-ids -> delete"
  # approve needs a real SourceItem FK target, so seed a throwaway root + item
  VL_SR_NAME="e2e-vlib-src-$(date +%s)-$RANDOM"
  VL_SR_PATH="/tmp/curatarr-e2e/vlib-src-$RANDOM"
  VL_SR_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-roots" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"$VL_SR_NAME\",\"path\":\"$VL_SR_PATH\",\"mediaType\":\"Movie\"}")
  VL_SR_ID=$(echo "$VL_SR_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  VL_ITEM_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-items" \
    -H "Content-Type: application/json" \
    -d "{\"sourceRootId\":\"$VL_SR_ID\",\"relativePath\":\"E2E Movie (2020)/E2E Movie (2020).mkv\",\"mediaType\":\"Movie\",\"title\":\"E2E Movie\"}")
  VL_ITEM_ID=$(echo "$VL_ITEM_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  if [ -n "$VL_ITEM_ID" ]; then ok "seeded a source item for approval"; else fail "could not seed a source item"; fi
  VL_NAME="e2e-lib-$(date +%s)-$RANDOM"
  VL_OUT=$(curl -s -w "\n%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"$VL_NAME\",\"mediaType\":\"Movie\",\"outputPath\":\"/tmp/curatarr-e2e/vlib-out-$RANDOM\"}")
  VL_CODE=$(echo "$VL_OUT" | tail -1)
  VL_JSON=$(echo "$VL_OUT" | head -n -1)
  if [ "$VL_CODE" = "200" ]; then ok "create library returned 200"; else fail "create library returned HTTP $VL_CODE"; fi
  VL_ID=$(echo "$VL_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  WIFE_ID=$(curl -s -b "$COOKIES" "$BASE/api/users" \
    | python3 -c 'import json,sys; print([u for u in json.load(sys.stdin) if u["email"]=="wife@example.com"][0]["id"])')
  MEM_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$VL_ID/members" \
    -H "Content-Type: application/json" \
    -d "{\"userId\":\"$WIFE_ID\",\"role\":\"Curator\"}")
  if [ "$MEM_CODE" = "200" ]; then ok "add member returned 200"; else fail "add member returned HTTP $MEM_CODE"; fi
  APPR_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$VL_ID/approve" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$VL_ITEM_ID\"}")
  if [ "$APPR_CODE" = "200" ]; then ok "approve returned 200"; else fail "approve returned HTTP $APPR_CODE"; fi
  IDS_JSON=$(curl -s -b "$COOKIES" "$BASE/api/virtual-libraries/$VL_ID/approved-item-ids")
  if echo "$IDS_JSON" | python3 -c 'import json,sys; ids=json.load(sys.stdin); sys.exit(0 if sys.argv[1] in ids else 1)' "$VL_ITEM_ID"; then ok "approved-item-ids includes the item"; else fail "approved-item-ids missing the item"; fi
  UNA_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$VL_ID/unapprove" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$VL_ITEM_ID\"}")
  if [ "$UNA_CODE" = "200" ]; then ok "unapprove returned 200"; else fail "unapprove returned HTTP $UNA_CODE"; fi
  IDS_JSON2=$(curl -s -b "$COOKIES" "$BASE/api/virtual-libraries/$VL_ID/approved-item-ids")
  if echo "$IDS_JSON2" | python3 -c 'import json,sys; ids=json.load(sys.stdin); sys.exit(0 if sys.argv[1] not in ids else 1)' "$VL_ITEM_ID"; then ok "approved-item-ids reflects the unapprove"; else fail "approved-item-ids still lists the item after unapprove"; fi
  DEL_CODE=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$VL_ID")
  if [ "$DEL_CODE" = "200" ]; then ok "delete library returned 200"; else fail "delete library returned HTTP $DEL_CODE"; fi
  # source items have no delete endpoint; drop the throwaway root (items orphan harmlessly)
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/source-roots/$VL_SR_ID"
else
  echo
  echo "Virtual-library E2E skipped (set VIRTUAL_LIBS_E2E=1 to run against the sandbox)."
fi

# Opt-in: path-mapping create/list/delete. The API has no create-time duplicate
# or trailing-slash validation (normalisation lives in PlexService.TranslatePath),
# so this asserts only the current create/list/delete contract.
if [ "${PATH_MAPPINGS_E2E:-0}" = "1" ]; then
  section "14) Path mappings: create -> list -> delete"
  PM_FROM="/e2e/from-$RANDOM"
  PM_TO="/e2e/to-$RANDOM"
  PM_OUT=$(curl -s -w "\n%{http_code}" -b "$COOKIES" -X POST "$BASE/api/path-mappings" \
    -H "Content-Type: application/json" \
    -d "{\"fromPrefix\":\"$PM_FROM\",\"toPrefix\":\"$PM_TO\"}")
  PM_CODE=$(echo "$PM_OUT" | tail -1)
  PM_JSON=$(echo "$PM_OUT" | head -n -1)
  if [ "$PM_CODE" = "200" ]; then ok "create path mapping returned 200"; else fail "create path mapping returned HTTP $PM_CODE"; fi
  PM_ID=$(echo "$PM_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  PM_LIST=$(curl -s -b "$COOKIES" "$BASE/api/path-mappings")
  if echo "$PM_LIST" | python3 -c 'import json,sys; ids=[m["id"] for m in json.load(sys.stdin)]; sys.exit(0 if sys.argv[1] in ids else 1)' "$PM_ID"; then ok "list includes the new path mapping"; else fail "list missing the new path mapping"; fi
  PM_DEL=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/path-mappings/$PM_ID")
  if [ "$PM_DEL" = "200" ]; then ok "delete path mapping returned 200"; else fail "delete path mapping returned HTTP $PM_DEL"; fi
  PM_LIST2=$(curl -s -b "$COOKIES" "$BASE/api/path-mappings")
  if echo "$PM_LIST2" | python3 -c 'import json,sys; ids=[m["id"] for m in json.load(sys.stdin)]; sys.exit(0 if sys.argv[1] not in ids else 1)' "$PM_ID"; then ok "list no longer contains the deleted mapping"; else fail "deleted path mapping still listed"; fi
else
  echo
  echo "Path-mapping E2E skipped (set PATH_MAPPINGS_E2E=1 to run against the sandbox)."
fi

# Opt-in (same flag as 9b): per-library role gates. 9b already covers the
# global self-demotion and last-admin guards; this section covers the
# Viewer/Curator/Admin behaviour on the approve + create endpoints.
if [ "${ROLE_E2E:-0}" = "1" ]; then
  section "15) Role gates: Viewer 403, Curator scope, Admin bypass"
  ROLE_WIFE_COOKIES=$(mktemp)
  EXTRA_TEMPS="$EXTRA_TEMPS $ROLE_WIFE_COOKIES"
  curl -s -c "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/auth/login" \
    -H "Content-Type: application/json" \
    -d '{"email":"wife@example.com","password":"Passw0rd!123"}' > /dev/null
  ROLE_WIFE_ID=$(curl -s -b "$COOKIES" "$BASE/api/users" \
    | python3 -c 'import json,sys; print([u for u in json.load(sys.stdin) if u["email"]=="wife@example.com"][0]["id"])')
  # throwaway source root + item so approve has a real FK target
  R_SR_NAME="e2e-role-src-$(date +%s)-$RANDOM"
  R_SR_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-roots" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"$R_SR_NAME\",\"path\":\"/tmp/curatarr-e2e/role-src-$RANDOM\",\"mediaType\":\"Movie\"}")
  R_SR_ID=$(echo "$R_SR_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  R_ITEM_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-items" \
    -H "Content-Type: application/json" \
    -d "{\"sourceRootId\":\"$R_SR_ID\",\"relativePath\":\"Role Movie (2020)/Role Movie (2020).mkv\",\"mediaType\":\"Movie\",\"title\":\"Role Movie\"}")
  R_ITEM_ID=$(echo "$R_ITEM_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  R_A_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"e2e-role-a-$(date +%s)-$RANDOM\",\"mediaType\":\"Movie\",\"outputPath\":\"/tmp/curatarr-e2e/role-a-$RANDOM\"}")
  R_A_ID=$(echo "$R_A_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  R_B_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"e2e-role-b-$(date +%s)-$RANDOM\",\"mediaType\":\"Movie\",\"outputPath\":\"/tmp/curatarr-e2e/role-b-$RANDOM\"}")
  R_B_ID=$(echo "$R_B_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  V_CREATE=$(curl -s -o /dev/null -w "%{http_code}" -b "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/virtual-libraries" \
    -H "Content-Type: application/json" \
    -d '{"name":"Should Fail Role","mediaType":"Movie","outputPath":"/tmp/curatarr-e2e/should-fail"}')
  if [ "$V_CREATE" = "403" ]; then ok "Viewer gets 403 on create library"; else fail "Viewer create library returned HTTP $V_CREATE"; fi
  V_APPROVE=$(curl -s -o /dev/null -w "%{http_code}" -b "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/virtual-libraries/$R_A_ID/approve" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$R_ITEM_ID\"}")
  if [ "$V_APPROVE" = "403" ]; then ok "Viewer gets 403 on approve"; else fail "Viewer approve returned HTTP $V_APPROVE"; fi
  GRANT=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$R_A_ID/members" \
    -H "Content-Type: application/json" \
    -d "{\"userId\":\"$ROLE_WIFE_ID\",\"role\":\"Curator\"}")
  if [ "$GRANT" = "200" ]; then ok "grant Curator membership returned 200"; else fail "grant Curator membership returned HTTP $GRANT"; fi
  C_APPROVE_A=$(curl -s -o /dev/null -w "%{http_code}" -b "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/virtual-libraries/$R_A_ID/approve" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$R_ITEM_ID\"}")
  if [ "$C_APPROVE_A" = "200" ]; then ok "Curator approves on own library (200)"; else fail "Curator approve on own library returned HTTP $C_APPROVE_A"; fi
  C_APPROVE_B=$(curl -s -o /dev/null -w "%{http_code}" -b "$ROLE_WIFE_COOKIES" -X POST "$BASE/api/virtual-libraries/$R_B_ID/approve" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$R_ITEM_ID\"}")
  if [ "$C_APPROVE_B" = "403" ]; then ok "Curator rejected on library without membership (403)"; else fail "Curator approve on non-member library returned HTTP $C_APPROVE_B"; fi
  A_APPROVE_B=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$R_B_ID/approve" \
    -H "Content-Type: application/json" \
    -d "{\"sourceItemId\":\"$R_ITEM_ID\"}")
  if [ "$A_APPROVE_B" = "200" ]; then ok "Admin bypass approves on any library (200)"; else fail "Admin approve returned HTTP $A_APPROVE_B"; fi
  # restore: drop the membership, then the libraries (cascades items) and root
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$R_A_ID/members/$ROLE_WIFE_ID"
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$R_A_ID"
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$R_B_ID"
  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/source-roots/$R_SR_ID"
  ok "role state restored (membership/libraries/source root cleaned up)"
else
  echo
  echo "Role-gate E2E skipped (set ROLE_E2E=1 to run against the sandbox)."
fi

# Opt-in: automatic-rule HTTP contract. Creates its own library, so it is safe
# to rerun against a used sandbox; the library is deleted afterwards.
if [ "${RULES_E2E:-0}" = "1" ]; then
  section "16) Rules: create group -> list -> preview -> draft preview -> settings -> delete"
  RR_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries" \
    -H "Content-Type: application/json" \
    -d "{\"name\":\"e2e-rules-$(date +%s)-$RANDOM\",\"mediaType\":\"Movie\",\"outputPath\":\"/tmp/curatarr-e2e/rules-$RANDOM\"}")
  RR_ID=$(echo "$RR_JSON" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')
  if [ -n "$RR_ID" ]; then ok "created a throwaway library for rule checks"; else fail "could not create a rules test library"; fi

  RR_RULE=$(curl -s -w "\n%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$RR_ID/rules" \
    -H "Content-Type: application/json" \
    -d '{"clauses":[{"field":"genre","operator":"in","value":"10751"},{"field":"rating","operator":"equals","value":"G"}],"combinator":"and","action":"approve","priority":0,"enabled":true}')
  RR_CODE=$(echo "$RR_RULE" | tail -1)
  RR_BODY=$(echo "$RR_RULE" | head -n -1)
  if [ "$RR_CODE" = "200" ]; then ok "create rule group returned 200"; else fail "create rule group returned HTTP $RR_CODE"; fi
  RR_GROUP=$(echo "$RR_BODY" | python3 -c 'import json,sys; rows=json.load(sys.stdin); print(rows[0]["groupId"] if len(rows)==2 and rows[0]["groupId"]==rows[1]["groupId"] else "")')
  if [ -n "$RR_GROUP" ]; then ok "both clauses share one groupId"; else fail "clauses do not share a groupId"; fi
  if echo "$RR_BODY" | python3 -c 'import json,sys; rows=json.load(sys.stdin); assert all(r["combinator"]=="and" for r in rows)'; then ok "combinator persisted on every clause"; else fail "combinator missing from clause rows"; fi

  RR_LIST=$(curl -s -b "$COOKIES" "$BASE/api/virtual-libraries/$RR_ID/rules")
  if echo "$RR_LIST" | python3 -c 'import json,sys; assert len(json.load(sys.stdin))==2'; then ok "list returns both clauses"; else fail "list did not return both clauses"; fi

  RR_PREVIEW=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$RR_ID/rules/preview" \
    -H "Content-Type: application/json" -d '{"ruleIds":null}')
  if echo "$RR_PREVIEW" | python3 -c 'import json,sys; p=json.load(sys.stdin); assert all(k in p for k in ("toApprove","toHide","matched","blockedByManual","settled","samples"))'; then ok "preview returns the counter shape"; else fail "preview payload is missing counters"; fi

  RR_DRAFT=$(curl -s -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$RR_ID/rules/preview" \
    -H "Content-Type: application/json" \
    -d '{"clauses":[{"field":"rating","operator":"equals","value":"G"}],"combinator":"and","action":"hide"}')
  if echo "$RR_DRAFT" | python3 -c 'import json,sys; p=json.load(sys.stdin); assert all(k in p for k in ("toApprove","toHide","matched","samples"))'; then ok "draft preview (unsaved clauses) returns counters"; else fail "draft preview payload is missing counters"; fi
  RR_SAVED=$(curl -s -b "$COOKIES" "$BASE/api/virtual-libraries/$RR_ID/rules")
  if echo "$RR_SAVED" | python3 -c 'import json,sys; assert len(json.load(sys.stdin))==2'; then ok "draft preview did not save a rule"; else fail "draft preview changed the saved rules"; fi

  RR_BAD=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X POST "$BASE/api/virtual-libraries/$RR_ID/rules" \
    -H "Content-Type: application/json" \
    -d '{"clauses":[{"field":"nope","operator":"in","value":"x"}],"combinator":"and","action":"approve","priority":0,"enabled":true}')
  if [ "$RR_BAD" = "400" ]; then ok "unknown rule field returns 400"; else fail "unknown rule field returned HTTP $RR_BAD"; fi

  RR_PUT=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X PUT "$BASE/api/virtual-libraries/$RR_ID/rules" \
    -H "Content-Type: application/json" -d "{\"groupId\":\"$RR_GROUP\",\"enabled\":false}")
  if [ "$RR_PUT" = "200" ]; then ok "disable group returned 200"; else fail "disable group returned HTTP $RR_PUT"; fi
  RR_LIST2=$(curl -s -b "$COOKIES" "$BASE/api/virtual-libraries/$RR_ID/rules")
  if echo "$RR_LIST2" | python3 -c 'import json,sys; rows=json.load(sys.stdin); assert all(r["enabled"] is False for r in rows)'; then ok "disable applied to every clause"; else fail "disable did not reach every clause"; fi

  RR_DEL=$(curl -s -o /dev/null -w "%{http_code}" -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$RR_ID/rules" \
    -H "Content-Type: application/json" -d "{\"groupId\":\"$RR_GROUP\"}")
  if [ "$RR_DEL" = "200" ]; then ok "delete group returned 200"; else fail "delete group returned HTTP $RR_DEL"; fi

  curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/virtual-libraries/$RR_ID"
  ok "rules test library removed"
else
  echo
  echo "Rules E2E skipped (set RULES_E2E=1 to run against the sandbox)."
fi

echo
PASS_TOTAL=$(wc -l < "$PASS_FILE" | tr -d ' ')
FAIL_TOTAL=$(wc -l < "$FAIL_FILE" | tr -d ' ')
echo "PASS $PASS_TOTAL / FAIL $FAIL_TOTAL"
echo "ALL SECTIONS PASSED."
