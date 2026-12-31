#!/usr/bin/env bash
# End-to-end check of a running API against a real, empty SQL Server database.
set -euo pipefail
BASE=${BASE:-http://127.0.0.1:5080}
: "${ADMIN_EMAIL:?}" "${ADMIN_PASSWORD:?}" "${CONNECTOR_KEY:?}"

expect() { # expected-status method path [json] [token]
  local code
  code=$(curl -sS -o /tmp/body -w '%{http_code}' -X "$2" "$BASE$3" -H 'Content-Type: application/json' \
    ${4:+-d "$4"} ${5:+-H "Authorization: Bearer $5"})
  [ "$code" = "$1" ] || { echo "FAIL $2 $3: got $code, wanted $1"; cat /tmp/body; exit 1; }
  echo "PASS $1 $2 $3"
}
login() { expect 200 POST /api/auth/login "{\"email\":\"$1\",\"password\":\"$2\"}" >/dev/null; jq -r .accessToken /tmp/body; }

expect 200 GET /health
expect 200 GET /openapi/v1.json
expect 200 GET /scalar/v1
expect 401 GET /api/customers
if [[ -n "${ERP_BOOTSTRAP_KEY:-}" ]]; then
  expect 200 GET /health/ready
  jq -e '.setupAvailable and .database == "ready"' /tmp/body >/dev/null
  setup=$(jq -nc --arg email "$ADMIN_EMAIL" --arg password "$ADMIN_PASSWORD" --arg key "$ERP_BOOTSTRAP_KEY" '{email:$email,password:$password,key:$key}')
  expect 403 POST /api/auth/setup "$(jq -c '.key="invalid"' <<<"$setup")"
  expect 204 POST /api/auth/setup "$setup"
  expect 409 POST /api/auth/setup "$setup"
  expect 200 GET /health/ready
  jq -e '.setupAvailable == false' /tmp/body >/dev/null
fi
expect 401 POST /api/auth/login "{\"email\":\"$ADMIN_EMAIL\",\"password\":\"wrong-password\"}"
ADMIN=$(login "$ADMIN_EMAIL" "$ADMIN_PASSWORD")
expect 200 GET /api/auth/me "" "$ADMIN"
expect 201 POST /api/customers '{"name":"ABC Industries","email":"buyer@example.com"}' "$ADMIN"; CUSTOMER=$(jq .id /tmp/body)
expect 400 POST /api/customers '{"name":""}' "$ADMIN"
expect 201 POST /api/products '{"sku":"M10","name":"M10 bolt","unit":"Nos","price":10}' "$ADMIN"; PRODUCT=$(jq .id /tmp/body)
expect 409 POST /api/products '{"sku":"M10","name":"Duplicate","unit":"Nos","price":1}' "$ADMIN"
ENQUIRY="{\"customerId\":$CUSTOMER,\"source\":\"email\",\"eventId\":\"demo-01\",\"lines\":[{\"productId\":$PRODUCT,\"quantity\":1000}]}"
expect 201 POST /api/enquiries "$ENQUIRY" "$ADMIN"; ID=$(jq .id /tmp/body)
expect 409 POST /api/enquiries "$ENQUIRY" "$ADMIN"
expect 204 PUT "/api/enquiries/$ID/status" '{"status":"Open"}' "$ADMIN"
expect 200 GET /api/enquiries "" "$ADMIN"
expect 200 GET /api/dashboard "" "$ADMIN"
expect 204 POST /api/users '{"email":"viewer@example.com","password":"Viewer-Test-123!","role":"Viewer"}' "$ADMIN"
expect 200 GET /api/users "" "$ADMIN"
VIEWER=$(login viewer@example.com 'Viewer-Test-123!')
expect 200 GET /api/customers "" "$VIEWER"
expect 403 POST /api/customers '{"name":"Nope"}' "$VIEWER"
expect 403 GET /api/users "" "$VIEWER"
expect 401 POST /api/tally/stock '{"items":[{"name":"M10","unit":"Nos","quantity":600}]}'
code=$(curl -sS -o /tmp/body -w '%{http_code}' -X POST "$BASE/api/tally/stock" -H 'Content-Type: application/json' \
  -H "X-Connector-Key: $CONNECTOR_KEY" -d '{"items":[{"name":"M10","unit":"Nos","quantity":600}]}')
[ "$code" = 204 ] || { echo "FAIL connector push: $code"; cat /tmp/body; exit 1; }
echo "PASS connector push"
expect 200 GET /api/tally/stock "" "$VIEWER"
jq -e 'length == 1 and .[0].quantity == 600' /tmp/body >/dev/null

draft=$(jq -nc --argjson id "$ID" '{enquiryId:$id,previousRevision:0,taxPercent:18,validUntil:"2099-01-01"}')
expect 403 POST /api/quotations/draft "$draft" "$VIEWER"
expect 200 POST /api/quotations/draft "$draft" "$ADMIN"
Q=$(jq .id /tmp/body)
jq -e '.sheet.total == 11800 and .revision == 1' /tmp/body
expect 200 POST /api/quotations/draft "$draft" "$ADMIN"
test "$Q" = "$(jq .id /tmp/body)"
expect 409 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
review='{"approve":true,"confirmRecipient":"buyer@example.com"}'
expect 403 POST "/api/quotations/$Q/review" "$review" "$VIEWER"
expect 409 POST "/api/quotations/$Q/review" '{"approve":true,"confirmRecipient":"wrong@example.com"}' "$ADMIN"
expect 200 POST "/api/quotations/$Q/review" "$review" "$ADMIN"
expect 200 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
grep -aq '^%PDF-' /tmp/body
expect 200 GET "/api/quotations?enquiryId=$ID" "" "$VIEWER"
expect 200 PUT "/api/products/$PRODUCT" '{"sku":"M10","name":"M10 bolt","unit":"Nos","price":11}' "$ADMIN"
expect 409 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
expect 200 POST /api/quotations/draft "$(jq -c '.previousRevision=1' <<<"$draft")" "$ADMIN"
Q2=$(jq .id /tmp/body)
jq -e '.revision == 2 and .sheet.total == 12980 and .approved == null' /tmp/body
expect 200 POST "/api/quotations/$Q2/review" '{"approve":false}' "$ADMIN"
expect 409 POST "/api/quotations/$Q2/review" "$review" "$ADMIN"
expect 409 GET "/api/quotations/$Q2/pdf" "" "$ADMIN"
