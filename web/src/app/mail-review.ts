import {Contact,ContactCard} from './general';
import {ProductLinks, LinkResult} from './product-links';
import {Component, computed, input, output, signal} from '@angular/core';
import {api, inr} from './api';
import type {Entry} from './mail-inbox';

export interface Buyer extends Contact {id:number;name:string;email?:string|null;isActive:boolean}
export interface Stock {id:number;productId?:number|null;name:string;unit:string;quantity:number|null;mapping?:string}
export interface Product {id:number;name:string;sku:string;unit:string;price:number;isActive:boolean}
export interface Decision {
  customerId:number; verifyAlternate:boolean; requiredBy:string|null;
  lines:{sku:string;quantity:number;unit:string;evidence:string}[];
}
const norm=(s?:string|null)=>s?.trim().toLowerCase() || '';

@Component({
  selector:'erp-mail-review', imports:[ContactCard,ProductLinks],
  styles:[`
    dialog{width:min(840px,96vw);max-height:90dvh;border:0;border-radius:16px;padding:20px;color:#16344b}dialog::backdrop{background:#102b46a8}dialog .close{float:right;position:sticky;top:0;z-index:2} :host{display:block;margin-bottom:12px}
    .block{padding:16px;background:#f6f9fc;border:1px solid #dfe7ee;border-radius:12px;margin-bottom:12px}
    h3{font-size:16px;margin:0 0 10px}p{margin:6px 0 12px}
    .line{display:grid;grid-template-columns:minmax(0,1fr) 110px 110px auto;gap:10px;align-items:end}
    .line label{min-width:0;margin:0}.line button{padding-inline:12px}
    .hint{display:block;margin:6px 0 12px;color:#455e75}
    .check{display:flex;gap:10px;align-items:center;margin:14px 0}
    .check input{margin:0;flex:none}
    .verified{color:#00685e;font-weight:600}
    @media(max-width:900px){.line{grid-template-columns:1fr 1fr auto}.line label:first-child{grid-column:1/-1}.block{padding:12px}}
  `],
  template:`
    <div class="block">
      <h3>1 · Customer</h3>
      @if(matches().length===1){
        <p class="verified">Email matched · {{matches()[0].name}} (#{{matches()[0].id}})</p>
      } @else {
        @if(matches().length>1){
          <p>Several customers use this email. Choose the buyer for this request.</p>
        } @else if(entry().alternateId){
          <p>Verified alternate sender. Confirm the primary recipient before drafting.</p>
        } @else {
          <p>No active customer matches {{entry().message.sender}}.</p>
          <form class="row" (submit)="$event.preventDefault(); create(name.value)">
            <label>New customer name<input #name required maxlength="150" placeholder="Enter the verified business name"></label>
            <button type="submit" class="secondary" [disabled]="busy() || creating()">Create customer</button>
          </form>
          @if(error()){<p role="alert">{{error()}}</p>}
          @if(!admin() || entry().simulation){<small>Ask an admin to verify alternate addresses on a real enquiry.</small>}
        }
        @if(options().length){
          <label>Existing customer
            <select #buyer (change)="choose(+buyer.value);confirmed.checked=false">
              <option value="">Select customer</option>
              @for(c of options();track c.id){
                <option [value]="c.id" [selected]="selected()===c.id">{{c.name}} · {{c.email}} (#{{c.id}})</option>
              }
            </select>
          </label>
        }
        @if(alternate()){
          <label class="check"><input type="checkbox" #verify [checked]="verified()" (change)="verified.set(verify.checked);confirmed.checked=false">
            I verified that this sender represents the selected customer. Save this link when the draft succeeds. The primary email stays unchanged.</label>
        }
      }
      @if(recipient();as customer){<small>Quotation recipient</small><erp-contact [party]="customer"/>}
    </div>
    <form #form (submit)="$event.preventDefault(); submit(form)">
      <div class="block">
        <h3>2 · Match products</h3>
        @for(line of rows;track line;let i=$index){
          <div class="line">
            <label>{{line.sku || 'Product'}} · {{line.unit || 'Select unit'}}
              <select required [name]="'p'+i" #product (change)="line.id=+product.value; confirmed.checked=false">
                <option value="">Choose ERP product</option>
                @for(p of products();track p.id){
                  <option [value]="p.id" [selected]="line.id===p.id">{{p.sku}} · {{p.name}} ({{p.unit}}) · {{balance(p.id)}}</option>
                }
              </select>
            </label>
            <label>Quantity<input type="number" [name]="'q'+i" required step="0.001" min="0.001" max="1000000000" #qty [value]="line.quantity" (input)="line.quantity=+qty.value;confirmed.checked=false"></label>
            <label>Unit<input readonly [value]="find(line.id)?.unit || '—'"></label>
            <button type="button" class="secondary" [disabled]="rows.length===1" (click)="rows.splice(i,1);confirmed.checked=false">Remove</button>
          </div>
          @if(admin()){
            <button type="button" class="secondary" [disabled]="busy()" title="Link or create a product without leaving this enquiry"
              (click)="editing=i;confirmed.checked=false;picker.showModal()">
              {{linked().has(line.id)?'Review link & price':'Find & link Tally item'}}</button>
          }
          @if(find(line.id); as p){
            @if(!linked().has(p.id)){<small class="warn">No stock link shown. You can quote at the saved ERP price. Verify availability before delivery.</small>}
            @if(linked().get(p.id);as s){
              @if(s.quantity==null || s.mapping!=='Linked'){<small class="warn">Stock unconfirmed. You can continue with ERP pricing.</small>}
              @if(s.quantity!=null && s.quantity<requested(p.id)){
                <div class="warn" role="status">Stock shortage. Tally balance {{s.quantity}} {{s.unit}}, requested {{requested(p.id)}} {{s.unit}}. You can quote subject to replenishment. Update Tally before dispatch.</div>
              }
            }
            <small class="hint">Listed price · {{p.price>0 ? money(p.price) : 'Needs review'}} / {{p.unit}}
            @if(line.unit && !sameUnit(line.unit,p.unit)){<strong class="warn"> · Unit changed. Verify quantity manually. No conversion applied.</strong>}</small>
          } @else {<small class="hint">Match the requested item to an active SKU. Check the original email above.</small>}
        }
        <button type="button" class="secondary" [disabled]="rows.length>=50" (click)="rows.push(blank());confirmed.checked=false">+ Add item</button>
        <small class="hint">Balances are from the last sync. The server checks stock and prices again when drafting.
          Verify units before quoting. No automatic unit conversion.</small>
      </div>
      <label>Requested delivery date<input name="date" type="date" [value]="entry().message.extraction?.requiredBy || ''" (input)="confirmed.checked=false"></label>
      <label class="check"><input #confirmed type="checkbox" required> I verified the sender, recipient, products, quantities, units and date.</label>
      @if(!recipient()){<p class="warn">Choose or create a customer to continue.</p>}
      <button type="submit" [disabled]="busy() || creating() || !recipient() || (alternate() && !verified())">
        {{checking() ? 'Checking request…' : 'Check and prepare draft'}}
      </button>
    </form>
    <dialog (cancel)="$event.preventDefault(); ifIdle(picker)" #picker aria-label="Link a Tally item" (close)="editing=-1">
      @if(editing>=0){
        <button class="secondary close" type="button" [disabled]="links.busy()" (click)="picker.close()">Close</button>
        <erp-links #links [single]="true" [query]="find(rows[editing].id)?.name || rows[editing].sku"
          (saved)="mapped($event);picker.close()" />
      }
    </dialog>
  `
})
export class MailReview {
  entry=input.required<Entry>();
  customers=input.required<Buyer[]>();
  products=input.required<Product[]>();
  stock=input.required<Stock[]>();
  linked=computed(()=>new Map(this.stock().filter(s=>s.productId!=null).map(s=>[s.productId!,s])));
  ifIdle(picker:HTMLDialogElement){if(!picker.querySelector(".close:disabled")) picker.close();}
  editing=-1;
  catalogue=output<LinkResult>();
  mapped(result:LinkResult){
    this.catalogue.emit(result);
    if(this.editing>=0)this.rows[this.editing].id=result.productId;
  }
  requested(id:number){
    return this.rows.reduce((sum,line)=>line.id===id ? sum+Math.round(line.quantity*1000) : sum,0)/1000;
  }
  balance(id:number){
    const s=this.linked().get(id);
    if(!s) return 'No Tally link shown';
    return (s.mapping==='Linked' ? 'Tally' : 'Needs review')+' · '+(s.quantity ?? 'Unknown')+' '+s.unit;
  }
  admin=input.required<boolean>();
  busy=input.required<boolean>();
  checking=input.required<boolean>();
  created=output<Buyer>();
  review=output<Decision>();
  navigate=output<string>();
  selected=signal(0);
  verified=signal(false);
  creating=signal(false);
  error=signal('');
  money=(n:number)=>inr.format(n);
  sameUnit=(a:string,b:string)=>norm(a)===norm(b);
  matches=computed(()=>this.customers().filter(c=>norm(c.email)===norm(this.entry().message.sender)));
  options=computed(()=>this.matches().length ? this.matches() : this.customers().filter(c=>c.email &&
    (this.entry().alternateId ? c.id===this.entry().alternateId : this.admin() && !this.entry().simulation)));
  recipient=computed(()=>this.matches().length===1 ? this.matches()[0] : this.options().find(c=>c.id===this.selected()));
  alternate=computed(()=>!!this.recipient() && !this.matches().length && !this.entry().alternateId);
  blank=()=>({sku:'',quantity:1,unit:'',id:0});
  rows:ReturnType<typeof this.blank>[]=[];
  find(id:number){return this.products().find(p=>p.id===id);}
  choose(id:number){this.selected.set(id);this.verified.set(false);}
  ngOnInit(){
    this.rows=(this.entry().message.extraction?.lines || []).map(l=>{
      const exact=this.products().filter(p=>norm(p.sku)===norm(l.sku) && this.sameUnit(p.unit,l.unit));
      return {...l,id:exact.length===1 ? exact[0].id : 0};
    });
    if(!this.rows.length) this.rows.push(this.blank());
  }
  async create(name:string){
    const email=this.entry().message.sender.trim();
    if(!name.trim() || this.creating() || !confirm('Create active customer '+name.trim()+' with '+email+' in the current company?')) return;
    this.creating.set(true);
    this.error.set('');
    try{
      const c=await api<Buyer>('/api/customers','POST',{name:name.trim(),email,isActive:true});
      this.created.emit({...c,name:name.trim(),email,isActive:true});
    }catch(e){this.error.set((e as Error).message);}
    finally{this.creating.set(false);}
  }
  submit(form:HTMLFormElement){
    const customer=this.recipient();
    if(!customer || (this.alternate() && !this.verified())) return;
    const data=new FormData(form);
    const lines=this.rows.map((_,i)=>{
      const p=this.find(Number(data.get('p'+i)))!;
      return {sku:p.sku,quantity:Number(data.get('q'+i)),unit:p.unit,evidence:'reviewed'};
    });
    this.review.emit({customerId:customer.id,verifyAlternate:this.alternate() && this.verified(),
      requiredBy:String(data.get('date')||'') || null,lines});
  }
}
