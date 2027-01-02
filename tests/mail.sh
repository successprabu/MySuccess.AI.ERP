# Sourced by smoke.sh against fictional records only.
mail_policy='{"mailbox":"sales@example.com","taxPercent":18,"validDays":7,"autoDraft":true}'
expect 403 POST /api/mail-agent/configure "$mail_policy" "$VIEWER"
expect 200 POST /api/mail-agent/configure "$mail_policy" "$ADMIN"
MAIL_KEY=$(jq -er .key /tmp/body)
incoming=$(jq -nc --arg at "$(date -u +%FT%TZ)" '{mailbox:"sales@example.com",messageId:"gmail-one",sender:"buyer@example.com",sentAt:$at,text:"Please quote M10 4 Nos",hasAttachments:false,extraction:{intent:"enquiry",needsReview:false,requiredBy:null,lines:[{sku:"M10",quantity:4,unit:"Nos",evidence:"M10 4 Nos"}]}}')
deliver() {
  local code
  code=$(curl -sS -o /tmp/mail-body -w '%{http_code}' "$BASE/api/automation/v1/gmail" -H 'Content-Type: application/json' -H "X-Mail-Key: $MAIL_KEY" -d "$2")
  [[ "$code" == "$1" ]] || { echo "FAIL mail $code wanted $1"; cat /tmp/mail-body; exit 1; }
}
MAIL_KEY="$CONNECTOR_KEY" deliver 401 "$incoming"
deliver 401 "$(jq -c '.mailbox="other@example.com"' <<<"$incoming")"
deliver 400 "$(jq -c '.sentAt="2020-01-01T00:00:00Z"' <<<"$incoming")"
deliver 200 "$incoming"
jq -e '.result=="Draft" and .duplicate==false' /tmp/mail-body
deliver 200 "$incoming"
jq -e '.duplicate==true' /tmp/mail-body
deliver 409 "$(jq -c '.text="changed"' <<<"$incoming")"
expect 403 GET /api/mail-agent/inbox "" "$VIEWER"
expect 200 GET /api/mail-agent/inbox "" "$ADMIN"
jq -e '(.rows|length)==1 and .rows[0].quoteId>0' /tmp/body
mail_id=$(jq .rows[0].enquiryId /tmp/body)
expect 200 GET "/api/quotations?enquiryId=$mail_id" "" "$ADMIN"
jq -e 'length==1 and .[0].approved==null and .[0].sheet.total==51.92 and .[0].sheet.details.terms=="New terms" and .[0].sheet.details.buyer.address=="Buyer Street"' /tmp/body
# Reload the mail draft through SQL before approval. Whole numbers become decimal(18,3).
approve_mail_quote() {
  local quote="$1"
  expect 409 POST "/api/quotations/$quote/review" '{"approve":true,"confirmRecipient":"other@example.com"}' "$ADMIN"
  jq -e '.error | contains("confirmed email")' /tmp/body
  expect 200 POST "/api/quotations/$quote/review" '{"approve":true,"confirmRecipient":"buyer@example.com"}' "$ADMIN"
  jq -e '.approved==true and .sheet.total==51.92' /tmp/body
  expect 200 GET "/api/quotations/$quote/pdf" "" "$ADMIN"
  grep -aq '^%PDF-' /tmp/body
  grep -aq 'subject to confirmation' /tmp/body
}
approve_mail_quote "$(jq -er '.[0].id' /tmp/body)"
for edit in '.sender="unknown@example.com"' '.hasAttachments=true' '.extraction.needsReview=true' '.extraction.lines[0].quantity=8'; do
  deliver 200 "$(jq -c --arg mid "$(cat /proc/sys/kernel/random/uuid)" ".messageId=\$mid|$edit" <<<"$incoming")"
  jq -e '.result=="Review"' /tmp/mail-body
done
mail_row=$(jq .id /tmp/mail-body)
decision='{"dismiss":false,"lines":[{"sku":"M10","quantity":4,"unit":"Nos","evidence":"reviewed"}]}'
expect 200 POST "/api/mail-agent/$mail_row/review" "$decision" "$ADMIN"
approve_mail_quote "$(jq -er '.quoteId' /tmp/body)"
expect 409 POST "/api/mail-agent/$mail_row/review" "$decision" "$ADMIN"
# Verified alternate addresses are company-local and never authorize automatic drafts.
alternate=$(jq -c '.messageId="alt-one"|.sender="purchasing@example.com"' <<<"$incoming")
deliver 200 "$alternate"
alt_row=$(jq -er .id /tmp/mail-body)
alt_path="/api/mail-agent/$alt_row"
pick=$(jq -c --argjson id "$CUSTOMER" '.customerId=$id' <<<"$decision")
expect 409 POST "$alt_path/review" "$pick" "$ADMIN"
verify=$(jq -c '.verifyAlternate=true' <<<"$pick")
expect 403 POST "$alt_path/review" "$verify" "$VIEWER"
expect 409 POST "$alt_path/review" "$(jq -c '.customerId=-1' <<<"$verify")" "$ADMIN"
expect 200 POST "$alt_path/review" "$verify" "$ADMIN"
jq -e '.result=="Draft"' /tmp/body
deliver 200 "$(jq -c '.messageId="alt-two"' <<<"$alternate")"
jq -e '.result=="Review"' /tmp/mail-body
alt_two=$(jq -er .id /tmp/mail-body)
expect 200 GET /api/mail-agent/inbox "" "$ADMIN"
jq -e --argjson customer "$CUSTOMER" '.rows[0].alternateId==$customer' /tmp/body
expect 200 POST "/api/mail-agent/$alt_two/review" "$pick" "$ADMIN"
expect 403 POST "$alt_path/unlink/$CUSTOMER" "" "$VIEWER"
expect 204 POST "$alt_path/unlink/$CUSTOMER" "" "$ADMIN"
deliver 200 "$(jq -c '.messageId="alt-three"' <<<"$alternate")"
expect 409 POST "/api/mail-agent/$(jq -er .id /tmp/mail-body)/review" "$pick" "$ADMIN"
purchase_mail=$(jq -c '.messageId="purchase-1" | .text="PO-123" | .extraction={intent:"purchase_order",needsReview:true,lines:[],purchase:{number:"PO-123",items:[]}}' <<<"$incoming")
deliver 200 "$purchase_mail"
jq -e '.result=="Purchase" and .duplicate==false' /tmp/mail-body
deliver 200 "$purchase_mail"
jq -e '.duplicate==true' /tmp/mail-body
expect 200 GET /api/purchase-orders "" "$ADMIN"
jq -e '.inbox[0].message.extraction.purchase.number=="PO-123"' /tmp/body
expect 204 POST /api/mail-agent/revoke "" "$ADMIN"
deliver 401 "$incoming"
echo "PASS mail draft, replay, evidence, sender, attachment, review and revocation"
