#!/usr/bin/env bash
# Scripted SignalR scan-progress check (sandbox only).
#
# Connects a real SignalR client (the @microsoft/signalr package already in
# Curatarr.Web/node_modules) to $BASE/hubs/scan with the admin auth cookie,
# triggers POST /api/scan, captures every "ScanProgress" frame, and asserts:
#   - at least one frame arrived;
#   - `completed` is non-decreasing within each distinct `total` group
#     (totals change per source root and shows re-emit the same completed
#     count per episode, so strictly increasing across ALL frames would be
#     wrong and flaky);
#   - there is NO terminal ScanProgress frame -- termination is observed via
#     frames stopping plus GET /api/activity/scan-status returning
#     running=false (and no error field set).
#
# Opt-in like the other mutating suites (it registers one throwaway source
# root so the scan has something to emit frames for, and deletes it after):
#
#   BASE=http://localhost:5001 SCAN_SIGNALR_E2E=1 ./test-signalr-scan.sh
#
# Env:
#   BASE                          default http://localhost:5001
#   ADMIN_EMAIL / ADMIN_PASSWORD  sandbox admin credentials
#   MEDIA_HOST_DIR                host dir backing the container's /media
#                                 (default /Volumes/data)
#   SCAN_SIGNALR_E2E              must be 1 to run (consistent with *_E2E suites)
#   CURATARR_TEST_ALLOW_PROD_PORT set to 1 to (deliberately) allow port 5000
set -euo pipefail

if [ "${SCAN_SIGNALR_E2E:-0}" != "1" ]; then
  echo "SignalR scan E2E skipped (opt-in). Run it with:"
  echo "  BASE=http://localhost:5001 SCAN_SIGNALR_E2E=1 $0"
  exit 0
fi

SCRIPT_DIR=$(cd "$(dirname "$0")" && pwd)
WS_PKG="$SCRIPT_DIR/Curatarr.Web/node_modules/ws"
[ -d "$WS_PKG" ] || { echo "FAIL: ws not found at $WS_PKG (run npm install in Curatarr.Web)"; exit 1; }

BASE="${BASE:-http://localhost:5001}"
ADMIN_EMAIL="${ADMIN_EMAIL:-michael@example.com}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-Passw0rd!123}"
MEDIA_HOST_DIR="${MEDIA_HOST_DIR:-/Volumes/data}"

# Same prod guard as test-scan-pipeline.sh: this suite triggers a scan and
# registers a source root -- never point it at prod by accident.
case "$BASE" in
  *:5000|*:5000/*)
    if [ "${CURATARR_TEST_ALLOW_PROD_PORT:-0}" != "1" ]; then
      echo "REFUSING to run: BASE='$BASE' targets port 5000 (prod). Run it against"
      echo "the sandbox instead:  BASE=http://localhost:5001 SCAN_SIGNALR_E2E=1 $0"
      exit 2
    fi ;;
esac

COOKIES=$(mktemp)
FRAMES_FILE=$(mktemp)
READY_FILE=$(mktemp)
STOP_FILE=$(mktemp)
NODE_LOG=$(mktemp)
PASS_FILE=$(mktemp)
FAIL_FILE=$(mktemp)
EXTRA_TEMPS="$PASS_FILE $FAIL_FILE"
trap cleanup EXIT

section() { echo; echo "=== $1 ==="; }
ok()   { echo "  -> PASS: $1"; printf 'x\n' >> "$PASS_FILE"; }
fail() { echo "  -> FAIL: $1"; printf 'x\n' >> "$FAIL_FILE"; exit 1; }

RUN_TAG="curatarr-signalr-test-$$"
CT_SOURCE_DIR="/media/$RUN_TAG/media/movies"
HOST_RUN_DIR="$MEDIA_HOST_DIR/$RUN_TAG"
HOST_SOURCE_DIR="$HOST_RUN_DIR/media/movies"
ROOT_ID=""
NODE_PID=""

cleanup() {
  rc=$?
  set +e
  echo
  if [ "$rc" -ne 0 ]; then echo "=== FAILED (exit $rc) -- cleaning up created state ==="; fi
  [ -n "$NODE_PID" ] && kill "$NODE_PID" 2>/dev/null
  [ -n "$ROOT_ID" ] && curl -s -o /dev/null -b "$COOKIES" -X DELETE "$BASE/api/source-roots/$ROOT_ID"
  rm -rf "$HOST_RUN_DIR"
  rm -f "$COOKIES" "$FRAMES_FILE" "$READY_FILE" "$STOP_FILE" "$NODE_LOG" $EXTRA_TEMPS
  exit "$rc"
}

# ── 1) Preflight + login ─────────────────────────────────────────────────────
section "1) Preflight + admin login ($ADMIN_EMAIL)"
BOOT=$(curl -s "$BASE/api/bootstrapped")
echo "$BOOT"
echo "$BOOT" | grep -q '"isBootstrapped":true' || fail "API at $BASE is not bootstrapped (run the sandbox first)"
curl -s -c "$COOKIES" -X POST "$BASE/api/auth/login" -H "Content-Type: application/json" \
  -d "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"$ADMIN_PASSWORD\"}" > /dev/null
curl -s -b "$COOKIES" "$BASE/api/me" | grep -q '"Admin"' || fail "login did not yield the Admin role"
# cookie header for the WebSocket/negotiate handshake
COOKIE_HEADER=$(python3 -c '
import sys
pairs = []
for line in open(sys.argv[1]):
    if "\t" not in line: continue
    if line.startswith("# "): continue            # real comment lines
    if line.startswith("#HttpOnly_"): line = line[len("#HttpOnly_"):]
    f = line.rstrip("\n").split("\t")
    if len(f) < 7: continue
    pairs.append(f[5] + "=" + f[6])
print("; ".join(pairs))
' "$COOKIES")
[ -n "$COOKIE_HEADER" ] || fail "could not extract the auth cookie from the jar"
ok "logged in, cookie extracted"

# ── 2) Seed one scannable source root (frames are emitted per item) ──────────
section "2) Seed a small source root under the container's /media"
mkdir -p "$HOST_SOURCE_DIR"
for n in 1 2 3; do
  D="$HOST_SOURCE_DIR/SignalR Probe $RUN_TAG-$n (20$n$n)"
  mkdir -p "$D"
  echo "fake video bytes" > "$D/SignalR Probe $RUN_TAG-$n (20$n$n).mkv"
done
ROOT_JSON=$(curl -s -b "$COOKIES" -X POST "$BASE/api/source-roots" -H "Content-Type: application/json" \
  -d "{\"name\":\"SignalR Test $RUN_TAG\",\"path\":\"$CT_SOURCE_DIR\",\"mediaType\":\"Movie\"}")
echo "$ROOT_JSON"
ROOT_ID=$(echo "$ROOT_JSON" | python3 -c 'import sys,json; print(json.load(sys.stdin)["id"])')
[ -n "$ROOT_ID" ] || fail "could not create the source root"
ok "source root created ($ROOT_ID) with 3 movie folders"

# ── 3) Connect the SignalR client, then trigger the scan ────────────────────
section "3) Connect to /hubs/scan and trigger POST /api/scan"
SR_BASE="$BASE" SR_COOKIE="$COOKIE_HEADER" \
SR_FRAMES_FILE="$FRAMES_FILE" SR_READY_FILE="$READY_FILE" SR_STOP_FILE="$STOP_FILE" \
SR_WS_DIR="$SCRIPT_DIR/Curatarr.Web" \
node --input-type=commonjs -e '
// Minimal SignalR JSON-protocol client: curl-equivalent negotiate via fetch,
// then a raw WebSocket carrying the auth cookie. The @microsoft/signalr
// package in Curatarr.Web/node_modules does not forward `headers` to its
// Node WebSocket in this setup (connection closed before hub handshake), so
// the raw client is the reliable path here. Protocol: newline-delimited JSON
// records separated by \x1e, handshake {"protocol":"json","version":1}.
const fs = require("fs");
const WebSocket = require(process.env.SR_WS_DIR + "/node_modules/ws");
const framesFile = process.env.SR_FRAMES_FILE;
let frames = 0;

(async () => {
  const res = await fetch(process.env.SR_BASE + "/hubs/scan/negotiate?negotiateVersion=1", {
    method: "POST",
    headers: { Cookie: process.env.SR_COOKIE },
  });
  if (!res.ok) {
    fs.writeFileSync(process.env.SR_READY_FILE, "error: negotiate HTTP " + res.status);
    process.exit(1);
  }
  const neg = await res.json();
  const ws = new WebSocket(
    process.env.SR_BASE.replace(/^http/, "ws") + "/hubs/scan?id=" + encodeURIComponent(neg.connectionToken),
    { headers: { Cookie: process.env.SR_COOKIE } });

  let buf = "";
  ws.on("open", () => {
    ws.send(JSON.stringify({ protocol: "json", version: 1 }) + "\x1e");
    fs.writeFileSync(process.env.SR_READY_FILE, "connected");
  });
  ws.on("message", (data) => {
    buf += data.toString();
    let idx;
    while ((idx = buf.indexOf("\x1e")) >= 0) {
      const record = buf.slice(0, idx);
      buf = buf.slice(idx + 1);
      if (!record) continue;
      let msg;
      try { msg = JSON.parse(record); } catch { continue; }
      if (msg.type === 1 && msg.target === "ScanProgress") {
        frames++;
        fs.appendFileSync(framesFile, JSON.stringify(msg.arguments[0]) + "\n");
      }
    }
  });
  ws.on("error", (e) => {
    if (!fs.existsSync(process.env.SR_READY_FILE))
      fs.writeFileSync(process.env.SR_READY_FILE, "error: " + e.message);
    process.exit(1);
  });
  ws.on("close", () => process.exit(0));

  const pollStop = setInterval(() => {
    if (fs.existsSync(process.env.SR_STOP_FILE)) {
      clearInterval(pollStop);
      setTimeout(() => { try { ws.close(); } catch {} console.log("frames=" + frames); process.exit(0); }, 1500); // drain late frames
    }
  }, 250);
  setTimeout(() => { console.error("node client timed out after 180s"); process.exit(2); }, 180000);
})();
' > "$NODE_LOG" 2>&1 &
NODE_PID=$!

for _ in $(seq 1 40); do
  READY=$(cat "$READY_FILE" 2>/dev/null || true)
  [ -n "$READY" ] && break
  sleep 0.5
done
if [ "$READY" != "connected" ]; then
  echo "node client did not connect: $READY"; cat "$NODE_LOG" || true
  fail "SignalR client failed to connect (negotiate/WebSocket/cookie problem)"
fi
ok "hub connection established (WebSocket + cookie auth)"

SCAN_OUT=$(curl -s --max-time 180 -b "$COOKIES" -X POST "$BASE/api/scan")
echo "$SCAN_OUT"
echo "$SCAN_OUT" | grep -q '"scanned"' || fail "POST /api/scan did not return a scan summary"

# ── 4) Wait for the scan to end via scan-status (no terminal frame exists) ──
section "4) Poll /api/activity/scan-status until the scan terminates"
FINAL_STATUS=""
for _ in $(seq 1 240); do
  STATUS=$(curl -s -b "$COOKIES" "$BASE/api/activity/scan-status")
  RUNNING=$(echo "$STATUS" | python3 -c 'import sys,json; print(str(json.load(sys.stdin)["running"]).lower())')
  if [ "$RUNNING" = "false" ]; then FINAL_STATUS="$STATUS"; break; fi
  sleep 0.5
done
echo "final scan-status: ${FINAL_STATUS:-<timeout, still running>}"
[ -n "$FINAL_STATUS" ] || fail "scan never terminated (running stayed true for 120s)"
touch "$STOP_FILE"
wait "$NODE_PID" 2>/dev/null || true
NODE_PID=""
echo "node client: $(cat "$NODE_LOG")"

# ── 5) Assertions ────────────────────────────────────────────────────────────
section "5) Frame assertions"
if python3 - "$FRAMES_FILE" <<'PYEOF'
import json, sys

frames = []
for line in open(sys.argv[1]):
    line = line.strip()
    if line:
        frames.append(json.loads(line))

print(f"  frames captured: {len(frames)}")
assert len(frames) >= 1, "no ScanProgress frames captured"

# completed must be non-decreasing WITHIN each distinct total group.
# Frames are emitted per source root (so `total` changes mid-scan) and shows
# re-emit the same completed count per episode -- only per-group monotonicity
# is a real contract.
groups = {}
for f in frames:
    groups.setdefault(f["total"], []).append(f["completed"])
for total, completions in groups.items():
    print(f"  total={total}: completed sequence {completions}")
    for a, b in zip(completions, completions[1:]):
        assert b >= a, f"completed went backwards within total={total}: {a} -> {b}"

# every frame's completed must be within (0, total]
for f in frames:
    assert 0 < f["completed"] <= f["total"], f"completed {f['completed']} out of range for total {f['total']}"

# per the current API there is no terminal ScanProgress frame: Status is only
# "Found"/"PartialMatch". Assert that so a future "Finished" status changes
# this test consciously rather than by accident.
statuses = {f["status"] for f in frames}
print(f"  frame statuses: {sorted(statuses)}")
assert statuses <= {"Found", "PartialMatch"}, f"unexpected frame statuses: {statuses}"
sys.exit(0)
PYEOF
then
  ok "frames captured; completed non-decreasing per total; statuses Found/PartialMatch only"
else
  fail "frame assertions failed (see assertion output above)"
fi

RUNNING_FINAL=$(echo "$FINAL_STATUS" | python3 -c 'import sys,json; print(str(json.load(sys.stdin)["running"]).lower())')
if [ "$RUNNING_FINAL" = "false" ]; then
  ok "scan terminated: final scan-status running=false"
else
  fail "final scan-status running=$RUNNING_FINAL (expected false)"
fi
# The snapshot carries no error field today; if one ever appears it must be empty.
if echo "$FINAL_STATUS" | python3 -c 'import sys,json; d=json.load(sys.stdin); err=d.get("error"); sys.exit(1 if err else 0)'; then
  ok "final scan-status carries no error"
else
  fail "final scan-status carries an error field"
fi

FRAME_COUNT=$(wc -l < "$FRAMES_FILE" | tr -d ' ')
echo
PASS_TOTAL=$(wc -l < "$PASS_FILE" | tr -d ' ')
FAIL_TOTAL=$(wc -l < "$FAIL_FILE" | tr -d ' ')
echo "PASS $PASS_TOTAL / FAIL $FAIL_TOTAL (frames=$FRAME_COUNT)"
echo "ALL SECTIONS PASSED."
