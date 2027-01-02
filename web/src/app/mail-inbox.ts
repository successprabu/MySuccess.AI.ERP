import {Quotations} from './quotations';
import type {LinkResult} from './product-links';
import {MailReview, Buyer, Product, Stock, Decision} from './mail-review';
import { Component, OnInit, OnDestroy, input, output, signal } from '@angular/core';
import { api, ist } from './api';

interface Item {sku:string;quantity:number;unit:string;evidence:string}
export interface Entry {
  alternateId?:number|null;
  id:number; stamp:string; result:string; reason:string; enquiryId:number|null; quoteId:number|null; simulation:boolean;
  message:{messageId:string;sender:string;text:string;hasAttachments:boolean;
    extraction:{requiredBy:string|null;lines:Item[]}|null};
}
interface Inbox {
  enabled:boolean; expires:string|null; rows:Entry[];
  settings:{mailbox:string; taxPercent:number; validDays:number; autoDraft:boolean}|null;
}

@Component({
  selector:'erp-mail-inbox', imports:[MailReview,Quotations],
  styles:[`
    .top{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}
    h2{margin:0}.badge{background:#e5f4ef;color:#075647;border-radius:15px;padding:4px 10px}
    .held{background:#fff0d4;color:#814400}
    details{border-top:1px solid #d8e3eb;margin-top:14px;padding:12px 0;overflow-wrap:anywhere}
    summary{cursor:pointer;font-weight:600;line-height:1.9}
    textarea,pre{width:100%;box-sizing:border-box;padding:12px;white-space:pre-wrap;overflow-wrap:anywhere}
    pre{background:#f3f7fa;max-height:220px;overflow:auto}
    .review-error{margin:8px 0;padding:10px;background:#fff3e8;border-left:4px solid currentColor}
    form{margin-top:12px}small{display:block;margin:8px 0}
  `],
  template:`
    <section class="panel">
      <div class="top"><h2>Email enquiries</h2>
        <button class="secondary" [disabled]="busy()" (click)="refresh()">Refresh inbox</button>
      </div>
      @if(error()){<p role="alert">{{error()}}</p>}
      @if(box(); as b){
        <p>{{b.settings?.mailbox || 'No mailbox configured'}} · {{b.enabled ? 'Intake key active' : 'Intake off'}}
          @if(b.enabled && b.expires){ · Expires {{ist(b.expires)}} IST}
        </p>
        <small>Test messages only. Gmail collection requires n8n. Drafts require human approval. Nothing is sent.</small>
        @if(admin()){
          <details>
            <summary>Configure Gmail intake</summary>
            <form #cfg (submit)="$event.preventDefault(); configure(cfg)">
              <div class="row">
                <label>Dedicated test mailbox<input type="email" required name="mailbox" [readOnly]="!!b.settings" [value]="b.settings?.mailbox || ''"></label>
                <label>Approved tax (%)<input type="number" required name="tax" min="0" max="100" step="0.01" [value]="b.settings?.taxPercent ?? ''"></label>
                <label>Validity (days)<input type="number" required name="days" min="1" max="90" [value]="b.settings?.validDays ?? ''"></label>
              </div>
              <label><input type="checkbox" name="auto" [checked]="b.settings?.autoDraft"> Prepare drafts automatically for verified requests</label>
              <small>Saving replaces the intake key immediately. Update the n8n header credential. The mailbox cannot be reassigned here.</small>
              <div class="row">
                <button [disabled]="busy()">Save and issue key</button>
                @if(b.enabled){<button type="button" class="secondary" [disabled]="busy()" (click)="revoke()">Revoke access</button>}
              </div>
            </form>
          </details>
          @if(secret()){
            <label>Copy to n8n · X-Mail-Key · Hidden after two minutes<input [value]="secret()" readonly autocomplete="off" (click)="$any($event.target).select()"></label>
            <button class="secondary" (click)="secret.set('')">Hide</button>
          }
          @if(b.enabled){
            <details>
              <summary>Simulate an extracted enquiry</summary>
              <p>Creates a test record and possibly a draft using your current policy. No Gmail or OpenAI call.</p>
              <form #sample (submit)="$event.preventDefault(); simulate(sample,b)">
                <div class="row"><label>Test customer email<input type="email" name="sender" required></label>
                  <label>SKU<input name="sku" required></label><label>Quantity<input name="qty" type="number" min="0.001" step="0.001" required></label>
                  <label>Unit<input name="unit" required></label><button [disabled]="busy()">Run simulation</button></div>
              </form>
            </details>
          }
        }
        @for(r of b.rows;track r.id){
          <details #item (toggle)="expanded.set(item.open?r.id:expanded()===r.id?0:expanded())">
            <summary><span class="badge" [class.held]="r.result==='Review'">{{r.result}}</span>
             {{r.simulation?'Test · ':''}}{{r.message.sender}} · {{ist(r.stamp)}} IST
             @if(r.enquiryId){ · Enquiry #{{r.enquiryId}} · Draft #{{r.quoteId}}}
            </summary>
            <small>Message {{r.message.messageId}}</small>
            <pre>{{r.message.text}}</pre>
            @if(r.enquiryId && r.quoteId){
              @if(expanded()===r.id){<erp-quotations [roles]="roles()" [initialId]="r.enquiryId" (reviewed)="changed.emit()" />} @else {<button (click)="expanded.set(r.id)">Review quotation</button>}
            } @else {<p>{{r.reason}}</p>}
            @if(admin() && r.alternateId){
              <button type="button" class="secondary" [disabled]="busy()" (click)="unlink(r)">Remove alternate sender link · #{{r.alternateId}}</button>
            }
            @if(!r.simulation && (r.result==='Review' || r.result==='Purchase')){
              <button class="secondary" [disabled]="busy()" (click)="routeOrder(r)">
                {{r.result==='Review'?'Move to Orders as a PO':'Return to enquiry review'}}</button>
            }
            @if(r.result==='Review'){
              @if(!r.message.hasAttachments && b.enabled){
                @if(ready()){
                  <erp-mail-review (catalogue)="catalogue.emit($event)" [entry]="r" [admin]="admin()" [customers]="customers()" [products]="products()" [stock]="stock()"
                    [busy]="busy()" [checking]="checking()===r.id" (created)="created.emit($event)"
                    (review)="decide(r,$event)" (navigate)="navigate.emit($event)" />
                  @if(reviewError(); as issue){
                    @if(issue.id===r.id){<p class="review-error" role="alert">{{issue.message}}</p>}
                  }
                } @else {<p>Waiting for customer and product lists…</p>}
              }
              <button class="secondary" [disabled]="busy()" (click)="dismiss(r)">Dismiss</button>
            }
          </details>
        } @empty {<p>No email records on this page.</p>}
        @if(before || b.rows.length===25){
          <div class="row"><button class="secondary" [disabled]="busy()" (click)="refresh()">Latest</button>
            @if(b.rows.length===25){<button class="secondary" [disabled]="busy()" (click)="refresh(b.rows[24].id)">Older</button>}
          </div>
        }
      }
    </section>`
})
export class MailInbox implements OnInit, OnDestroy {
  customers=input.required<Buyer[]>();
  products=input.required<Product[]>();
  stock=input.required<Stock[]>();
  ready=input.required<boolean>();
  expanded=signal(0);
  catalogue=output<LinkResult>();
  roles=input.required<string[]>();
  created=output<Buyer>();
  navigate=output<string>();
  admin=input.required<boolean>();
  changed=output<void>();
  box=signal<Inbox|null>(null);
  busy=signal(false);
  error=signal('');
  checking=signal<number|null>(null);
  reviewError=signal<{id:number;message:string}|null>(null);
  secret=signal('');
  before=0;
  expiry?:number;
  ist=ist;
  root='/api/mail-agent';
  ngOnInit(){this.refresh();}
  ngOnDestroy(){window.clearTimeout(this.expiry);this.secret.set('');}
  refresh(before=0){return this.run(undefined,before);}
  async run(action?:()=>Promise<void>,before=0,reviewId:number|null=null){
    if(this.busy()) return;
    this.busy.set(true); this.error.set('');
    this.checking.set(reviewId);
    this.reviewError.set(null);
    let saved=false;
    try{
      if(action){await action(); saved=true; this.changed.emit();}
      this.box.set(await api<Inbox>(this.root+'/inbox'+(before?'?before='+before:'')));
      this.before=before;
    }catch(e){
      const reason=(e as Error).message;
      if(reviewId===null) this.error.set(reason);
      else this.reviewError.set({id:reviewId,message:saved
        ? 'Review saved. Refresh the inbox to see the result. '+reason
        : 'Draft check failed. '+reason});
    }finally{this.checking.set(null); this.busy.set(false);}
  }
  configure(form:HTMLFormElement){
    const f=new FormData(form);
    if(!confirm('Bind this mailbox and issue a new key? Any previous key will stop working.')) return;
    this.run(async()=>{
      const x=await api<{key:string}>(this.root+'/configure','POST',{mailbox:f.get('mailbox'),taxPercent:Number(f.get('tax')),validDays:Number(f.get('days')),autoDraft:f.has('auto')});
      this.secret.set(x.key); window.clearTimeout(this.expiry);
      this.expiry=window.setTimeout(()=>this.secret.set(''),120000);
    });
  }
  revoke(){if(confirm('Stop intake for this company?')) this.run(async()=>{await api(this.root+'/revoke','POST');this.secret.set('');});}
  simulate(form:HTMLFormElement,b:Inbox){
    const f=new FormData(form);
    const sku=String(f.get('sku')).trim(),unit=String(f.get('unit')).trim(),quantity=Number(f.get('qty'));
    const evidence=[sku,quantity,unit].join(' ');
    this.run(()=>api<void>(this.root+'/simulate','POST',{mailbox:b.settings?.mailbox,messageId:crypto.randomUUID(),
      sender:f.get('sender'),text:'Please quote '+evidence,sentAt:new Date().toISOString(),hasAttachments:false,
      extraction:{intent:'enquiry',needsReview:false,requiredBy:null,lines:[{sku,quantity,unit,evidence}]}}));
  }
  unlink(r:Entry){
    if(confirm('Remove the alternate link for '+r.message.sender+' to customer #'+r.alternateId+'? Existing drafts stay unchanged.'))
      this.run(()=>api<void>(this.root+'/'+r.id+'/unlink/'+r.alternateId,'POST'),this.before);
  }
  decide(r:Entry,decision:Decision){
    this.run(()=>api<void>(this.root+'/'+r.id+'/review','POST',{dismiss:false,...decision}),this.before,r.id);
  }
  routeOrder(r:Entry){this.run(()=>api<void>(this.root+'/'+r.id+'/purchase','POST'),this.before,r.id);}
  dismiss(r:Entry){if(confirm('Close this message without drafting?')) this.run(()=>api<void>(this.root+'/'+r.id+'/review','POST',{dismiss:true}));}
}
