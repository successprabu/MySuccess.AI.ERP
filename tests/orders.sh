# Sourced from smoke.sh after quote approval. All data is fictional.
path_po=/api/purchase-orders
expect 403 GET "$path_po" "" "$VIEWER"
expect 200 GET "$path_po" "" "$ADMIN"
po=$(jq -ce --argjson id "$Q" '. as $data | .quotes[]|select(.id==$id) |
  {quoteId:.id,reference,number:"TEST-PO-1",buyer:.sheet.customer,orderDate:$data.today,delivery:.requiredBy,
   tax:.sheet.taxPercent,address:.sheet.details.buyer.address,terms,extraTerms:"Deliver in batches",
   items:[.sheet.items[0]|{sku,unit,quantity:60,rate}]}' /tmp/body)
expect 409 POST "$path_po/extract" '{}' "$ADMIN"
expect 200 POST "$path_po/validate" "$(jq -c '.buyer="Unknown" | .items[0].unit="kg" | .items[0].rate=12 | .tax=12' <<<"$po")" "$ADMIN"
jq -e '(.check.errors|length)==2 and (.check.differences|length)==2' /tmp/body
expect 200 POST "$path_po/validate" "$po" "$ADMIN"
jq -e '.check.total==708 and .check.errors==[] and .check.differences==[] and (.check.notes|length)==1' /tmp/body
accept=$(jq -c --argjson po "$po" '{po:$po,verification,confirmed:true}' /tmp/body)
expect 409 POST "$path_po" "$(jq -c '.po.items[0].quantity=63' <<<"$accept")" "$ADMIN"
expect 200 POST "$path_po" "$accept" "$ADMIN"
so=$(jq -er .id /tmp/body)
expect 409 POST "$path_po" "$accept" "$ADMIN"
expect 200 POST "$path_po/validate" "$(jq -c '.number="TEST-PO-2"' <<<"$po")" "$ADMIN"
jq -e '.check.errors[0]|contains("remaining")' /tmp/body
approve_so='{"approve":true,"confirmed":true}'
expect 403 POST "$path_po/$so/review" "$approve_so" "$VIEWER"
expect 200 POST "$path_po/$so/review" "$approve_so" "$ADMIN"
jq -e '.status=="Approved" and .order.salesTerms=="New terms\n\nDeliver in batches"' /tmp/body
expect 409 POST "$path_po/$so/review" "$approve_so" "$ADMIN"
po2=$(jq -c '.number="TEST-PO-2" | .items[0].quantity=40 | .items[0].rate=9' <<<"$po")
expect 200 POST "$path_po/validate" "$po2" "$ADMIN"
accept2=$(jq -c --argjson po "$po2" '{po:$po,verification,confirmed:true}' /tmp/body)
expect 409 POST "$path_po" "$accept2" "$ADMIN"
expect 200 POST "$path_po" "$(jq -c '.reason="Reviewed discount"' <<<"$accept2")" "$ADMIN"
reject_so=$(jq -er .id /tmp/body)
expect 200 POST "$path_po/$reject_so/review" '{"approve":false,"confirmed":true,"note":"Correct discount"}' "$ADMIN"
expect 200 GET "$path_po" "" "$ADMIN"
jq -e --argjson id "$Q" '.quotes[]|select(.id==$id)|.remaining==[40]' /tmp/body
echo 'PASS order validation, partial balance, duplicate, approval and release'
