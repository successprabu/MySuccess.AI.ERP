import { Component, OnInit, OnDestroy, signal } from '@angular/core';
import { api, day, ist, inr } from './api';

interface Status {
  availability:string; delayed:boolean; finance:boolean; financeLast:string|null; financeDelayed:boolean; delayMinutes:number;
  enabled: boolean; cloud: boolean; company: string | null; last: string | null;
  stale: boolean; pending: boolean; freshMinutes: number;
  history: {id:number; stamp:string; result:string}[];
}
interface Entry {
  id: number; stamp:string; targetId:number|null; review:boolean;
  row: {name:string; key:string; group:string; unit:string; quantity:number|null; balanceMissing?:boolean; email:string;
    phone:string; gstin:string; address:string; rate:number|null; from:string|null;
    locations:{name:string; quantity:number}[]|null};
}
interface Master {id:number; name:string; sku?:string; unit?:string; price?:number; email?:string}
const root = '/api/tally/pilot';

@Component({
  selector: 'erp-tally-pilot',
  styles: [`
    .summary {border-left:5px solid #00726c}
    .stale {border-color:#b45c14}
    .meta {display:flex;justify-content:space-between;align-items:center;flex-wrap:wrap;gap:10px}
    .meta p {margin:2px 0}
    .review {background:#eff7fa;padding:18px;border-radius:10px;margin:12px 0}
    article {border-top:1px solid #dae4ee;padding:14px 0;overflow-wrap:anywhere}
    small {display:block}
    summary {cursor:pointer;font-weight:600}
    .good {color:#00726c;font-weight:600}
  `],
  template: `
    <h1>Tally sync</h1>
    <p>Read-only connection · Approving a mapping updates the ERP only.</p>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(message()){<p role="status">{{message()}}</p>}
    @if(status(); as s){
      @if(s.cloud){
        <section class="panel">
          <h2>Azure SQL test · {{s.company}}</h2>
          <p>Sample data only · April 2025 to March 2026. Use the Windows service or the console, never both.</p>
          @if(secret()){
            <label>Connector key · Copy now and keep private<input readonly autocomplete="off" [value]="secret()" (click)="$any($event.target).select()"></label>
            <button class="secondary" (click)="secret.set('')">Hide key</button>
          } @else {
            <button [disabled]="busy()" (click)="key(false)">{{s.enabled ? 'Replace test key' : 'Create test key'}}</button>
          }
          @if(s.enabled){ <button class="secondary" [disabled]="busy()" (click)="key(true)">Revoke test key</button> }
          <small>Keys expire after 30 days. Replacing or revoking a key disconnects the previous connector.</small>
        </section>
      }
      <section class="panel summary" [class.stale]="s.stale">
        <div class="meta">
          <div>
            <h2>{{s.company || 'Connector disabled'}}</h2>
            <p role="status" [class.good]="s.availability==='Online'" [class.warn]="s.stale"><strong>Tally · {{s.availability}}</strong></p>
            @if(s.history[0]; as report){<small>Last report · {{ist(report.stamp)}} IST</small>}
            @if(s.finance){<small>Last successful finance sync · {{s.financeLast ? ist(s.financeLast)+' IST' : 'Waiting'}}</small>}
            @if(s.delayed || s.financeDelayed){
              <p role="alert" class="warn">No successful {{s.delayed && s.financeDelayed ? 'stock or finance' : s.delayed ? 'stock' : 'finance'}} sync in {{s.delayMinutes}} minutes. Check the service, network and open company.</p>
            }
            @if(s.stale || s.pending){<p role="status" class="warn">You can apply saved records and approve quotes. Check rates and availability before delivery.</p>}
            @if(s.availability==='Offline'){<p role="alert">Open the correct company in TallyPrime. The service retries automatically.</p>}
            @if(s.availability==='Sync error'){<p role="alert">Review the latest sync error below. Previous data is retained.</p>}
            <small>Last successful stock and customer sync · {{s.last ? ist(s.last) + ' IST' : 'No snapshot'}} · Delay warning after {{s.delayMinutes}} min</small>
          </div>
          <div class="row">
            <button class="secondary" (click)="refresh()" [disabled]="busy()">Refresh</button>
            <button (click)="request()" [disabled]="busy() || !s.enabled || s.pending">{{s.pending ? 'Waiting for connector' : 'Sync now'}}</button>
          </div>
        </div>
      </section>
      <details class="panel" [open]="s.stale">
        <summary>Sync history · latest 20 attempts</summary>
        @for(h of s.history; track h.id){
          <p><small>{{ist(h.stamp)}} IST</small>{{h.result}}</p>
        } @empty {<p>Start the connector on the Tally PC, then request a sync.</p>}
        <small>Full checks compare all records. Delta shows only records received since the last accepted sync. Zero changes is normal. A failed import keeps the previous data.</small>
      </details>
      <section class="panel">
        <div class="row">
          <label>Review queue<select #dataset (change)="change(dataset.value)" [disabled]="busy()">
            <option value="Product">Products and stock</option><option value="Customer">Customers</option>
          </select></label>
          <label>Name<input #search type="search" (keyup.enter)="filter(search.value)"></label>
          <button class="secondary" (click)="filter(search.value)" [disabled]="busy()">Search</button>
        </div>
        @if(kind()==='Product'){
          <p>Choose Review to link an ERP product with the same unit, or create one. Applying updates the ERP name and approved price. Stock stays in Tally.</p>
        }
        <p>{{total()}} records · Unknown quantities appear first</p>
        @for(e of rows(); track e.id){
          <article>
            <div class="meta">
              <div><strong>{{e.row.name}}</strong> · {{e.row.group}}
                <small>Tally ID {{e.row.key}} @if(e.targetId){ · ERP #{{e.targetId}}}</small>
              </div>
              @if(e.row.balanceMissing){<strong>Quantity unknown</strong>} @if(e.review || kind()==='Product'){
                <button class="secondary" [disabled]="busy()" (click)="chosen.set(0); reviewing.set(reviewing() === e.id ? 0 : e.id)">{{reviewing() === e.id ? 'Cancel' : e.review ? 'Review' : 'Reconfirm price'}}</button>
              } @else {<span class="good">Mapped</span>}
            </div>
            @if(kind() === 'Product'){
              <p>@if(e.row.balanceMissing){Stock unknown. You can still link this product.} @else { {{e.row.quantity}} {{e.row.unit}} on hand } · {{e.row.rate ? money(e.row.rate) : 'Price missing'}}
                @if(e.row.from){ from {{day(e.row.from)}}}</p>
              @for(loc of e.row.locations || []; track loc.name){<small>{{loc.name}} · {{loc.quantity}} {{e.row.unit}}</small>}
              @empty {<small>Godown breakdown unavailable. No allocation confirmed.</small>}
            } @else {
              <p>{{e.row.email || 'No email'}} · {{e.row.phone || 'No phone'}} · {{e.row.gstin || 'No GSTIN'}}</p>
              <small>{{e.row.address}}</small>
            }
            @if(reviewing() === e.id){
              <form class="review" #form (submit)="$event.preventDefault(); accept(e,form)">
                @if(kind()==='Product' && !e.targetId){<small>Required unit: {{e.row.unit}}. Products with another unit are disabled.</small>}
                <label>ERP record<select name="target" #target (change)="chosen.set(+target.value)" [disabled]="!!e.targetId" required>
                  @if(!e.targetId){<option value="">Choose a match</option><option value="0">Create a new record</option>}
                  @for(m of masters(); track m.id){
                    <option [disabled]="kind()==='Product' && m.unit!==e.row.unit" [value]="m.id" [selected]="m.id === e.targetId">#{{m.id}} · {{m.name}} {{m.sku || m.email}} {{m.unit || ''}} {{m.price != null ? money(m.price) : ''}}</option>
                  }
                </select></label>
                @if(kind() === 'Product'){
                  @if(!e.targetId && chosen() === 0){<label>New SKU<input name="sku" maxlength="64" required></label>}
                  <label>Approved price (INR) · Confirm before quoting<input name="price" type="number" min="0.01" max="1000000000" step="0.01" [value]="e.row.rate ?? ''" required></label>
                }
                <label><input type="checkbox" required>I verified this match and approve creating or updating the ERP master with the displayed Tally data.</label>
                <button [disabled]="busy()">Apply to ERP</button>
              </form>
            }
          </article>
        } @empty {<p>No records for this selection.</p>}
        <div class="row">
          <button class="secondary" [disabled]="busy() || page() === 0" (click)="refresh(page()-1)">Previous</button>
          <button class="secondary" [disabled]="busy() || (page()+1)*25 >= total()" (click)="refresh(page()+1)">Next</button>
        </div>
      </section>
    }
  `
})
export class TallyPilot implements OnInit, OnDestroy {
  status = signal<Status|null>(null);
  rows = signal<Entry[]>([]);
  masters = signal<Master[]>([]);
  kind = signal('Product');
  query = '';
  page = signal(0);
  total = signal(0);
  reviewing = signal(0);
  chosen = signal(0);
  error = signal('');
  message = signal('');
  busy = signal(false);
  ist = ist;
  day = day;
  money = inr.format;
  secret=signal('');
  expiry?: number;
  key(revoke:boolean) {
    if (this.status()?.enabled && !window.confirm('Disconnect the current Tally connector?')) return;
    this.refresh(0,async ()=>{
      const data=await api<{key:string|null}>(root+'/key?revoke='+revoke,'POST');
      this.secret.set(data.key || '');
      window.clearTimeout(this.expiry);
      this.expiry=window.setTimeout(()=>this.secret.set(''),120000);
      this.message.set(revoke ? 'Key revoked.' : 'Key visible for two minutes. Copy it to the connector now.');
    });
  }
  timer?: number;
  ngOnInit() {
    this.refresh();
    this.timer = window.setInterval(() => {
      if (!this.busy() && !this.reviewing() && !document.hidden) this.refresh();
    }, 20000);
  }
  ngOnDestroy() { window.clearTimeout(this.expiry); window.clearInterval(this.timer); }
  change(value:string) { this.kind.set(value); this.refresh(0); }
  filter(value:string) { if (!this.busy()) {this.query = value; this.refresh(0);} }
  request() { this.refresh(this.page(), async () => {
    await api(root + '/request', 'POST');
    this.message.set('Sync requested. Keep the connector running on the Tally PC.');
  }); }
  accept(e:Entry, form:HTMLFormElement) {
    const status=this.status();
    if((status?.stale || status?.pending) && !confirm('Apply these saved details to ERP? Tally updates may be delayed.'))return;
    const values = new FormData(form);
    const targetId = e.targetId ?? (Number(values.get('target')) || null);
    this.refresh(0, async () => {
      await api(root + '/' + e.id + '/accept','POST',{
        targetId, stamp:e.stamp, sku:values.get('sku'), price:values.has('price') ? Number(values.get('price')) : null
      });
      this.message.set('ERP master updated. Tally was unchanged.');
    });
  }
  async refresh(page = this.page(), action?:()=>Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      if (action) await action();
      this.reviewing.set(0);
      this.rows.set([]);
      this.status.set(await api<Status>(root+'/status'));
      const result = await api<{total:number;rows:Entry[]}>(root+'/masters?kind='+this.kind()+'&page='+page+'&q='+encodeURIComponent(this.query));
      this.masters.set(await api<Master[]>(this.kind() === 'Product' ? '/api/products' : '/api/customers'));
      this.rows.set(result.rows);
      this.total.set(result.total);
      this.page.set(page);
    } catch(e) { this.status.set(null); this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
