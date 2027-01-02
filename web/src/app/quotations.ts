import {Contact,ContactCard} from './general';
import { Component, computed, input, output, OnInit, signal } from '@angular/core';
import { api, day, inr, ist } from './api';
import type { Enquiry } from './enquiries';

interface StockWarning {sku:string; balance:number; unit:string; requested:number}
interface Readiness {notices?:string[]; lastSyncUtc?:string|null; ready:boolean; reason:string|null; warnings?:StockWarning[]}

interface Revision {
  id: number; enquiryId: number; revision: number; approved: boolean | null;
  createdUtc: string; reviewedUtc: string | null;
  sheet: {
    details?:{seller:Contact;buyer:Contact;terms:string;additionalTerms:string};
    customer: string; recipient: string | null; validUntil: string; taxPercent: number;
    items: {sku: string; name: string; unit: string; rate: number; quantity: number; amount: number}[];
    subtotal: number; tax: number; total: number;
  };
}

@Component({ imports:[ContactCard],
  selector: 'erp-quotations',
  styles: [`
    .panel {overflow-x:auto}
    .total {text-align:right; font-variant-numeric:tabular-nums}
    .total strong {display:block;font-size:1.4rem;color:#00645e}
    .tag {border-radius:1rem;padding:4px 12px;background:#e2f4f2;color:#045d56;font-size:14px}
    .notice {border-left:4px solid #d6931c;background:#fff5df;color:#784509;padding:12px;margin:12px 0;overflow-wrap:anywhere}
    .check {display:flex;gap:8px;align-items:center}
    .check input {flex:none}
    summary {cursor:pointer;padding:8px}
    button, label {overflow-wrap:anywhere}
  `],
  template: `
    @if(initialId()){<h2>3. Review, approve and share</h2>} @else {<h1>Quotations</h1>}
    <p>Verify prices and the recipient, then approve to unlock PDF and email options. Approval does not send email or reserve stock.</p>
    <section class="panel">
      <div class="row">
        @if(!initialId()){<label>Enquiry
          <select #picker [disabled]="busy()" (change)="select(+picker.value)">
            <option value="">Choose an enquiry</option>
            @for(e of enquiries(); track e.id){
              <option [value]="e.id">#{{e.id}} · {{e.customer}} · {{e.status}}</option>
            }
          </select>
        </label>} @else {<strong>Enquiry #{{id()}}</strong>}
        <button class="secondary" [disabled]="busy()" (click)="refresh()">Refresh</button>
      </div>
      @if(loaded() && selected(); as e){
        <erp-contact [party]="e.buyer"/>
        @for(l of e.lines; track $index){<div>{{l.sku}} · {{l.quantity}} {{l.unit}}</div>}
        @if(canWrite() && (e.status === 'Open' || e.status === 'Quoted')){
          @if(check(); as result){
            @if(result.notices?.length){
              <div class="notice" role="status">
                <strong>{{result.ready?'You can continue with saved ERP data':'Check saved data'}}</strong>
                @if(result.lastSyncUtc){<div>Last successful stock sync {{ist(result.lastSyncUtc)}} IST</div>}
                @for(n of result.notices;track $index){<div>{{n}}</div>}
                Verify prices and confirm availability before delivery.
              </div>
            }
            @if(result.warnings?.length){
              <div class="notice" role="status">
                <strong>Stock shortage · Confirm availability before delivery</strong>
                @for(w of result.warnings;track w.sku){
                  <div>{{w.sku}} · Tally balance {{w.balance}} {{w.unit}} · Requested {{w.requested}} {{w.unit}}</div>
                }
                You can quote now. Update stock in Tally and sync before dispatch.
              </div>
            }
            <p role="status" [class.warn]="!result.ready">{{!result.ready ? result.reason : result.notices?.length || result.warnings?.length ? '' : 'Stock and approved prices checked'}}</p>
          }
          <details [open]="!latest() || latest()?.approved===false"><summary>{{latest()?'Change terms, price, tax or validity':'Prepare draft'}}</summary>
          <form class="row" (submit)="$event.preventDefault(); draft(valid.value, rate.valueAsNumber, extra.value)">
            <div style="flex-basis:100%">
              @if(defaults()){<strong>Company terms</strong><p style="white-space:pre-wrap;overflow-wrap:anywhere">{{defaults()}}</p>}
              <label>Additional terms for this quotation only
                <textarea #extra rows="3" maxlength="2000" [value]="latest()?.sheet?.details?.additionalTerms || ''" placeholder="For example, delivery within 10 days of order confirmation"></textarea>
              </label>
              <small>Use printable English for the PDF. Review all terms on the saved revision before approval.</small>
            </div>
            <label>Valid through (IST)<input type="date" #valid required [value]="latest()?.sheet?.validUntil || ''"></label>
            <label>Tax (%)<input type="number" #rate min="0" max="100" step="0.01" required [value]="latest()?.sheet?.taxPercent ?? ''"></label>
            <button [disabled]="busy() || !loaded() || !check()?.ready">{{latest() ? 'Create new revision' : 'Create draft'}}</button>
          </form>
          <small>Uses current product prices. A new revision replaces any earlier approval.</small></details>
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
        @if(q.sheet.details; as d){
          <div class="row">
            @if(d.seller.name || d.seller.phone || d.seller.email || d.seller.gstin || d.seller.address){
              <div><small>From</small><erp-contact [party]="d.seller"/></div>}
            <div><small>Customer</small><erp-contact [party]="d.buyer"/></div>
          </div>
          @if(d.terms || d.additionalTerms){
            <h3>Terms and conditions</h3>
            <div style="white-space:pre-wrap;overflow-wrap:anywhere">{{d.terms}}@if(d.additionalTerms){<p>{{d.additionalTerms}}</p>}</div>
          }
        } @else {<small>Create a new revision to include company details and terms.</small>}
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
          @if(check()?.warnings?.length){
            <label class="check notice"><input type="checkbox" #ack (change)="acknowledged.set(ack.checked)">
              I acknowledge the stock shortage. This quote is subject to replenishment and does not guarantee delivery.</label>
          }
          <label class="check"><input #confirmed type="checkbox" [disabled]="!q.sheet.recipient" (change)="verified.set(confirmed.checked)">
            I verified the recipient, rates, tax and validity for this revision. @if(check()?.notices?.length){I reviewed the saved data warnings.}</label>
          <div class="row">
            <button [disabled]="busy() || !check()?.ready || !verified() || (!!check()?.warnings?.length && !acknowledged()) || !q.sheet.recipient" (click)="review(q,true)">Approve quotation</button>
            <button [disabled]="busy()" class="secondary" (click)="review(q,false)">Reject</button>
          </div>
        }
        @if(first && q.approved && selected()?.status === 'Quoted'){
          <div class="row">
            <button [disabled]="busy()" (click)="download(q)">Download approved PDF</button>
            @if(canWrite() && shareSupported){
              <button class="secondary" [disabled]="busy()" (click)="download(q,true)">Share approved PDF</button>
            }
          </div>
          @if(canWrite() && q.sheet.recipient){
            <h3>Email to {{q.sheet.recipient}}</h3>
            <button title="Open the downloaded .eml in a compatible desktop mail app" [disabled]="busy()" (click)="download(q,false,true)">Prepare email with PDF</button>
            <small> Open the .eml in a compatible mail app, check the sender and attachment, then press Send.</small>
            <details><summary>Using Gmail in your browser?</summary>
              <p>Download the approved PDF above. Open Gmail with the correct company account, attach Q-{{q.enquiryId}}-R{{q.revision}}.pdf and verify the recipient before sending.</p>
              <a [href]="gmail(q)" target="_blank" rel="noopener noreferrer">Compose in Gmail (attach PDF manually)</a>
            </details>
            @if(note()){<p role="status">{{note()}}</p>}
          }
        }
      </section>
    }
  `
})
export class Quotations implements OnInit {
  initialId=input(0);
  reviewed=output<void>();
  note=signal('');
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
  acknowledged = signal(false);
  loaded = signal(false);
  check = signal<Readiness|null>(null);
  money = inr.format;
  day = day;
  ist = ist;

  defaults=signal('');
  ngOnInit() {
    api<{terms?:string;quoteTerms?:string}>('/api/general')
      .then(d=>this.defaults.set([d.terms,d.quoteTerms].filter(Boolean).join('\n\n')))
      .catch(()=>this.defaults.set('Check the saved revision for company terms.'));
    this.select(this.initialId()); }
  select(id: number) { this.id.set(id); this.refresh(); }
  refresh() { return this.run(() => this.load()); }
  private async load() {
    this.note.set('');
    this.verified.set(false);
    this.acknowledged.set(false);
    this.loaded.set(false);
    this.check.set(null);
    this.history.set([]);
    this.enquiries.set(await api<Enquiry[]>('/api/enquiries'));
    if (this.id()) this.history.set(await api<Revision[]>('/api/quotations?enquiryId=' + this.id()));
    if (this.id() && this.canWrite()) this.check.set(await api<Readiness>('/api/quotations/readiness/'+this.id()));
    this.loaded.set(true);
  }
  draft(validUntil: string, taxPercent: number, additionalTerms:string) {
    return this.run(async () => {
      await api('/api/quotations/draft', 'POST', {
        enquiryId: this.id(), previousRevision: this.latest()?.revision ?? 0, validUntil, taxPercent, additionalTerms
      });
      await this.load();
    });
  }
  review(q: Revision, approve: boolean) {
    return this.run(async () => {
      await api('/api/quotations/' + q.id + '/review', 'POST', {
        approve, acknowledgeStockShortages: approve && this.acknowledged() ? this.check()?.warnings : [],
        confirmRecipient: approve ? q.sheet.recipient : null});
      this.reviewed.emit();
      await this.load();
    });
  }
  shareSupported = typeof navigator.share==='function' && typeof navigator.canShare==='function';
  gmail(q:Revision){
    const subject='Quotation Q-'+q.enquiryId+'-R'+q.revision;
    return 'https://mail.google.com/mail/?'+new URLSearchParams({view:'cm',fs:'1',to:q.sheet.recipient||'',su:subject,
      body:'Thank you for your enquiry. Please find the quotation attached for your review.'});
  }
  async emailFile(pdf:Blob,name:string,to:string){
    if(!/^[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.-]+$/.test(to))throw Error('Verify the email address and attach the approved PDF manually.');
    const bytes=new Uint8Array(await pdf.arrayBuffer());
    const boundary='quote_'+crypto.randomUUID();
    const parts=['X-Unsent: 1','To: '+to,'Subject: Quotation '+name.slice(0,-4),'MIME-Version: 1.0',
      'Content-Type: multipart/mixed; boundary="'+boundary+'"','','--'+boundary,'Content-Type: text/plain; charset=utf-8','',
      'Thank you for your enquiry. Please find the quotation attached for your review.','','--'+boundary,
      'Content-Type: application/pdf','Content-Disposition: attachment; filename="'+name+'"','Content-Transfer-Encoding: base64',''];
    for(let i=0;i<bytes.length;i+=57)parts.push(btoa(String.fromCharCode(...bytes.subarray(i,i+57))));
    parts.push('--'+boundary+'--','');
    return new Blob([parts.join('\r\n')],{type:'message/rfc822'});
  }
  download(q: Revision, share=false, email=false) {
    return this.run(async () => {
      const blob = await api<Blob>('/api/quotations/' + q.id + '/pdf');
      const name = 'Q-' + q.enquiryId + '-R' + q.revision + '.pdf';
      if (share) {
        const files=[new File([blob],name,{type:'application/pdf'})];
        if (!navigator.canShare({files})) throw Error('Use Download approved PDF and attach it to your email.');
        try { await navigator.share({files,title:name}); }
        catch(e){
          if ((e as Error).name !== 'AbortError') throw Error('Sharing unavailable. Download the PDF and attach it manually.');
        }
        return;
      }
      const a = document.createElement('a');
      a.href = URL.createObjectURL(email?await this.emailFile(blob,name,q.sheet.recipient||''):blob);
      a.download = email?name.slice(0,-4)+'.eml':name;
      this.note.set('Download requested for '+a.download+'. Nothing has been sent.');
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
