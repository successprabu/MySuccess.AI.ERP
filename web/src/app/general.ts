import { Component, input, signal, OnInit } from '@angular/core';
import { Notifications } from './notifications';
import { api } from './api';

export interface Contact {
  name:string; email?:string|null; phone?:string|null; gstin?:string|null; address?:string|null;
}

@Component({
  selector:'erp-contact',
  styles:[':host{display:block;overflow-wrap:anywhere;white-space:pre-line;margin:.4rem 0} small{display:block}'],
  template:`
    @if(party();as p){
      <strong>{{p.name}}</strong>
      @if(p.gstin){<small>GSTIN · {{p.gstin}}</small>}
      @if(p.phone){<small>{{p.phone}}</small>}
      @if(p.email){<small>{{p.email}}</small>}
      @if(p.address){<small>{{p.address}}</small>}
    }
  `
})
export class ContactCard { party=input<Contact|null>(); }

@Component({
  selector:'erp-general', imports:[Notifications],
  styles:['.fields{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(100%,280px),1fr));gap:16px}textarea{min-height:100px}label{display:block;margin-bottom:12px}'],
  template:`
    <h1>General</h1>
    @if(data();as d){
      <form #form (submit)="$event.preventDefault();save(form)" (input)="message.set('')">
        <section class="panel"><h2>Company details</h2>
          <p>These details identify your business on new quotations. Changes stay in ERP.</p>
          <div class="fields">
            @for(f of fields;track f.key){
              <label>{{f.label}}<input [name]="f.key" [type]="f.type" [maxLength]="f.max" [value]="d[f.key] || ''"></label>
            }
          </div>
          <label>Business address<textarea name="address" maxlength="1500" [value]="d['address'] || ''"></textarea></label>
        </section>
        <section class="panel"><h2>Terms and conditions</h2>
          <p>Shared terms appear first. Add any special terms below or leave them blank. Existing quotation revisions and saved voucher terms stay unchanged.</p>
          <label>All documents<textarea name="terms" maxlength="4000" placeholder="Payment and delivery conditions" [value]="d['terms'] || ''"></textarea></label>
          <div class="fields">
            @for(f of types;track f.key){
              <label>{{f.label}}<textarea [name]="f.key" maxlength="2000" [value]="d[f.key] || ''"></textarea></label>
            }
          </div>
          <small>Use printable English text for quotation PDFs.</small>
          <button [disabled]="busy()">{{busy()?'Saving…':'Save settings'}}</button>
        </section>
      </form>
    }
    <p role="status">{{message()}}</p>
    <erp-notifications />
  `
})
export class General implements OnInit {
  fields=[{key:'name',label:'Company name',type:'text',max:200},{key:'gstin',label:'GSTIN',type:'text',max:15},
    {key:'phone',label:'Contact number',type:'tel',max:30},{key:'email',label:'Email',type:'email',max:200}];
  types=[{key:'quoteTerms',label:'Quotations'},{key:'purchaseTerms',label:'Purchase orders'},
    {key:'salesTerms',label:'Sales orders'},{key:'invoiceTerms',label:'Invoices'}];
  data=signal<Record<string,string|null>|null>(null);
  message=signal('');
  busy=signal(false);
  async ngOnInit(){
    try{this.data.set(await api<Record<string,string|null>>('/api/general'));}
    catch(e){this.message.set((e as Error).message);}
  }
  async save(form:HTMLFormElement){
    if(this.busy())return;
    this.busy.set(true);
    const body:Record<string,string|null>={};
    new FormData(form).forEach((value,key)=>body[key]=String(value).trim()||null);
    try{await api('/api/general','PUT',body);this.message.set('Settings saved for this company.');}
    catch(e){this.message.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
}
