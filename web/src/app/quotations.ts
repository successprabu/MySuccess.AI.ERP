import { Component, computed, input, OnInit, signal } from '@angular/core';
import { api, day, inr, ist } from './api';
import type { Enquiry } from './enquiries';

interface Revision {
  id: number; enquiryId: number; revision: number; approved: boolean | null;
  createdUtc: string; reviewedUtc: string | null;
  sheet: {
    customer: string; recipient: string | null; validUntil: string; taxPercent: number;
    items: {sku: string; name: string; unit: string; rate: number; quantity: number; amount: number}[];
    subtotal: number; tax: number; total: number;
  };
}

@Component({
  selector: 'erp-quotations',
  styles: [`
    .total {text-align:right; font-variant-numeric:tabular-nums}
    .total strong {display:block;font-size:1.4rem;color:#00645e}
    .tag {border-radius:1rem;padding:4px 12px;background:#e2f4f2;color:#045d56;font-size:14px}
    .check {display:flex;gap:8px;align-items:center}
    .check input {flex:none}
    summary {cursor:pointer;padding:8px}
    button, label {overflow-wrap:anywhere}
  `],
  template: `
    <h1>Quotations</h1>
    <p>Review the price and recipient before approval. No email is sent. Stock is checked at draft and approval. No stock is reserved or delivery date promised.</p>
    <section class="panel">
      <div class="row">
        <label>Enquiry
          <select #picker [disabled]="busy()" (change)="select(+picker.value)">
            <option value="">Choose an enquiry</option>
            @for(e of enquiries(); track e.id){
              <option [value]="e.id">#{{e.id}} · {{e.customer}} · {{e.status}}</option>
            }
          </select>
        </label>
        <button class="secondary" [disabled]="busy()" (click)="refresh()">Refresh</button>
      </div>
      @if(selected(); as e){
        @for(l of e.lines; track $index){<div>{{l.sku}} · {{l.quantity}} {{l.unit}}</div>}
        @if(canWrite() && (e.status === 'Open' || e.status === 'Quoted')){
          @if(check(); as result){
            <p role="status" [class.warn]="!result.ready">{{result.ready ? 'Stock and approved prices checked' : result.reason + ' Select Refresh to recheck.'}}</p>
          }
          <form class="row" (submit)="$event.preventDefault(); draft(valid.value, rate.valueAsNumber)">
            <label>Valid through (IST)<input type="date" #valid required [value]="latest()?.sheet?.validUntil || ''"></label>
            <label>Tax (%)<input type="number" #rate min="0" max="100" step="0.01" required [value]="latest()?.sheet?.taxPercent ?? ''"></label>
            <button [disabled]="busy() || !loaded() || !check()?.ready">{{latest() ? 'Create new revision' : 'Create draft'}}</button>
          </form>
          <small>Uses current product prices. A new revision replaces any earlier approval.</small>
        } @else if(canWrite()){<p>Open this enquiry in Enquiries to create a draft.</p>}
      }
    </section>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(busy()){<p role="status">Working…</p>}
    @for(q of history(); track q.id; let first = $first, idx = $index){
      <section class="panel">
        <div class="row">
          <h2>Q-{{q.enquiryId}}-R{{q.revision}} · {{q.sheet.customer}}</h2>
          <span class="tag">{{!first ? 'Superseded' : q.approved === null ? 'Pending review' : q.approved ? 'Approved' : 'Rejected'}}</span>
        </div>
        <div>{{q.sheet.recipient || 'Missing email · update Customers and revise'}} · Valid through {{day(q.sheet.validUntil)}}</div>
        <small>Created {{ist(q.createdUtc)}} IST @if(q.reviewedUtc){ · Reviewed {{ist(q.reviewedUtc)}} IST}</small>
        <table>
          <thead><tr><th>Product</th><th>Quantity</th><th>Rate</th><th class="total">Amount</th></tr></thead>
          <tbody>
            @for(l of q.sheet.items; track $index){
              <tr><td>{{l.sku}} · {{l.name}}</td><td>{{l.quantity}} {{l.unit}}</td><td>{{money(l.rate)}}</td><td class="total">{{money(l.amount)}}</td></tr>
            }
          </tbody>
        </table>
        <p class="total">Subtotal {{money(q.sheet.subtotal)}} · Tax ({{q.sheet.taxPercent}}%) {{money(q.sheet.tax)}}
          <strong>{{money(q.sheet.total)}}</strong>
          @if(history()[idx + 1]; as previous){
            <small>Change from R{{previous.revision}} · {{money(q.sheet.total - previous.sheet.total)}}</small>
          }
        </p>
        @if(first && q.approved === null && canWrite() && selected()?.status === 'Open'){
          <label class="check"><input #confirmed type="checkbox" [disabled]="!q.sheet.recipient" (change)="verified.set(confirmed.checked)">
            I verified the recipient, rates, tax and validity for this revision.</label>
          <div class="row">
            <button [disabled]="busy() || !check()?.ready || !verified() || !q.sheet.recipient" (click)="review(q,true)">Approve quotation</button>
            <button [disabled]="busy()" class="secondary" (click)="review(q,false)">Reject</button>
          </div>
        }
        @if(first && q.approved && selected()?.status === 'Quoted'){
          <button [disabled]="busy()" (click)="download(q)">Download approved PDF</button>
        }
      </section>
    }
  `
})
export class Quotations implements OnInit {
  roles = input.required<string[]>();
  canWrite = computed(() => this.roles().some(r => r === 'Admin' || r === 'Sales'));
  enquiries = signal<Enquiry[]>([]);
  id = signal(0);
  selected = computed(() => this.enquiries().find(e => e.id === this.id()));
  history = signal<Revision[]>([]);
  latest = computed<Revision | undefined>(() => this.history()[0]);
  busy = signal(false);
  error = signal('');
  verified = signal(false);
  loaded = signal(false);
  check = signal<{ready:boolean;reason:string|null}|null>(null);
  money = inr.format;
  day = day;
  ist = ist;

  ngOnInit() { this.refresh(); }
  select(id: number) { this.id.set(id); this.refresh(); }
  refresh() { return this.run(() => this.load()); }
  private async load() {
    this.verified.set(false);
    this.loaded.set(false);
    this.check.set(null);
    this.history.set([]);
    this.enquiries.set(await api<Enquiry[]>('/api/enquiries'));
    if (this.id()) this.history.set(await api<Revision[]>('/api/quotations?enquiryId=' + this.id()));
    if (this.id() && this.canWrite()) this.check.set(await api<{ready:boolean;reason:string|null}>('/api/quotations/readiness/'+this.id()));
    this.loaded.set(true);
  }
  draft(validUntil: string, taxPercent: number) {
    return this.run(async () => {
      await api('/api/quotations/draft', 'POST', {
        enquiryId: this.id(), previousRevision: this.latest()?.revision ?? 0, validUntil, taxPercent
      });
      await this.load();
    });
  }
  review(q: Revision, approve: boolean) {
    return this.run(async () => {
      await api('/api/quotations/' + q.id + '/review', 'POST', {approve, confirmRecipient: approve ? q.sheet.recipient : null});
      await this.load();
    });
  }
  download(q: Revision) {
    return this.run(async () => {
      const blob = await api<Blob>('/api/quotations/' + q.id + '/pdf');
      const a = document.createElement('a');
      a.href = URL.createObjectURL(blob);
      a.download = 'Q-' + q.enquiryId + '-R' + q.revision + '.pdf';
      a.click();
      setTimeout(() => URL.revokeObjectURL(a.href), 30000);
    });
  }
  private async run(action: () => Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    try { await action(); }
    catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
