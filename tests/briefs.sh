# Sourced from smoke.sh. Simulated provider only, no external messages.
expect 403 GET /api/briefs "" "$VIEWER"
expect 403 POST /api/briefs/key "" "$VIEWER"
expect 401 POST /api/automation/v1/briefs/claim
expect 200 GET /api/briefs "" "$ADMIN"
jq -e '.schedule | .enabled==false and .evening=="20:00" and .morning=="08:00" and .midday==""' /tmp/body
brief=$(jq -c --arg at "$(TZ=Asia/Kolkata date +%H:%M)" '{version,schedule} |
  .schedule.enabled=true | .schedule.morning="" | .schedule.evening=$at |
  .schedule.recipients=[{id:"aaaa1111-1111-1111-1111-111111111111",name:"Pilot",role:"Sales",channel:"Both",
    email:"pilot@example.com",phone:"+12025550101",enabled:true,critical:false,frequency:"Daily",morning:"",midday:"",evening:""}]' /tmp/body)
expect 400 PUT /api/briefs "$(jq -c '.schedule.evening="25:60"' <<<"$brief")" "$ADMIN"
expect 200 POST /api/briefs/preview "$brief" "$ADMIN"
jq -e '.Sales | contains("Enquiries") and (contains("finance")|not)' /tmp/body
expect 204 PUT /api/briefs "$brief" "$ADMIN"
expect 409 PUT /api/briefs "$brief" "$ADMIN"
expect 200 POST /api/briefs/key "" "$ADMIN"
brief_key=$(jq -er .key /tmp/body)
brief_call(){
  curl -fsS -o /tmp/brief -H "X-Brief-Key: $brief_key" -H 'Content-Type: application/json' -X POST "$BASE/api/automation/v1/briefs/$1" -d "${2:-}"
}
brief_call claim
jq -e '.work|length==2' /tmp/brief
ack=$(jq -c '.work[0]|{ticket,providerId:"fake-accepted"}' /tmp/brief)
brief_call ack "$ack"
brief_call ack "$ack"
brief_call claim
jq -e '.work==[]' /tmp/brief
expect 200 GET /api/briefs "" "$ADMIN"
jq -e '[.history[]|select(.providerId=="fake-accepted")]|length==1' /tmp/body
echo "PASS notification scheduling, role scope, claims, duplicate prevention and acceptance"
