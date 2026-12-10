#!/usr/bin/env bash
# Scripted check of what stands in for a WAF (T32 criteria 3 and 5): HTTPS only, TLS 1.2+, HSTS and the security
# headers, default deny, CORS for the PWA origins only, and (with --burst) the anonymous rate limit.
#   infra/scripts/check-edge.sh app.<domain> pos.<domain> admin.<domain> [--burst]
# --burst sends 130 anonymous calls: the caller's IP is then limited for a minute, so run it outside opening hours.
# Exit code 0 when every check passes; each line prints PASS or FAIL.
set -uo pipefail

API=${1:?API host, e.g. app.example.com}
POS=${2:?POS host, e.g. pos.example.com}
ADMIN=${3:?back-office host, e.g. admin.example.com}
BURST=${4:-}
failures=0

pass() { echo "PASS  $*"; }
fail() { echo "FAIL  $*"; failures=$((failures + 1)); }
status() { curl -s -o /dev/null -w '%{http_code}' --max-time 20 "$@"; }
header() { # url, header name → value (case-insensitive name)
  curl -s -D - -o /dev/null --max-time 20 "$1" | tr -d '\r' | awk -v n="$(echo "$2" | tr 'A-Z' 'a-z')" -F': ' 'tolower($1)==n { print $2 }' | tail -1
}

for host in "$API" "$POS" "$ADMIN"; do
  code=$(status "https://$host/health")
  [ "$code" = 200 ] && pass "$host: https /health 200" || fail "$host: https /health returned $code"

  # Plain HTTP must not serve content: refused, or a redirect to https.
  code=$(curl -s -o /dev/null -w '%{http_code} %{redirect_url}' --max-time 10 "http://$host/health" || true)
  case "$code" in
    000*|"") pass "$host: http refused" ;;
    30[1278]\ https://*) pass "$host: http redirects to https ($code)" ;;
    *) fail "$host: http answered $code" ;;
  esac

  if curl -s -o /dev/null --max-time 10 --tlsv1.0 --tls-max 1.1 "https://$host/health" 2>/dev/null; then
    fail "$host: TLS 1.0/1.1 accepted"
  else
    pass "$host: TLS below 1.2 refused"
  fi
  if curl -s -o /dev/null --max-time 10 --tlsv1.2 --tls-max 1.2 "https://$host/health"; then
    pass "$host: TLS 1.2 accepted"
  else
    fail "$host: TLS 1.2 refused"
  fi

  hsts=$(header "https://$host/health" Strict-Transport-Security)
  [[ "$hsts" =~ max-age=([0-9]+) ]] && [ "${BASH_REMATCH[1]}" -ge 31536000 ] \
    && pass "$host: HSTS $hsts" || fail "$host: HSTS missing or under a year ('$hsts')"
  for expected in "X-Content-Type-Options: nosniff" "X-Frame-Options: DENY" "Referrer-Policy: no-referrer" \
                  "Content-Security-Policy: frame-ancestors 'none'"; do
    name=${expected%%: *}; want=${expected#*: }
    got=$(header "https://$host/health" "$name")
    [ "$got" = "$want" ] && pass "$host: $name" || fail "$host: $name is '$got', expected '$want'"
  done
  powered=$(header "https://$host/health" X-Powered-By)
  [ -z "$powered" ] && pass "$host: no X-Powered-By" || fail "$host: X-Powered-By $powered"
done

# The PWAs: the shell's settings are never cached.
for host in "$POS" "$ADMIN"; do
  cache=$(header "https://$host/client-config.json" Cache-Control)
  [[ "$cache" == *no-store* ]] && pass "$host: client-config.json no-store" || fail "$host: client-config.json Cache-Control '$cache'"
done

# Default deny on the API.
code=$(status "https://$API/api/catalog/staff")
[ "$code" = 401 ] && pass "$API: protected route 401 without a token" || fail "$API: protected route returned $code"

# CORS: the PWA origins only.
preflight() { curl -s -D - -o /dev/null --max-time 20 -X OPTIONS "https://$API/api/ordering/orders" \
  -H "Origin: $1" -H 'Access-Control-Request-Method: POST' -H 'Access-Control-Request-Headers: authorization,content-type' \
  | tr -d '\r' | awk -F': ' 'tolower($1)=="access-control-allow-origin" { print $2 }'; }
[ "$(preflight "https://$POS")" = "https://$POS" ] && pass "CORS allows https://$POS" || fail "CORS refuses https://$POS"
[ "$(preflight "https://$ADMIN")" = "https://$ADMIN" ] && pass "CORS allows https://$ADMIN" || fail "CORS refuses https://$ADMIN"
[ -z "$(preflight "https://evil.example")" ] && pass "CORS refuses another origin" || fail "CORS allows https://evil.example"

if [ "$BURST" = "--burst" ]; then
  limited=
  for _ in $(seq 1 130); do
    code=$(status "https://$API/api/catalog/_ping")
    [ "$code" = 429 ] && { limited=1; break; }
  done
  if [ -n "$limited" ]; then
    retry=$(header "https://$API/api/catalog/_ping" Retry-After)
    [ -n "$retry" ] && pass "$API: anonymous rate limit 429 with Retry-After $retry" || fail "$API: 429 without Retry-After"
  else
    fail "$API: 130 anonymous calls in a row were never limited"
  fi
fi

echo "$failures check(s) failed."
exit $((failures > 0))
