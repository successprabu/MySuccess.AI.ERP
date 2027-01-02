import {Contact,ContactCard} from './general';
import { Component, computed, signal, OnInit, OnDestroy } from '@angular/core';
import { api, day, inr, ist } from './api';

interface Account {
  role: string; movement: number; difference: number|null;
  ledger: { name:string; parent:string; guid:string; openingBalance:number|null; closingBalance:number|null };
}
interface Transaction {
  status:string; value:number|null;
  voucher: { guid:string; date:string; voucherType:string; voucherNumber:string; partyLedgerName:string;
    entries:{ledgerName:string;amount:number|null}[] };
}
interface Note {guid:string;terms:string;extra:string}
interface Snapshot {
  seller?:Contact; contacts?:{guid:string;party:Contact}[];
  savedTerms?:Note[]; defaults?:{po:string;so:string;invoice:string};
  preview?:boolean; company:string; from:string; to:string; stale:boolean; pending:boolean; last:string|null;
  history:{id:number;stamp:string;payload:string}[];
  totals:{type:string;count:number;value:number}[];
  report:null|{
    accounts:Account[]; transactions:Transaction[]; billStatus:string;
    bills:{name:string; ledgerName:string; billDate:string; closingBalance:number}[];
  };
}
const path = '/api/tally/pilot/finance';
@Component({ imports:[ContactCard],
 selector:'erp-finance',
 styles:[`
   .top {display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap}
   .top h1 {margin:0}
   .switch {display:flex;flex-wrap:wrap;gap:6px;margin:12px 0}
   .flag {border-left:4px solid #d97726}
   .num {text-align:right;white-space:nowrap;font-variant-numeric:tabular-nums}
   td small {display:block}
   details summary {cursor:pointer;font-weight:600}
   .hint {color:#49627d}
   .summary {background:#123253;color:white;border-radius:14px;padding:18px;margin-bottom:16px}
   .summary small {color:#bee9e3}
   .summary .warn {color:#ffd79e}
   .summary strong {font-size:20px}
   .cards button {text-align:left;border:1px solid #d9e6ef;color:#193555;background:white}
   .cards strong {font-size:24px}
   .cards button.active {background:#dff3ef;border-color:#00726c}
 `],
 template:`
   <div class="top"><h1>Tally finance</h1>
     <div class="row">
       <button class="secondary" [disabled]="busy()" (click)="load()">{{data()?.preview ? 'Back to sync' : 'Refresh'}}</button>
       <button [disabled]="busy() || !data() || data()?.preview || data()?.pending" (click)="load(true)">Sync finance</button>
     </div>
   </div>
   @if(error()){<p role="alert">{{error()}}</p>}
   @if(local){
     <details class="panel">
       <summary>Preview a v0.3 export</summary>
       <p>Select summary.json, ledgers.json and vouchers.json from one test export. Preview runs on this PC and does not change the saved snapshot.</p>
       <input #files type="file" multiple accept=".json" aria-label="Three connector JSON files">
       <button [disabled]="busy()" (click)="preview(files.files)">Preview files</button>
     </details>
   }
   @if(data();as d){
     @if(d.seller){<section class="panel"><erp-contact [party]="d.seller"/></section>}
     <section class="summary top">
       <div><strong>{{d.company}}</strong><br><small>{{day(d.from)}} – {{day(d.to)}} · Read only</small></div>
       <div><b [class.warn]="d.stale">{{d.preview ? 'File preview · not saved' : d.pending ? 'Sync requested' : !d.last ? 'Waiting for connector' : d.stale ? 'Last saved data · check history' : 'Synced'}}</b>
       <br><small>{{d.preview ? 'v0.3 does not verify cancellation or optional flags' : d.last ? ist(d.last) + ' IST' : 'No financial snapshot yet'}}</small></div>
     </section>
     @if(d.report;as report){
       <div class="cards">
         @for(tile of cards();track tile.label){
           <button [class.active]="view()===tile.label" (click)="select(tile.label)">{{tile.label}}<strong>{{tile.count}}</strong></button>
         }
       </div>
       <section class="panel">
         <div class="top"><h2>Voucher totals</h2><small>One side of each balanced voucher · INR</small></div>
         <div class="switch">
           @for(t of d.totals;track t.type){
             <button [class.secondary]="type()!==t.type" (click)="select('Vouchers',t.type)">{{t.type}} ({{t.count}}) · {{money(t.value)}}</button>
           }
         </div>
         <small>Receipts may include capital or other income. Attendance, cancelled and optional vouchers are excluded from totals.</small>
       </section>
       <section class="panel">
         <div class="top">
           <h2>{{type() || view()}}</h2>
           <input type="search" placeholder="Search this view" aria-label="Search records" [value]="query()" (input)="query.set($any($event.target).value);page.set(0)">
         </div>
         @if(view()==='Vouchers'){
           <p><small>Expand a number to inspect signed entries. Negative amounts are displayed with a minus sign.</small></p>
           <table><thead><tr><th>Date</th><th>Type / number</th><th>Party</th><th>Status</th><th class="num">Value</th></tr></thead>
           <tbody>@for(t of tx().slice(start(),start()+25);track t.voucher.guid){
             <tr><td>{{day(t.voucher.date)}}</td><td><details><summary>{{t.voucher.voucherType}} #{{t.voucher.voucherNumber}}</summary>
               @for(line of t.voucher.entries;track $index){<p>{{line.ledgerName || 'No accounting ledger'}} · {{money(line.amount)}}</p>}
               <small>{{t.voucher.guid}}</small>
               @if(!d.preview && t.voucher.guid && kind(t.voucher.voucherType);as k){
                 <h3>Terms and conditions</h3>
                 <p style="white-space:pre-wrap;overflow-wrap:anywhere">{{notes().get(t.voucher.guid)?.terms ?? d.defaults?.[k]}}</p>
                 <label>Extra terms for this document<textarea #extra maxlength="2000" [value]="notes().get(t.voucher.guid)?.extra || ''" (input)="saved.set('')"></textarea></label>
                 <small>Saving keeps these defaults with this voucher in ERP. Tally stays unchanged.</small>
                 <button [disabled]="busy()" (click)="saveTerms(t.voucher.guid,extra.value)">Save terms</button>
                 @if(saved()===t.voucher.guid){<small role="status">Terms saved</small>}
               }</details></td>
               <td>{{t.voucher.partyLedgerName || '—'}}<erp-contact [party]="byName().get(t.voucher.partyLedgerName)"/></td><td>{{t.status}}</td><td class="num">{{money(t.value)}}</td></tr>
           }</tbody></table>
         } @else if(view()==='Bills'){
           <p><b>{{report.billStatus}}</b></p>
           <p>Source balances only. Confirm each reference in Tally before relying on it. An unavailable report does not mean a zero balance. No reminders are sent.</p>
           <table><thead><tr><th>Ledger</th><th>Reference</th><th>Tally date</th><th class="num">Signed balance</th></tr></thead>
           <tbody>@for(b of bills().slice(start(),start()+25);track $index){
             <tr><td>{{b.ledgerName}}<erp-contact [party]="byName().get(b.ledgerName)"/></td><td>{{b.name}}</td><td>{{b.billDate || '—'}}</td><td class="num">{{money(b.closingBalance)}}</td></tr>
           }</tbody></table>
         } @else {
           <p class="hint">Difference = closing balance − opening balance − signed movement. Review missing amounts and calculated accounts such as Profit &amp; Loss in Tally.</p>
           <table><thead><tr><th>Ledger</th><th class="num">Opening</th><th class="num">Movement</th><th class="num">Closing</th><th class="num">Difference</th></tr></thead>
           <tbody>@for(a of accounts().slice(start(),start()+25);track a.ledger.guid){
             <tr [class.flag]="a.difference!==0"><td>{{a.ledger.name}}<small>{{a.ledger.parent}}</small><erp-contact [party]="byGuid().get(a.ledger.guid)"/></td>
               <td class="num">{{money(a.ledger.openingBalance)}}</td><td class="num">{{money(a.movement)}}</td>
               <td class="num">{{money(a.ledger.closingBalance)}}</td>
               <td class="num" [class.warn]="a.difference!==0">{{a.difference===null ? 'Unknown' : a.difference===0 ? 'Matched' : money(a.difference)}}</td></tr>
           }</tbody></table>
         }
         <div class="top"><p>{{count()}} records</p>
           <button class="secondary" [disabled]="!page()" (click)="page.set(page()-1)">Previous</button>
           <button class="secondary" [disabled]="start()+25>=count()" (click)="page.set(page()+1)">Next</button>
         </div>
       </section>
     }
     @if(!d.preview){<section class="panel"><h2>Finance sync history</h2><small>Full checks reconcile the period. Delta counts show changed rows received. Missing source records require review.</small>
       @for(row of d.history;track row.id){<p>{{ist(row.stamp)}} IST · {{row.payload}}</p>}
       @empty {<p>Keep the connector running with the test company open.</p>}
     </section>}
   }
 `
})
export class Finance implements OnInit, OnDestroy {
  saved=signal('');
  notes=computed(()=>new Map(this.data()?.savedTerms?.map(n=>[n.guid,n] as const)));
  byGuid=computed(()=>new Map(this.data()?.contacts?.map(c=>[c.guid,c.party] as const)));
  byName=computed(()=>{
    const result=new Map<string,Contact|undefined>();
    for(const {ledger} of this.report()?.accounts || []){
      result.set(ledger.name,result.has(ledger.name)?undefined:this.byGuid().get(ledger.guid));
    }
    return result;
  });
  kind(type:string){
    if(type==='Purchase Order')return 'po' as const;
    if(type==='Sales Order')return 'so' as const;
    return ['Sales','Purchase','Invoice','Sales Invoice','Purchase Invoice'].includes(type)?'invoice' as const:null;
  }
  async saveTerms(guid:string,extra:string){
    if(this.busy() || this.data()?.preview)return;
    this.error.set('');this.busy.set(true);this.saved.set('');
    try{
      const note=await api<Note>(path+'/terms','PUT',{guid,extra});
      this.data.update(d=>d && {...d,savedTerms:[...(d.savedTerms||[]).filter(n=>n.guid!==guid),note]});
      this.saved.set(guid);
    }catch(e){this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  data=signal<Snapshot|null>(null);
  view=signal('Review');
  type=signal('');
  query=signal('');
  page=signal(0);
  busy=signal(false);
  error=signal('');
  day=day;
  ist=ist;
  money=(value:number|null)=>value==null?'—':inr.format(value);
  start=computed(()=>this.page()*25);
  report=computed(()=>this.data()?.report);
  cards=computed(()=>{
    const r=this.report(), rows=r?.accounts || [];
    return [
      {label:'Ledgers',count:rows.length},
      {label:'Customers',count:rows.filter(a=>a.role==='Customer').length},
      {label:'Suppliers',count:rows.filter(a=>a.role==='Supplier').length},
      {label:'Vouchers',count:r?.transactions.length || 0},
      {label:'Review',count:rows.filter(a=>a.difference!==0).length},
      {label:'Bills',count:r?.bills.length || '—'}
    ];
  });
  matches(s:string){return s.toLowerCase().includes(this.query().toLowerCase().trim());}
  accounts=computed(()=>this.report()?.accounts.filter(a=>{
    const v=this.view();
    return (v==='Ledgers'||(v==='Review' && a.difference!==0)||a.role+'s'===v) && this.matches(a.ledger.name+' '+a.ledger.parent);
  }) || []);
  tx=computed(()=>this.report()?.transactions.filter(t=>(!this.type()||t.voucher.voucherType===this.type())
    && this.matches([t.voucher.voucherType,t.voucher.voucherNumber,t.voucher.partyLedgerName,t.status].join(' '))) || []);
  bills=computed(()=>this.report()?.bills.filter(b=>this.matches(b.name+' '+b.ledgerName)) || []);
  count=computed(()=>this.view()==='Vouchers'?this.tx().length:this.view()==='Bills'?this.bills().length:this.accounts().length);
  local=location.origin==='http://127.0.0.1:5084';
  async preview(files:FileList|null){
    if(!this.local || this.busy())return;
    this.error.set('');this.busy.set(true);
    try {
      const all=Array.from(files || []);
      const read=(name:string)=>{
        const file=all.find(f=>f.name===name+'.json');
        if(!file || all.length!==3)throw Error('Select summary.json, ledgers.json and vouchers.json together.');
        return file.text();
      };
      const [summary,ledgers,vouchers]=await Promise.all(['summary','ledgers','vouchers'].map(read));
      const d=await api<Snapshot>(path+'/preview','POST',{summary,ledgers,vouchers});
      this.data.set({...d,history:[],last:null,stale:false,pending:false});
      this.select('Review');
    }catch(e){this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  timer?:number;
  select(label:string,type=''){this.view.set(label);this.type.set(type);this.query.set('');this.page.set(0);}
  ngOnInit(){
    this.load();
    this.timer=window.setInterval(()=>{if(!document.hidden && !this.data()?.preview && (this.data()?.pending || !this.data()?.last)) this.load();},15000);
  }
  ngOnDestroy(){window.clearInterval(this.timer);}
  async load(sync=false){
    if(this.busy())return;
    this.busy.set(true);this.error.set('');
    try {
      if(sync)await api(path+'/request','POST');
      this.data.set(await api<Snapshot>(path));
      if(this.start()>=this.count())this.page.set(0);
    }catch(e){this.error.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
}
