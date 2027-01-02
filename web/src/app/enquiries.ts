import {Contact,ContactCard} from './general';
import type {Buyer, Product, Stock} from './mail-review';
import { Component, OnInit, computed, input, output, signal } from '@angular/core';
import { MailInbox } from './mail-inbox';
import { api, day, ist } from './api';

export interface Enquiry {
  buyer:Contact;
  id: number;
  customer: string;
  source: string;
  status: string;
  requiredBy: string | null;
  notes: string | null;
  receivedAtUtc: string;
  lines: {sku: string; quantity: number; unit: string}[];
}
interface Suggestion {productId:number; quantity:number}

@Component({
  selector: 'erp-enquiries',
  imports:[ContactCard,MailInbox],
  template: `
    <h1>Enquiries</h1>
    <p>Email enquiries can be matched, approved and shared here. For manual enquiries, set the status to Open and continue in Quotations.</p>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(canWrite()){
      <erp-mail-inbox [roles]="roles()" (catalogue)="products.set($event.products);stock.set($event.stock)" [admin]="roles().includes('Admin')" [customers]="customers()" [products]="products()" [stock]="stock()" [ready]="ready()" (created)="addBuyer($event)" (navigate)="navigate.emit($event)" (changed)="load()"/>
      <form class="panel" #form (submit)="$event.preventDefault(); save(form)">
        <div class="row">
          <label>Customer<select name="customerId" required>
            <option value="">Select</option>
            @for(c of customers(); track c.id){<option [value]="c.id">{{c.name}}</option>}
          </select></label>
          <label>Source<select name="source"><option>email</option><option>phone</option><option>whatsapp</option><option>walk-in</option></select></label>
          <label>Required by<input name="requiredBy" type="date"></label>
          <label>Notes<input name="notes" maxlength="2000"></label>
        </div>
        <details>
          <summary>Import item lines from email or WhatsApp</summary>
          <p>Paste one SKU | quantity | unit per line. Choose the customer yourself. Preview replaces the editable lines below after confirmation.</p>
          <label>Items<textarea #paste maxlength="12000" rows="4" placeholder="M10 | 100 | Nos"></textarea></label>
          <button type="button" class="secondary" [disabled]="busy()" (click)="preview(paste.value)">Preview items</button>
        </details>
        @if(imported()){
          <p role="status">Review all {{lines().length}} lines and the selected customer before saving.</p>
          <label>Source message reference<input name="eventId" maxlength="200" required pattern=".*[^ ].*"></label>
        }
        @for(line of lines(); track line){
          <div class="row">
            <label>Product<select [name]="'product' + line" required>
              <option value="">Select</option>
              @for(p of products(); track p.id){<option [value]="p.id" [selected]="initial.get(line)?.productId===p.id">{{p.sku}} - {{p.name}}</option>}
            </select></label>
            <label>Quantity<input [name]="'quantity' + line" type="number" min="0.001" step="any" [value]="initial.get(line)?.quantity ?? ''" required></label>
            @if(lines().length > 1){<button type="button" class="secondary" (click)="remove(line)">Remove</button>}
          </div>
        }
        <div class="row">
          <button type="button" class="secondary" (click)="add()">Add line</button>
          <button [disabled]="busy()">Save enquiry</button>
        </div>
      </form>
    }
    <section class="panel">
      <table>
        <tr><th>Customer</th><th>Items</th><th>Source</th><th>Required by</th><th>Received (IST)</th><th>Status</th></tr>
        @for(e of rows(); track e.id){
          <tr>
            <td>#{{e.id}} · <erp-contact [party]="e.buyer"/>@if(e.notes){<br><small>{{e.notes}}</small>}</td>
            <td>@for(l of e.lines; track $index){<div>{{l.sku}} x {{l.quantity}} {{l.unit}}</div>}</td>
            <td>{{e.source}}</td>
            <td>{{e.requiredBy ? day(e.requiredBy) : 'Not given'}}</td>
            <td>{{ist(e.receivedAtUtc)}}</td>
            <td>
              @if(canWrite()){
                <select aria-label="Status" (change)="setStatus(e, $any($event.target).value)">
                  @for(s of statuses; track s){<option [disabled]="s === 'Quoted'" [selected]="s === e.status">{{s}}</option>}
                </select>
              } @else {{{e.status}}}
            </td>
          </tr>
        } @empty {<tr><td colspan="6">No enquiries yet.</td></tr>}
      </table>
    </section>`
})
export class Enquiries implements OnInit {
  roles = input.required<string[]>();
  ist = ist;
  day = day;
  statuses = ['Review', 'Open', 'Quoted', 'Closed'];
  rows = signal<Enquiry[]>([]);
  customers = signal<Buyer[]>([]);
  products = signal<Product[]>([]);
  stock = signal<Stock[]>([]);
  ready = signal(false);
  navigate = output<string>();
  addBuyer(c:Buyer){this.customers.update(list=>[...list,c]);}
  lines = signal([0]);
  next = 1;
  imported = signal(false);
  initial = new Map<number,Suggestion>();
  preview(text:string) {
    return this.run(async () => {
      const data = await api<{lines:Suggestion[]}>('/api/enquiries/preview/v1','POST',{text});
      if(data.lines.some(x=>!this.products().some(p=>p.id===x.productId))) throw Error('Product unavailable in this list. Refresh and review.');
      if(!window.confirm('Replace the current item lines with '+data.lines.length+' suggestions?')) return;
      this.initial.clear();
      this.lines.set(data.lines.map(x=>{const id=this.next++; this.initial.set(id,x); return id;}));
      this.imported.set(true);
    });
  }
  error = signal('');
  busy = signal(false);
  canWrite = computed(() => this.roles().some(r => r === 'Admin' || r === 'Sales'));

  add() { this.lines.update(l => [...l, this.next++]); }
  remove(line: number) { this.lines.update(l => l.filter(x => x !== line)); }

  ngOnInit() {
    return this.run(async () => {
      const [customers, products, stock] = await Promise.all([api<Buyer[]>('/api/customers'), api<Product[]>('/api/products'), api<Stock[]>('/api/tally/stock')]);
      this.stock.set(stock);
      this.customers.set(customers.filter(x => x.isActive));
      this.products.set(products.filter(x => x.isActive));
      this.ready.set(true);
      await this.load();
    });
  }

  async load() { this.rows.set(await api<Enquiry[]>('/api/enquiries')); }

  save(form: HTMLFormElement) {
    const data = new FormData(form);
    return this.run(async () => {
      await api('/api/enquiries', 'POST', {
        customerId: Number(data.get('customerId')),
        source: data.get('source'),
        eventId: String(data.get('eventId') ?? '').trim() || null,
        requiredBy: data.get('requiredBy') || null,
        notes: data.get('notes') || null,
        lines: this.lines().map(i => ({productId: Number(data.get('product' + i)), quantity: Number(data.get('quantity' + i))}))
      });
      form.reset();
      this.initial.clear();
      this.imported.set(false);
      this.lines.set([this.next++]);
      await this.load();
    });
  }

  setStatus(enquiry: Enquiry, status: string) {
    return this.run(async () => {
      try { await api(`/api/enquiries/${enquiry.id}/status`, 'PUT', {status}); }
      finally { await this.load(); }
    });
  }

  private async run(action: () => Promise<void>) {
    this.busy.set(true);
    this.error.set('');
    try { await action(); }
    catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
