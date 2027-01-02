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
expect 201 POST /api/customers '{"name":"ABC Industries","email":"buyer@example.com","gstin":"TESTGST","phone":"12345","address":"Buyer Street"}' "$ADMIN"; CUSTOMER=$(jq .id /tmp/body)
expect 400 POST /api/customers '{"name":""}' "$ADMIN"
expect 201 POST /api/products '{"sku":"M10","name":"M10 bolt","unit":"Nos","price":10}' "$ADMIN"; PRODUCT=$(jq .id /tmp/body)
expect 409 POST /api/products '{"sku":"M10","name":"Duplicate","unit":"Nos","price":1}' "$ADMIN"
ENQUIRY="{\"customerId\":$CUSTOMER,\"source\":\"email\",\"eventId\":\"demo-01\",\"lines\":[{\"productId\":$PRODUCT,\"quantity\":100}]}"
expect 201 POST /api/enquiries "$ENQUIRY" "$ADMIN"; ID=$(jq .id /tmp/body)
expect 409 POST /api/enquiries "$ENQUIRY" "$ADMIN"
expect 204 PUT "/api/enquiries/$ID/status" '{"status":"Open"}' "$ADMIN"
expect 200 GET /api/enquiries "" "$ADMIN"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready and .lastSyncUtc==null and (.notices|length)>0 and .warnings==[]' /tmp/body
expect 200 GET /api/dashboard "" "$ADMIN"
expect 204 POST /api/users '{"email":"viewer@example.com","password":"Viewer-Test-123!","role":"Viewer"}' "$ADMIN"
expect 200 GET /api/users "" "$ADMIN"
VIEWER=$(login viewer@example.com 'Viewer-Test-123!')
expect 403 PUT /api/general '{}' "$VIEWER"
expect 204 PUT /api/general '{"name":"Test Seller","terms":"Shared terms","quoteTerms":"Quotation rules","invoiceTerms":"Invoice rules"}' "$ADMIN"
expect 200 GET /api/customers "" "$VIEWER"
source tests/briefs.sh
expect 403 POST /api/customers '{"name":"Nope"}' "$VIEWER"
expect 403 GET /api/users "" "$VIEWER"
if [[ "${Tally__CloudTest:-}" == true ]]; then
  key_path='/api/tally/pilot/key?revoke=false'
  check_key() {
    test "$(curl -sS -o /tmp/connection -w '%{http_code}' -H "X-Connector-Key: $1" "$BASE/api/accounting/v1/connection")" = "$2"
  }
  expect 403 POST "$key_path" "" "$VIEWER"
  expect 200 POST "$key_path" "" "$ADMIN"
  old_key=$(jq -er .key /tmp/body)
  expect 200 POST "$key_path" "" "$ADMIN"
  CONNECTOR_KEY=$(jq -er .key /tmp/body)
  check_key "$old_key" 401
  check_key "$CONNECTOR_KEY" 200
fi
preview_path=/api/enquiries/preview/v1
preview_body='{"text":"M10 | 12 | Nos"}'
expect 403 POST "$preview_path" "$preview_body" "$VIEWER"
expect 200 POST "$preview_path" "$preview_body" "$ADMIN"
jq -e '.needsReview and .lines[0].quantity==12' /tmp/body
expect 409 POST "$preview_path" '{"text":"M10 | 1 | kg"}' "$ADMIN"
expect 400 POST "$preview_path" '{"text":"M10 | 12 | Nos\nM10 | 4 | Nos"}' "$ADMIN"
expect 401 POST /api/tally/stock '{"items":[{"name":"M10","unit":"Nos","quantity":600}]}'
sync_batch() {
  local status
  status=$(curl -sS -o /tmp/body -w '%{http_code}' -X POST "$BASE/api/tally/sync" -H 'Content-Type: application/json' -H "X-Connector-Key: $CONNECTOR_KEY" -d "$2")
  [[ "$status" == "$1" ]] || { echo "FAIL sync $status"; cat /tmp/body; exit 1; }
  echo "PASS sync $1"
}
fixture_time=$(date +%s)
fixture_clock=$(mktemp)
echo $((fixture_time-100)) > "$fixture_clock"
next_stamp() {
  local tick=$(( $(cat "$fixture_clock")+1 ))
  echo "$tick" > "$fixture_clock"
  date -u -d "@$tick" +%FT%TZ
}
batch=$(jq -nc --arg run "$(cat /proc/sys/kernel/random/uuid)" --arg at "$(next_stamp)" '{company:"Pilot",run:$run,batch:{company:"Pilot",captured:$at,products:[{key:"b1",name:"Test bolt",group:"Parts",unit:"Nos",quantity:600,rate:12,from:"2026-01-01"}],customers:[{key:"c1",name:"Test buyer",group:"Sundry Debtors",email:"other@example.com"}]}}')
expect 403 GET /api/tally/pilot/status "" "$VIEWER"
expect 204 POST /api/tally/pilot/request "" "$ADMIN"
expect 401 POST /api/tally/sync "$batch"
sync_batch 204 "$batch"
sync_batch 204 "$batch"
expect 200 GET /api/tally/pilot/status "" "$ADMIN"
jq -e '.enabled and (.pending|not) and (.stale|not) and (.history|length)==1' /tmp/body
for kind in Customer Product; do
  expect 200 GET "/api/tally/pilot/masters?kind=$kind&page=0" "" "$ADMIN"
  row=$(jq -r '.rows[0].id' /tmp/body)
  data=$(jq -c '.rows[0] | {stamp,sku:"TEST-SKU",price:12}' /tmp/body)
  if [[ "$kind" == Product ]]; then
    data=$(jq -c --argjson id "$PRODUCT" '.targetId=$id | .price=10' <<<"$data")
  fi
  expect 403 POST "/api/tally/pilot/$row/accept" "$data" "$VIEWER"
  expect 204 POST "/api/tally/pilot/$row/accept" "$data" "$ADMIN"
done
links=/api/tally/pilot/product-links
expect 403 GET "$links" "" "$VIEWER"
expect 200 GET "$links" "" "$ADMIN"
jq -e --argjson id "$PRODUCT" '.stock[0].productId==$id and .stock[0].current' /tmp/body
unlink=$(jq -c '{stamp,previousProductId:.targetId,unlink:true}' <<<"$data")
expect 403 POST "/api/tally/pilot/$row/accept" "$unlink" "$VIEWER"
expect 409 POST "/api/tally/pilot/$row/accept" "$(jq '.previousProductId=-1' <<<"$unlink")" "$ADMIN"
expect 204 POST "/api/tally/pilot/$row/accept" "$unlink" "$ADMIN"
expect 409 POST "/api/tally/pilot/$row/accept" "$unlink" "$ADMIN"
expect 200 GET "$links" "" "$ADMIN"
jq -e '.stock[0].productId==null and (.stock[0].current|not)' /tmp/body
expect 204 POST "/api/tally/pilot/$row/accept" "$data" "$ADMIN"
expect 200 GET "$links/$row/history" "" "$ADMIN"
jq -e '.[1].change.action=="Unlink" and .[0].change.action=="Link"' /tmp/body
expect 403 GET "$links/$row/history" "" "$VIEWER"
expect 201 POST /api/products '{"sku":"ALT","name":"Other bolt","unit":"Nos","price":10}' "$ADMIN"
alt=$(jq .id /tmp/body)
remap=$(jq -c --argjson alt "$alt" '.previousProductId=.targetId|.targetId=$alt' <<<"$data")
expect 204 POST "/api/tally/pilot/$row/accept" "$remap" "$ADMIN"
expect 409 POST "/api/tally/pilot/$row/accept" "$data" "$ADMIN"
expect 204 POST "/api/tally/pilot/$row/accept" "$(jq -c --argjson alt "$alt" '.previousProductId=$alt' <<<"$data")" "$ADMIN"
expect 200 GET "$links/$row/history" "" "$ADMIN"
jq -e --argjson id "$PRODUCT" --argjson alt "$alt" '.[0].change | .action=="Remap" and .previous==$alt and .TargetId==$id' /tmp/body
expect 200 GET /api/products "" "$ADMIN"
jq -e '[.[]|select(.sku=="M10" and .price==10)]|length==1' /tmp/body
expect 200 GET /api/customers "" "$ADMIN"
jq -e '[.[]|select(.name=="Test buyer")]|length==1' /tmp/body
resync() {
 jq -c --arg run "$(cat /proc/sys/kernel/random/uuid)" --arg at "$(next_stamp)" '.run=$run|.batch.captured=$at' <<<"$batch" | jq -c "$1"
}
sync_batch 409 "$(resync '.batch.customers=[]')"
sync_batch 409 "$(resync '.batch.products[0].quantity=null')"
expect 200 GET /api/tally/stock "" "$VIEWER"
jq -e 'length == 1 and .[0].quantity == 600' /tmp/body
sync_batch 204 "$(resync '.batch.products[0].quantity=590')"
expect 200 GET /api/tally/stock "" "$VIEWER"
jq -e --argjson product "$PRODUCT" 'length == 1 and .[0].quantity == 590 and .[0].productId==$product and .[0].sku=="M10" and .[0].mapping=="Linked"' /tmp/body
expect 200 GET "/api/tally/pilot/masters?kind=Product&page=0" "" "$ADMIN"
jq -e '.rows[0].review == false and .rows[0].targetId > 0' /tmp/body
draft=$(jq -nc --argjson id "$ID" '{enquiryId:$id,previousRevision:0,additionalTerms:"Special conditions",taxPercent:18,validUntil:"2099-01-01"}')
expect 403 GET "/api/quotations/readiness/$ID" "" "$VIEWER"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready' /tmp/body
sync_batch 204 "$(resync '.batch=null|.failure="Offline"')"
expect 200 GET /api/tally/pilot/status "" "$ADMIN"
jq -e '.availability=="Offline" and .stale and .last!=null' /tmp/body
expect 200 GET /api/tally/availability "" "$VIEWER"
jq -e '.status=="Offline" and .last!=null' /tmp/body
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready and .lastSyncUtc!=null and (.notices[0]|contains("saved stock"))' /tmp/body
expect 200 GET "/api/tally/pilot/masters?kind=Product&page=0" "" "$ADMIN"
offline_data=$(jq -c '.rows[0] | {stamp,targetId,price:10}' /tmp/body)
expect 204 POST "/api/tally/pilot/$row/accept" "$offline_data" "$ADMIN"
expect 409 POST "/api/tally/pilot/$row/accept" "$(jq -c '.stamp="2000-01-01T00:00:00Z"' <<<"$offline_data")" "$ADMIN"
expect 200 POST /api/quotations/draft "$draft" "$ADMIN"
jq -e '.sheet.details | .buyer.address=="Buyer Street" and .buyer.gstin=="TESTGST" and .buyer.phone=="12345" and .additionalTerms=="Special conditions"' /tmp/body
offline_quote=$(jq -er .id /tmp/body)
for qty in 99 0 -18 100; do
  sync_batch 204 "$(resync ".batch.products[0].quantity=$qty")"
  expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
  jq -e --argjson qty "$qty" '.ready and .warnings==(if $qty==100 then [] else [{sku:"M10",balance:$qty,unit:"Nos",requested:100}] end)' /tmp/body
done
sync_batch 204 "$(resync '.batch.products[0].quantity=590')"
expect 200 GET /api/tally/pilot/status "" "$ADMIN"
jq -e '.availability=="Online" and (.delayed|not)' /tmp/body
echo "PASS offline draft, shortage warnings, exact balance and automatic recovery"
expect 403 POST /api/quotations/draft "$draft" "$VIEWER"
sync_batch 204 "$(resync '.batch.products[0].quantity=-18')"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready and .warnings==[{sku:"M10",balance:-18,unit:"Nos",requested:100}]' /tmp/body
expect 200 POST /api/quotations/draft "$draft" "$ADMIN"
Q=$(jq .id /tmp/body)
test "$Q" = "$offline_quote"
jq -e '.sheet.total == 1180 and .revision == 1' /tmp/body
expect 200 POST /api/quotations/draft "$draft" "$ADMIN"
test "$Q" = "$(jq .id /tmp/body)"
expect 409 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
review='{"approve":true,"confirmRecipient":"buyer@example.com"}'
expect 403 POST "/api/quotations/$Q/review" "$review" "$VIEWER"
expect 409 POST "/api/quotations/$Q/review" '{"approve":true,"confirmRecipient":"wrong@example.com"}' "$ADMIN"
sync_batch 204 "$(resync '.batch.products[0].quantity=99')"
expect 409 POST "/api/quotations/$Q/review" "$review" "$ADMIN"
sync_batch 204 "$(resync '.batch.products[0].quantity=0')"
expect 409 POST "/api/quotations/$Q/review" "$review" "$ADMIN"
sync_batch 204 "$(resync '.batch.products[0].quantity=-18')"
expect 409 POST "/api/quotations/$Q/review" "$review" "$ADMIN"
jq -e '.error | contains("unconfirmed")' /tmp/body
ack=$(jq -c '.acknowledgeStockShortages=[{sku:"M10",balance:-18,unit:"Nos",requested:100}]' <<<"$review")
sync_batch 204 "$(resync '.batch.products[0].quantity=-20')"
expect 409 POST "/api/quotations/$Q/review" "$ack" "$ADMIN"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
ack=$(jq -c --argjson review "$review" '$review+{acknowledgeStockShortages:.warnings}' /tmp/body)
expect 200 POST "/api/quotations/$Q/review" "$ack" "$ADMIN"
sync_batch 204 "$(resync '.batch.products[0].quantity=590')"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready and .warnings==[]' /tmp/body
expect 200 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
for term in "Test Seller" "Buyer Street" "Shared terms" "Quotation rules" "Special conditions"; do grep -aq "$term" /tmp/body; done
cp /tmp/body /tmp/approved.pdf
expect 204 PUT /api/general '{"terms":"New terms","invoiceTerms":"Invoice rules"}' "$ADMIN"
expect 200 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
cmp /tmp/approved.pdf /tmp/body
grep -aq 'subject to replenishment' /tmp/body
echo "PASS negative stock acknowledgement, changed balance, recovery and stable PDF warning"
grep -aq '^%PDF-' /tmp/body
source tests/orders.sh
expect 200 GET "/api/quotations?enquiryId=$ID" "" "$VIEWER"
expect 200 PUT "/api/products/$PRODUCT" '{"sku":"M10","name":"Test bolt","unit":"Nos","price":11}' "$ADMIN"
expect 409 GET "/api/quotations/$Q/pdf" "" "$ADMIN"
expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
jq -e '.ready and (.notices|any(contains("price review")))' /tmp/body
expect 200 GET "/api/tally/pilot/masters?kind=Product&page=0" "" "$ADMIN"
data=$(jq -c '.rows[0] | {stamp,targetId,price:11}' /tmp/body)
expect 204 POST "/api/tally/pilot/$row/accept" "$data" "$ADMIN"
echo "PASS admin ERP price change warns and invalidates old PDF"
if [[ "${Tally__CloudTest:-}" == true ]]; then
  # Age fixtures only in the ephemeral CI SQL container.
  age_test() {
    docker exec "$SQL_CONTAINER" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P 'Ci-Only-Password-123!' -b -d erp -Q "SET QUOTED_IDENTIFIER ON; UPDATE TallyEntries SET Stamp=DATEADD(minute,$1,Stamp) WHERE CompanyId='00000000-0000-0000-0000-000000000001' AND Kind IN ($2)"
  }
  age_test -11 "'Run','MasterCursor'"
  expect 200 GET /api/dashboard "" "$ADMIN"
  jq -e '.tallyStatus=="No recent report"' /tmp/body
  expect 200 GET /api/tally/pilot/status "" "$ADMIN"
  jq -e '.delayed and .stale' /tmp/body
  expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
  jq -e '.ready and (.notices|any(contains("delayed")))' /tmp/body
  age_test 11 "'Run','MasterCursor'"
  age_test -44640 "'PriceCheck'"
  expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
  jq -e '.ready and (.notices|any(contains("price review")))' /tmp/body
  age_test 44640 "'PriceCheck'"
  sync_batch 204 "$(resync '.batch=null|.failure="Offline"')"
  source tests/mail.sh
  sync_batch 204 "$(resync '.batch.products[0].quantity=590')"
  expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
  jq -e '.ready and .notices==[] and .warnings==[]' /tmp/body
  echo 'PASS missed reports and expired price checks'
fi
expect 200 POST /api/quotations/draft "$(jq -c '.previousRevision=1' <<<"$draft")" "$ADMIN"
Q2=$(jq .id /tmp/body)
jq -e '.revision == 2 and .sheet.total == 1298 and .approved == null' /tmp/body
expect 200 POST "/api/quotations/$Q2/review" '{"approve":false}' "$ADMIN"
expect 409 POST "/api/quotations/$Q2/review" "$review" "$ADMIN"
expect 409 GET "/api/quotations/$Q2/pdf" "" "$ADMIN"

expect 403 GET /api/tally/pilot/finance "" "$VIEWER"
expect 204 POST /api/tally/pilot/finance/request "" "$ADMIN"
finance=$(jq -nc --arg run "$(cat /proc/sys/kernel/random/uuid)" --arg at "$(date -u +%FT%T.%3NZ)" '{
 run:$run,company:"Pilot",captured:$at,book:{company:"Pilot",from:"2025-04-01",to:"2026-03-31",
 ledgers:[{name:"Buyer",guid:"C",parent:"Sundry Debtors",openingBalance:0,closingBalance:-100,alterId:2},
 {name:"Supplier",guid:"S",parent:"Sundry Creditors",openingBalance:0,closingBalance:null},
 {name:"Sales",guid:"A",parent:"Sales Accounts",openingBalance:0,closingBalance:100}],
 vouchers:[{guid:"V",voucherType:"Sales",date:"2025-04-01",entries:[{ledgerName:"Buyer",amount:-100},{ledgerName:"Sales",amount:100}]},
 {guid:"T",voucherType:"Attendance",date:"2025-04-02",entries:[{ledgerName:"",amount:null}]}]}}')
send_finance() {
 local code
 code=$(curl -sS -o /tmp/body -w '%{http_code}' "$BASE/api/tally/finance" -H 'Content-Type: application/json' -H "X-Connector-Key: $CONNECTOR_KEY" -d "$2")
 [[ "$code" == "$1" ]] || { echo "FAIL finance $code"; exit 1; }
 echo "PASS finance $1"
}
expect 401 POST /api/tally/finance "$finance"
send_finance 204 "$finance"
expect 403 PUT /api/tally/pilot/finance/terms '{"guid":"V","extra":"Test"}' "$VIEWER"
expect 404 PUT /api/tally/pilot/finance/terms '{"guid":"unknown"}' "$ADMIN"
expect 200 PUT /api/tally/pilot/finance/terms '{"guid":"V","extra":"Local note"}' "$ADMIN"
expect 200 GET /api/tally/pilot/finance "" "$ADMIN"
jq -e '.savedTerms[0] | .extra=="Local note" and (.terms|contains("Invoice rules"))' /tmp/body
send_finance 204 "$finance"
expect 200 GET /api/tally/pilot/finance "" "$ADMIN"
jq -e '.report.accounts[1].ledger.closingBalance==null and .report.accounts[1].role=="Supplier" and .report.accounts[0].difference==0 and .report.transactions[1].status=="Attendance" and .totals[0].value==100 and (.history|length)==1 and .pending==false' /tmp/body
for change in '.book.vouchers[0].entries[0].amount=-1' '.book.vouchers=[]' '.book.ledgers[0].alterId=1' '.book.vouchers[0].date="2026-04-01"' '.book.ledgers[0].guid="S"'; do
 send_finance 409 "$(jq -c --arg run "$(cat /proc/sys/kernel/random/uuid)" --arg at "$(date -u +%FT%T.%3NZ)" '.run=$run|.captured=$at' <<<"$finance" | jq -c "$change")"
done
expect 200 GET /api/tally/pilot/finance "" "$ADMIN"
jq -e '.stale and .totals[0].value==100 and (.history|length)==6' /tmp/body

if [[ "${Tally__CloudTest:-}" == true ]]; then
  expect 204 POST /api/users '{"email":"second@example.com","password":"Other-Test-123!","role":"Admin"}' "$ADMIN"
  # Only the ephemeral CI SQL container can seed a second tenant.
  docker exec "$SQL_CONTAINER" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P 'Ci-Only-Password-123!' -b -d erp -Q "SET QUOTED_IDENTIFIER ON; UPDATE AspNetUsers SET CompanyId='22222222-2222-2222-2222-222222222222' WHERE Email='second@example.com'"
  OTHER=$(login second@example.com 'Other-Test-123!')
  expect 200 GET /api/auth/companies "" "$ADMIN"
  jq -e '(.companies|length)==2' /tmp/body
  expect 200 GET "$links" "" "$OTHER"
  jq -e '.products==[] and .stock==[]' /tmp/body
  expect 404 GET "$links/$row/history" "" "$OTHER"
  expect 200 GET /api/auth/companies "" "$OTHER"
  jq -e '(.companies|length)==1' /tmp/body
  sibling=33333333-3333-3333-3333-333333333333
  scoped() {
    test "$(curl -sS -o /tmp/scope -w '%{http_code}' -H "Authorization: Bearer $1" -H "X-Erp-Company: $2" "$BASE$3")" = "$4"
  }
  scoped "$ADMIN" "$sibling" /api/purchase-orders 200
  jq -e '.orders==[] and .inbox==[] and .quotes==[]' /tmp/scope
  expect 404 POST "/api/purchase-orders/$so/review" "$approve_so" "$OTHER"
  expect 404 POST /api/purchase-orders/validate "$po" "$OTHER"
  scoped "$ADMIN" "$sibling" /api/briefs 200
  jq -e ' .schedule.recipients==[] and .history==[] and .expires==null' /tmp/scope
  scoped "$ADMIN" "$sibling" /api/general 200
  jq -e '.terms==null' /tmp/scope
  scoped "$ADMIN" "$sibling" /api/customers 200
  jq -e 'length==0' /tmp/scope
  scoped "$ADMIN" "$sibling" "/api/quotations/$Q/pdf" 404
  scoped "$VIEWER" "$sibling" /api/customers 403
  scoped "$OTHER" "$sibling" /api/customers 403
  scoped "$OTHER" 00000000-0000-0000-0000-000000000001 /api/users 403
  scoped "$ADMIN" 22222222-2222-2222-2222-222222222222 /api/tally/pilot/finance 403
  echo 'PASS company switch and cross-client denials'
  expect 200 GET /api/mail-agent/inbox "" "$OTHER"
  jq -e '.settings==null and (.rows|length)==0' /tmp/body
  expect 404 POST "/api/mail-agent/$mail_row/review" "$decision" "$OTHER"
  expect 409 POST /api/mail-agent/configure "$mail_policy" "$OTHER"
  expect 409 POST "$preview_path" "$preview_body" "$OTHER"
  expect 404 GET "/api/quotations/readiness/$ID" "" "$OTHER"
  expect 404 GET "/api/quotations/$Q/pdf" "" "$OTHER"
  expect 404 POST "/api/tally/pilot/$row/accept" "$data" "$OTHER"
  for resource in customers products enquiries tally/stock quotations; do
    expect 200 GET "/api/$resource" "" "$OTHER"
    jq -e 'length==0' /tmp/body >/dev/null
  done
  expect 200 GET /api/tally/pilot/finance "" "$OTHER"
  jq -e '.company=="Second" and .report==null and (.history|length)==0' /tmp/body >/dev/null
  expect 200 POST "$key_path" "" "$OTHER"
  other_key=$(jq -er .key /tmp/body)
  check_key "$other_key" 200
  jq -e '.provider=="sample" and .company=="Second"' /tmp/connection
  CONNECTOR_KEY="$other_key" sync_batch 400 "$batch"
  CONNECTOR_KEY="$other_key" sync_batch 204 "$(jq -c '.company="Second"|.batch.company="Second"|.batch.products[0].quantity=777|.companyId="00000000-0000-0000-0000-000000000001"' <<<"$batch")"
  expect 200 GET /api/tally/stock "" "$OTHER"
  jq -e '.[0].quantity==777' /tmp/body
  second='.company="Second"|.batch.company="Second"'
  CONNECTOR_KEY="$other_key" sync_batch 409 "$(resync "$second"'|.batch.products[0].quantity=null|.batch.products[0].balanceMissing=true')"
  mixed="$second"'|.batch.products[0].quantity=null|.batch.products[0].balanceMissing=true|.batch.products+=[{key:"b2",name:"Other product",group:"Parts",unit:"Nos",quantity:0}]'
  CONNECTOR_KEY="$other_key" sync_batch 204 "$(resync "$mixed")"
  expect 200 GET /api/tally/stock "" "$OTHER"
  jq -e 'length==2 and .[0].balanceMissing and .[0].quantity==null and .[1].quantity==0' /tmp/body
  expect 200 GET "/api/tally/pilot/masters?kind=Product&page=0" "" "$OTHER"
  held=$(jq -r '.rows[0].id' /tmp/body)
  payload=$(jq -c '.rows[0] | {stamp,sku:"HOLD",price:12}' /tmp/body)
  expect 204 POST "/api/tally/pilot/$held/accept" "$payload" "$OTHER"
  CONNECTOR_KEY="$other_key" sync_batch 204 "$(resync "$mixed"'|.batch.products[0].quantity=43|.batch.products[0].balanceMissing=false')"
  expect 200 GET /api/tally/stock "" "$OTHER"
  jq -e 'length==2 and any(.[]; .quantity==43) and all(.[]; .quantity!=null)' /tmp/body
  echo 'PASS unknown stock mapping, zero and recovery'
  expect 200 GET /api/tally/stock "" "$ADMIN"
  jq -e '.[0].quantity==590' /tmp/body
  expect 200 GET /api/tally/pilot/status "" "$ADMIN"
  last_ok=$(jq -r .last /tmp/body)
  sync_batch 409 "$(resync '.proof={basis:"stale",result:"forged"} | .batch.products=[] | .batch.customers=[]')"
  expect 200 GET /api/tally/pilot/status "" "$ADMIN"
  jq -e --arg t "$last_ok" '.last==$t and .stale' /tmp/body
  echo 'PASS stale checkpoint rejected'
  expect 200 POST '/api/tally/pilot/key?revoke=true' "" "$ADMIN"
  check_key "$CONNECTOR_KEY" 401
  expect 200 GET "/api/quotations/readiness/$ID" "" "$ADMIN"
  jq -e '.ready and (.notices|length)>0' /tmp/body
  check_key "$other_key" 200
  echo 'PASS tenant isolation and independent revocation'
fi
