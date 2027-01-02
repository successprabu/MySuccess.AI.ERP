import {Component, input, signal, OnInit} from '@angular/core';
import {api, inr, ist} from './api';
import {Contact, ContactCard} from './general';

interface Line {sku:string;unit:string;quantity:number|null;rate:number|null}
interface Hint {number:string;reference:string;buyer:string;orderDate:string;delivery:string|null;
  tax:number|null;address:string;terms:string;items:Line[]}
interface Purchase extends Hint {quoteId:number;mailId:number|null;extraTerms:string;documentHash:string|null}
interface Quote {id:number;reference:string;requiredBy:string|null;terms:string;remaining:number[];
  sheet:{customer:string;recipient:string;validUntil:string;taxPercent:number;details?:{buyer:Contact};
  items:(Line&{name:string})[]}}
interface Check {errors:string[];differences:string[];notes:string[];total:number;subtotal:number;tax:number}
interface Verified {check:Check;verification:string;poTerms:string;salesTerms:string}
interface Incoming {id:number;message:{sender:string;text:string;messageId:string;extraction?:{purchase?:Hint}}}
interface RecordRow {id:number;status:string;order:{po:Purchase;quote:Quote['sheet'];check:Check;poDefaults:string;
  salesTerms:string;reason:string;reviewNote:string;enteredUtc:string;reviewedUtc:string}}
interface Data {quotes:Quote[];orders:RecordRow[];inbox:Incoming[];today:string;canExtract:boolean;poDefaults:string;salesTerms:string}

@Component({
  selector:'erp-orders',imports:[ContactCard],
  styles:[`
    .grid{display:grid;gap:14px;grid-template-columns:repeat(auto-fit,minmax(min(215px,100%),1fr));margin:14px 0}
    .line{display:grid;grid-template-columns:2fr 1fr 1fr 1fr auto;gap:12px;align-items:end;margin:14px 0}
    .bar,.tick{display:flex;flex-wrap:wrap;align-items:center;gap:12px}
    .bar{justify-content:space-between}
    .tick{flex-wrap:nowrap;margin:14px 0}.tick input{width:auto;flex:none}
    .box{background:#eef5fa;padding:16px;border-radius:12px;margin:12px 0}
    .good{color:#075b50;background:#e0f6ee;border-radius:10px;padding:12px}
    .warn{color:#873d0e;background:#fff3de;border-left:4px solid #d78b21;padding:12px}
    .error{color:#922626;background:#fff1ed;border-left:4px solid #aa3838;padding:12px}
    details{margin:12px 0}summary{cursor:pointer;color:#035e59;font-weight:600}
    .text,pre{white-space:pre-wrap;overflow-wrap:anywhere;font:inherit}
    fieldset{border:0;min-width:0;padding:0}label{display:block;min-width:0}
    input,select,textarea{width:100%;min-width:0}textarea{min-height:80px}
    .scroll{overflow:auto} small{display:block;margin-top:5px}
    @media(max-width:760px){.line{grid-template-columns:1fr 1fr;border-bottom:1px solid #d5e2e8;padding-bottom:12px}}
  `],
  template:`
    <div class="bar"><h1>Orders</h1><button class="secondary" [disabled]="busy()" (click)="refresh()">Refresh</button></div>
    <p>Check a customer purchase order against an approved quotation. An admin approves the sales order separately.</p>
    @if(data();as d){
      <div class="bar">
        <button [class.secondary]="history()" (click)="history.set(false)">Purchase orders · {{d.inbox.length}} incoming</button>
        <button [class.secondary]="!history()" (click)="history.set(true)">Sales orders · {{d.orders.length}}</button>
      </div>
      @if(!history()){
        <fieldset [disabled]="busy()" (input)="invalidate()">
          <section class="panel">
            <h2>1 · Choose a source</h2>
            <label>Customer email or manual entry
              <select #mail (change)="source(+mail.value)" [value]="po.mailId || 0">
                <option value="0">Enter a PO manually or upload a PDF</option>
                @for(m of d.inbox;track m.id){<option [value]="m.id">{{m.message.sender}} · {{m.message.extraction?.purchase?.number || m.message.messageId}}</option>}
              </select>
            </label>
            @if(incoming;as m){
              <div class="box"><b>{{m.message.sender}}</b> · {{m.message.messageId}}<pre>{{m.message.text}}</pre></div>
              <small>Verify suggestions against the original email. Missing fields need your input.</small>
            }
            @if(d.canExtract){
              <details><summary>Read a purchase order PDF</summary>
                <p>Only upload an authorized document. After malware scanning, the PDF goes to OpenAI for extraction. Review the suggestions before saving.</p>
                <input type="file" #file accept="application/pdf">
                <button (click)="extract(file.files?.item(0))">Read PDF and replace form</button>
              </details>
            } @else {<small>PDF extraction needs a configured scanner and AI connection. You can enter the PO below.</small>}
            @if(po.documentHash){<p class="good">PDF read. Verify every field with the original.</p>}
            <label>Approved quotation
              <select #pick [value]="po.quoteId" (change)="choose(+pick.value)">
                <option value="0">Select an approved quotation</option>
                @for(q of d.quotes;track q.id){
                  <option [value]="q.id">{{q.reference}} · {{q.sheet.customer}} · {{q.sheet.recipient}} · Valid through {{q.sheet.validUntil}}</option>
                }
              </select>
            </label>
            @if(!d.quotes.length){<p class="warn">Approve a quotation in Quotations first.</p>}
          </section>
          @if(quote;as q){
            <section class="panel">
              <h2>2 · Compare the customer PO</h2>
              <div class="box">
                <b>{{q.reference}} · {{q.sheet.customer}} · GST {{q.sheet.taxPercent}}%</b>
                <erp-contact [party]="q.sheet.details?.buyer"/>
                <p>Requested delivery {{q.requiredBy || 'unspecified'}}</p>
                <div class="scroll"><table><thead><tr><th>Quoted item</th><th>Quoted</th><th>Remaining</th><th>Rate</th></tr></thead>
                  <tbody>@for(l of q.sheet.items;track $index;let i=$index){
                    <tr><td>{{l.sku}} · {{l.name}}</td><td>{{l.quantity}} {{l.unit}}</td><td>{{q.remaining[i]}} {{l.unit}}</td><td>{{money(l.rate || 0)}}</td></tr>
                  }</tbody></table></div>
                <small>Remaining excludes pending and approved orders. Stock is checked at dispatch.</small>
                <details><summary>Quotation terms</summary><p class="text">{{q.terms || 'None'}}</p></details>
              </div>
              <div class="grid">
                <label>Customer PO number<input #num maxlength="80" [value]="po.number" (input)="po.number=num.value"></label>
                <label>Quote reference on PO<input #ref [value]="po.reference" (input)="po.reference=ref.value"></label>
                <label>Buyer name<input #buyer [value]="po.buyer" (input)="po.buyer=buyer.value"></label>
                <label>Order date<input #placed type="date" [value]="po.orderDate" (input)="po.orderDate=placed.value"></label>
                <label>Delivery date<input #due type="date" [value]="po.delivery || ''" (input)="po.delivery=due.value || null"></label>
                <label>GST (%)<input #tax type="number" step=".01" [value]="po.tax" (input)="po.tax=tax.valueAsNumber"></label>
              </div>
              <h3>PO items</h3>
              @for(l of po.items;track l;let i=$index){
                <div class="line">
                  <label>SKU<input #sku list="skus" [value]="l.sku || ''" (input)="l.sku=sku.value"></label>
                  <label>Quantity<input #qty type="number" step=".001" [value]="l.quantity" (input)="l.quantity=qty.valueAsNumber"></label>
                  <label>Unit<input #unit [value]="l.unit || ''" (input)="l.unit=unit.value"></label>
                  <label>Rate (₹)<input #rate type="number" step=".001" [value]="l.rate" (input)="l.rate=rate.valueAsNumber"></label>
                  <button class="secondary" (click)="remove(i)">Remove</button>
                </div>
              }
              <datalist id="skus">@for(l of q.sheet.items;track $index){<option [value]="l.sku">{{l.name}}</option>}</datalist>
              <button class="secondary" (click)="add()">+ Add item</button>
              <div class="grid">
                <label>Delivery address<textarea #address [value]="po.address" (input)="po.address=address.value"></textarea></label>
                <label>Terms on customer PO<textarea #terms [value]="po.terms" (input)="po.terms=terms.value"></textarea></label>
                <label>Additional sales order terms<textarea #extra maxlength="2000" [value]="po.extraTerms" (input)="po.extraTerms=extra.value"></textarea></label>
              </div>
              <button (click)="validate()">Compare with quotation</button>
            </section>
          }
        </fieldset>
        @if(verified();as v){
          <section class="panel">
            <h2>3 · Review and create sales order</h2>
            @for(x of v.check.errors;track $index){<p class="error">{{x}}</p>}
            @for(x of v.check.differences;track $index){<p class="warn">{{x}}</p>}
            @for(x of v.check.notes;track $index){<p class="box">{{x}}</p>}
            @if(!v.check.errors.length){
              <p class="good">Subtotal {{money(v.check.subtotal)}} · GST {{money(v.check.tax)}} · <b>Total {{money(v.check.total)}}</b></p>
              <p class="text">ERP purchase terms · {{v.poTerms || 'None'}}</p>
              <p class="text">Sales order terms · {{v.salesTerms || 'None'}}</p>
              @if(v.check.differences.length && !admin()){
                <p class="warn">Ask an administrator to review exceptions before creating this order.</p>
              } @else {
                <label>Review note {{v.check.differences.length?'(required for exceptions)':'(optional)'}}<input #reason maxlength="500"></label>
                <label class="tick"><input #verifiedPo type="checkbox">I verified the buyer, original PO, all differences and terms. This does not reserve stock.</label>
                <button [disabled]="busy()" (click)="create(v,reason.value,verifiedPo.checked)">Accept PO and create sales draft</button>
              }
            }
          </section>
        }
      } @else {
        @for(r of d.orders;track r.id){
          <section class="panel">
            <div class="bar"><h2>SO-{{r.id}} · {{r.order.po.buyer}}</h2><b>{{r.status}}</b></div>
            <p>{{r.order.po.number}} · {{r.order.po.reference}} · Created {{ist(r.order.enteredUtc)}} IST</p>
            <erp-contact [party]="r.order.quote.details?.buyer"/>
            <p>Order {{r.order.po.orderDate}} · Delivery {{r.order.po.delivery || 'unspecified'}} · {{r.order.po.address}}</p>
            @for(l of r.order.po.items;track $index){<p>{{l.sku}} · {{l.quantity}} {{l.unit}} × {{money(l.rate || 0)}}</p>}
            <b>GST {{r.order.po.tax}}% · Total {{money(r.order.check.total)}}</b>
            @for(x of r.order.check.differences;track $index){<p class="warn">{{x}}</p>}
            @for(x of r.order.check.notes;track $index){<p>{{x}}</p>}
            <p>{{r.order.reason}}</p>
            <details><summary>Terms and conditions</summary>
              <p class="text">Customer PO · {{r.order.po.terms || 'None'}}</p>
              <p class="text">ERP purchase · {{r.order.poDefaults || 'None'}}</p>
              <p class="text">Sales order · {{r.order.salesTerms || 'None'}}</p>
            </details>
            @if(r.status==='Pending' && admin()){
              <label>Decision note (required for rejection)<input #note maxlength="500"></label>
              <label class="tick"><input type="checkbox" #confirm>I checked this sales order and confirm my decision.</label>
              <div class="bar">
                <button [disabled]="busy()" (click)="decide(r,true,confirm.checked,note.value)">Approve sales order</button>
                <button class="secondary" [disabled]="busy()" (click)="decide(r,false,confirm.checked,note.value)">Reject and release quantity</button>
              </div>
            } @else if(r.order.reviewedUtc){<p>{{ist(r.order.reviewedUtc)}} IST · {{r.order.reviewNote}}</p>}
            @if(resultId()===r.id && message()){<p role="status">{{message()}}</p>}
          </section>
        } @empty {<section class="panel">No sales orders yet. Start with a customer PO.</section>}
      }
      @if(error()){<p role="alert" class="error">{{error()}}</p>}
    }
    @if(!data() && error()){<p role="alert">{{error()}}</p>}
    @if(!resultId() && message()){<p role="status">{{message()}}</p>}
    @if(busy()){<p role="status">Working…</p>}
  `
})
export class Orders implements OnInit {
  admin=input.required<boolean>();
  data=signal<Data|null>(null);
  verified=signal<Verified|null>(null);
  busy=signal(false); history=signal(false); error=signal('');message=signal('');resultId=signal(0);
  money=inr.format;ist=ist;
  root='/api/purchase-orders';
  po=this.empty();
  get quote(){return this.data()?.quotes.find(q=>q.id===this.po.quoteId);}
  get incoming(){return this.data()?.inbox.find(m=>m.id===this.po.mailId);}
  empty():Purchase{return {number:'',reference:'',buyer:'',orderDate:'',delivery:null,tax:null,address:'',terms:'',
    items:[],quoteId:0,mailId:null,extraTerms:'',documentHash:null};}
  ngOnInit(){this.refresh();}
  invalidate(){this.verified.set(null);this.error.set('');this.message.set('');}
  async run(fn:()=>Promise<void>){
    if(this.busy())return;
    this.error.set('');this.message.set('');this.busy.set(true);
    try{await fn();}catch(e){this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  async load(){this.data.set(await api<Data>(this.root));this.invalidate();}
  refresh(){this.run(()=>this.load());}
  source(id:number){
    this.invalidate();this.po=this.empty();this.po.mailId=id||null;
    const hint=this.incoming?.message.extraction?.purchase;
    if(hint)this.apply(hint,null);
  }
  apply(h:Hint,hash:string|null){
    const match=this.data()?.quotes.find(q=>q.reference===h.reference);
    this.po={...this.empty(),mailId:this.po.mailId,quoteId:match?.id||0,documentHash:hash,
      number:h.number||'',reference:h.reference||'',buyer:h.buyer||'',orderDate:h.orderDate||'',delivery:h.delivery,
      tax:h.tax,address:h.address||'',terms:h.terms||'',items:(h.items||[]).filter(Boolean).map(i=>({...i}))};
    this.invalidate();
  }
  choose(id:number){
    this.invalidate();this.po.quoteId=id;
    const q=this.quote;
    if(!q || this.po.mailId || this.po.documentHash)return;
    this.po={...this.empty(),number:this.po.number,quoteId:id,buyer:q.sheet.customer,reference:q.reference,
      orderDate:this.data()!.today,delivery:q.requiredBy,tax:q.sheet.taxPercent,address:q.sheet.details?.buyer.address||'',
      terms:q.terms,items:q.sheet.items.map((l,i)=>({sku:l.sku,unit:l.unit,rate:l.rate,quantity:q.remaining[i]})).filter(l=>l.quantity>0)};
  }
  extract(file?:File|null){
    if(!file || file.size>4194304 || file.type!=='application/pdf'){this.error.set('Choose a PDF up to 4 MB.');return;}
    this.run(async()=>{
      const r=await api<{hint:Hint;documentHash:string}>(this.root+'/extract','POST',file);
      this.apply(r.hint,r.documentHash);
    });
  }
  add(){this.po.items.push({sku:'',quantity:null,unit:'',rate:null});this.invalidate();}
  remove(i:number){this.po.items.splice(i,1);this.invalidate();}
  validate(){
    this.invalidate();
    if(!this.po.orderDate || !Number.isFinite(this.po.tax) || !this.po.items.length ||
       this.po.items.some(i=>!i.sku || !i.unit || !Number.isFinite(i.quantity) || !Number.isFinite(i.rate))){
      this.error.set('Check dates, GST and all PO lines. Enter a SKU, unit, quantity and rate for each.');return;
    }
    this.run(async()=>this.verified.set(await api<Verified>(this.root+'/validate','POST',this.po)));
  }
  create(v:Verified,reason:string,confirmed:boolean){
    if(!confirmed){this.error.set('Confirm that you checked the PO first.');return;}
    this.run(async()=>{
      const r=await api<RecordRow>(this.root,'POST',{po:this.po,verification:v.verification,reason,confirmed});
      this.po=this.empty();this.verified.set(null);this.history.set(true);this.resultId.set(r.id);
      await this.load();this.message.set('Sales order created. Admin approval is pending.');
    });
  }
  decide(r:RecordRow,approve:boolean,confirmed:boolean,note:string){
    this.resultId.set(r.id);
    this.run(async()=>{
      await api(this.root+'/'+r.id+'/review','POST',{approve,confirmed,note});
      await this.load();this.message.set(approve?'Approved. No stock reserved and nothing sent.':'Rejected. Quantity released.');
    });
  }
}
