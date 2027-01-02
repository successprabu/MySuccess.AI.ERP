import {Component, input, output, signal} from '@angular/core';
import {api,inr,ist} from './api';
import type {Product,Stock} from './mail-review';

type Item=Stock & {stamp:string;rate:number|null;current:boolean};
type Catalogue={products:Product[];stock:Item[]};
type Edit={item:Item;target:number;sku:string;price:number|null;selected:boolean;hint:string;issue:string};
export type LinkResult={products:Product[];stock:Stock[];productId:number};
const norm=(s:string)=>s.trim().toLowerCase().replace(/\s+/g,' ');

@Component({
  selector:'erp-links',
  styles:[`
    article>button{margin-top:8px;font-size:13px}
    :host{display:block;color:#16344b}
    .toolbar,.actions{display:flex;flex-wrap:wrap;gap:10px;align-items:center}
    .toolbar{padding:12px;background:#edf5f8;border-radius:12px}
    article{padding:14px 0;border-bottom:1px solid #d6e1eb}
    .head{display:flex;gap:10px;align-items:center;flex-wrap:wrap}
    .head strong{flex:1;min-width:140px;overflow-wrap:anywhere}
    .fields{display:grid;grid-template-columns:2fr 1fr;gap:12px;margin:12px 0}
    .fields label{min-width:0}
    .pill{background:#fff0da;color:#864405;border-radius:18px;padding:4px 10px;font-size:13px}
    .ok{background:#dcf5ec;color:#075b48}
    small{display:block;margin:7px 0;overflow-wrap:anywhere}
    .actions{position:sticky;bottom:0;background:white;padding:10px 0;border-top:1px solid #ccdce6}
    .danger{color:#a02727;border-color:#d39d9d}
    button{padding:8px 12px}button:disabled{cursor:default}
    @media(max-width:660px){.fields{grid-template-columns:1fr}.head strong{min-width:65%}}
  `],
  template:`
    <h2>Product mapping</h2>
    <p>Choose a Tally item and its ERP product. Saving updates the ERP name and selling price. Quantities stay in Tally.</p>
    <details><summary>How do matches work?</summary>
      <p>Suggestions require one matching name and exact unit. Verify the pack size before linking. A SKU is your unique product code. Unlinking keeps both records and removes its stock estimate from future quotes.</p>
    </details>
    <div class="toolbar">
      <label>Find stock or SKU<input type="search" [value]="search" #term (input)="search=term.value;page=0" placeholder="Try Cement"></label>
      <label>Status<select [value]="filter" #statusFilter (change)="filter=statusFilter.value;page=0">
        @for(f of ['All','Unlinked','Linked','Review'];track f){<option>{{f}}</option>}
      </select></label>
      <button type="button" class="secondary" [disabled]="busy()" (click)="reload()">Refresh</button>
    </div>
    @if(offline){<p class="warn">{{savedHint()}} You can still link products and confirm ERP prices.</p>
      <button type="button" [disabled]="busy()" (click)="sync()">Request sync</button>}
    @if(visible(); as list){
      <p>{{list.length}} results
        @if(!single() && list.length){
          <button type="button" class="secondary" (click)="selectPage(list)" [disabled]="busy()" title="Only ready exact name and unit suggestions on this page">Select page suggestions</button>
        }
      </p>
      @for(d of list.slice(page*15,page*15+15);track d.item.id){
        <article>
          <div class="head">
            @if(!single()){<input type="checkbox" [attr.aria-label]="'Include '+d.item.name" [checked]="d.selected" #include (change)="d.selected=include.checked" [disabled]="busy()">}
            <strong>{{d.item.name}}</strong>
            <span>{{d.item.quantity ?? 'Unknown'}} {{d.item.unit}}</span>
            <span class="pill" [class.ok]="status(d)==='Linked'">{{status(d)}}</span>
          </div>
          @if(d.item.productId){<small>Current ERP product #{{d.item.productId}} {{byId.get(d.item.productId)?.sku}}</small>}
          @if(d.item.quantity==null){<small class="warn">Quantity unknown. You can link this item without confirming availability.</small>}
            <div class="fields">
              <label>ERP product ({{d.item.unit}})
                <select #target (change)="d.target=+target.value;choose(d)" [disabled]="busy()">
                  <option [value]="-1" [selected]="d.target===-1">Choose a product</option>
                  <option [value]="0" [selected]="d.target===0">+ Create a new product</option>
                  @for(p of choices(d);track p.id){
                    <option [value]="p.id" [selected]="d.target===p.id">{{p.sku}} / {{p.name}} / {{money(p.price)}}</option>
                  }
                </select>
              </label>
              <label title="Confirm the selling price per unit before applying">Price per {{d.item.unit}} (INR)
                <input type="number" step="0.01" min="0.01" [value]="d.price ?? ''" #rate (input)="d.price=rate.valueAsNumber" [disabled]="busy()">
              </label>
              @if(d.target===0){<label>New SKU<input maxlength="64" placeholder="e.g. CEM100" [value]="d.sku" #sku (input)="d.sku=sku.value" [disabled]="busy()"></label>}
            </div>
            <small>{{d.hint || 'Only active products with the same unit and no other link are available.'}}</small>
            @if(d.issue){<p role="alert">{{d.issue}}</p>}
            <div class="head">
              <button type="button" [disabled]="busy()" (click)="apply([d])">{{d.target===0?'Create & link':!d.item.productId?'Link product':d.item.productId===d.target?'Confirm price':'Remap product'}}</button>
              @if(single() && status(d)==='Linked'){<button type="button" class="secondary" (click)="publish(d.item.productId!)">Use linked product</button>}
              @if(d.item.productId){<button type="button" class="secondary danger" [disabled]="busy()" (click)="apply([d],true)">Unlink</button>}
            </div>
          <button type="button" class="secondary" (click)="history(d.item.id)" [attr.aria-expanded]="audit()?.id===d.item.id">Link history</button>
          @if(audit();as a){
            @if(a.id===d.item.id){
              <small>Latest 20 changes (IST)</small>
              @for(h of a.list;track $index){
                <small>{{ist(h.stamp)}} / {{h.change.action || 'Approved'}}
                  @if(h.change.previous){ from #{{h.change.previous}}}
                  @if(h.change.TargetId){ to #{{h.change.TargetId}}}
                  @if(h.change.Price){ / {{money(h.change.Price)}}}
                  / User {{h.change.actor}}</small>
              } @empty {<small>No changes yet.</small>}
            }
          }
        </article>
      } @empty { @if(!busy()){<p>No matches. Clear the search or change the status. If the stock item is missing, add it in Tally and sync.</p>} }
      <div class="actions">
        @if(list.length>15){
          <button type="button" class="secondary" [disabled]="page===0" (click)="page=page-1">Previous</button>
          Page {{page+1}}
          <button type="button" class="secondary" [disabled]="(page+1)*15>=list.length" (click)="page=page+1">Next</button>
        }
        @if(!single() && selected().length){
          <button type="button" [disabled]="busy()" (click)="apply(selected())">Review & apply {{selected().length}}</button>
          <button type="button" class="secondary" [disabled]="busy()" (click)="clear()">Clear selection</button>
        }
        @if(busy()){<span role="status">Working...</span>}
        @if(message()){<span role="status">{{message()}}</span>}
        @if(error()){<span role="alert">{{error()}}</span>}
      </div>
    }
  `
})
export class ProductLinks {
  ist=ist;
  audit=signal<{id:number;list:{stamp:string;change:{action?:string;actor:string;TargetId:number|null;previous?:number;Price?:number}}[]}|null>(null);
  async history(id:number){
    if(this.audit()?.id===id){this.audit.set(null);return;}
    try{this.audit.set({id,list:await api(this.root+'/product-links/'+id+'/history')});}
    catch(e){this.error.set((e as Error).message);}
  }
  single=input(false);
  query=input('');
  saved=output<LinkResult>();
  money=inr.format;
  last:string|null=null;
  savedHint(){return 'Using saved ERP data. '+(this.last?'Last stock sync '+ist(this.last)+' IST.':'Stock sync time unavailable.');}
  search='';filter='All';page=0;offline=true;
  busy=signal(false);message=signal('');error=signal('');
  rows:Edit[]=[];
  byId=new Map<number,Product>();
  owners=new Map<number,number>();
  products:Product[]=[];
  root='/api/tally/pilot';
  ngOnInit(){this.search=this.query();this.reload();}
  status(d:Edit){
    const p=this.byId.get(d.item.productId || 0);
    return d.item.quantity==null?'Review':!d.item.productId?'Unlinked':
      d.item.current && p?.isActive && p.unit===d.item.unit && p.name===d.item.name?'Linked':'Review';
  }
  choices(d:Edit){
    return this.products.filter(p=>p.isActive && p.unit===d.item.unit && (!this.owners.has(p.id)||p.id===d.item.productId));
  }
  visible(){
    const q=norm(this.search);
    return this.rows.filter(d=>(this.filter==='All'||this.status(d)===this.filter) &&
      norm(d.item.name+' '+(this.byId.get(d.item.productId||d.target)?.sku||'')).includes(q));
  }
  selected(){return this.rows.filter(d=>d.selected);}
  clear(){this.rows.forEach(d=>d.selected=false);}
  selectPage(list:Edit[]){
    for(const d of list.slice(this.page*15,this.page*15+15))
      if(d.hint && d.target>0 && d.price) d.selected=true;
    if(!this.selected().length) this.message.set('No exact suggestions with a price on this page. Choose products and prices manually.');
  }
  choose(d:Edit){
    d.hint='';d.issue='';
    d.price=this.byId.get(d.target)?.price || d.item.rate || null;
  }
  async load(){
    const [data,state]=await Promise.all([api<Catalogue>(this.root+'/product-links'),api<{stale:boolean;pending:boolean;last:string|null}>(this.root+'/status')
      .catch(()=>({stale:true,pending:false,last:null}))]);
    this.audit.set(null);
    this.last=state.last;
    this.offline=state.stale||state.pending;
    this.products=data.products;
    this.byId=new Map(data.products.map(p=>[p.id,p]));
    this.owners=new Map(data.stock.filter(s=>s.productId).map(s=>[s.productId!,s.id]));
    const candidates=new Map<string,Product[]>();
    const key=(p:Product|Item)=>JSON.stringify([norm(p.name),p.unit]);
    for(const p of data.products) if(p.isActive && !this.owners.has(p.id)){
      const k=key(p);
      candidates.set(k,[...(candidates.get(k)||[]),p]);
    }
    this.rows=data.stock.map(item=>{
      const matches=candidates.get(key(item));
      const hint=!item.productId && matches?.length===1?'Suggested by name and unit. Verify the product and price.':'';
      const p=item.productId?this.byId.get(item.productId):hint?matches?.[0]:undefined;
      return {item,target:p?.isActive && p.unit===item.unit?p.id:-1,sku:'',price:p?.price||item.rate||null,selected:false,hint,issue:''};
    });
    if(this.page*15>=this.visible().length)this.page=0;
  }
  publish(productId:number){
    this.saved.emit({productId,products:this.products.filter(p=>p.isActive),
      stock:this.rows.map(d=>({...d.item,mapping:this.status(d)}))});
  }
  async reload(){
    this.busy.set(true);this.error.set('');this.message.set('');
    try{await this.load();}catch(e){this.offline=true;this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  async sync(){
    this.busy.set(true);
    try{await api(this.root+'/request','POST');this.message.set('Sync requested. Refresh after the connector finishes.');}
    catch(e){this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  async apply(batch:Edit[],unlink=false){
    if(this.busy())return;
    this.message.set('');this.error.set('');
    if(batch.length>50){this.error.set('Review up to 50 items at a time.');return;}
    const used=new Set<string>();
    const summary=[];
    for(const d of batch){
      const p=this.byId.get(d.target);
      const key=norm(p?.sku||d.sku);
      d.issue='';
      if(!unlink && (!key || d.target<0 || !d.price || d.price<=0 || used.has(key))){
        d.issue='Choose a unique product or new SKU and enter a positive price.';
        this.error.set(d.item.name+' - '+d.issue);return;
      }
      used.add(key);
      summary.push(d.item.name+' ('+d.item.unit+') '+(unlink?'unlink from #'+d.item.productId:
        (d.item.productId?'from #'+d.item.productId+' ':'')+'-> '+(p?p.sku+' '+p.name:d.sku.trim()+' (new)')+' / '+this.money(d.price!)));
    }
    if(!confirm((this.offline?this.savedHint()+'\n':'')+(unlink?'Remove this link and its price approval? Both records will remain.':
      'Approve these ERP names and selling prices? Tally stays unchanged. Each item saves separately.')+'\n\n'+summary.join('\n')))return;
    this.busy.set(true);
    const failed:string[]=[];
    let done=0;
    try{
      for(const d of batch){
        try{
          await api(this.root+'/'+d.item.id+'/accept','POST',{
            stamp:d.item.stamp,previousProductId:d.item.productId,unlink,
            targetId:unlink?null:d.target||null,sku:d.sku.trim(),price:unlink?null:d.price
          });
          done++;
        }catch(e){d.issue=(e as Error).message;failed.push(d.item.name+' - '+d.issue);}
      }
      if(failed.length)this.error.set(failed.join(' / '));
      if(done){
        this.message.set(done+' saved. '+(unlink?'Link removed.':'ERP updated.'));
        await this.load();
        const id=this.single() && !unlink?this.rows.find(d=>d.item.id===batch[0].item.id)?.item.productId:0;
        this.publish(id||0);
      }
    }catch(e){this.offline=true;this.error.set('Refresh to verify saved changes. '+(e as Error).message);}
    finally{this.busy.set(false);}
  }
}
