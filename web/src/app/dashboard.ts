import {Contact,ContactCard} from './general';
import { Component, OnInit, OnDestroy, signal } from '@angular/core';
import { api, ist } from './api';
import { Enquiry } from './enquiries';

interface Summary {
  orders?:{pending:number;approved:number;inbox:number};
  seller?:Contact;
  customers: number;
  products: number;
  byStatus: {status: string; count: number}[];
  recent: Enquiry[];
  tallyStatus:string;
  tallyLastSyncUtc: string | null;
}

@Component({ imports:[ContactCard],
  selector: 'erp-dashboard',
  template: `
    <h1>Dashboard</h1>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(data(); as d){
      @if(d.seller?.name){<section class="panel"><erp-contact [party]="d.seller"/></section>}
      <section class="panel" aria-live="polite" [style.border-left]="d.tallyStatus==='Online'?'5px solid #00726c':'5px solid #b45c14'">
        <strong>Tally · {{d.tallyStatus}}</strong>
        <p>Last successful stock sync · {{d.tallyLastSyncUtc ? ist(d.tallyLastSyncUtc)+' IST' : 'Waiting'}}</p>
        @if(d.tallyStatus!=='Online' || !d.tallyLastSyncUtc){
          <p class="warn" role="status">You can keep working and approve quotations using saved ERP data.
            @if(d.tallyLastSyncUtc){Stock may have changed since the last sync.}
            @else {Stock availability is unconfirmed.}
            Check availability before committing to delivery.</p>
        }
      </section>
      <div class="cards">
        <div class="panel"><small>Customers</small><strong>{{d.customers}}</strong></div>
        <div class="panel"><small>Products</small><strong>{{d.products}}</strong></div>
        @if(d.orders;as o){
          <div class="panel"><small>Incoming POs</small><strong>{{o.inbox}}</strong></div>
          <div class="panel"><small>Sales orders pending</small><strong>{{o.pending}}</strong></div>
          <div class="panel"><small>Approved sales orders</small><strong>{{o.approved}}</strong></div>
        }
        @for(s of statuses; track s){
          <div class="panel"><small>{{s}} enquiries</small><strong>{{count(d, s)}}</strong></div>
        }
      </div>
      <section class="panel">
        <h2>Recent enquiries</h2>
        <table>
          <tr><th>Customer</th><th>Status</th><th>Received (IST)</th></tr>
          @for(e of d.recent; track e.id){
            <tr><td><erp-contact [party]="e.buyer"/></td><td>{{e.status}}</td><td>{{ist(e.receivedAtUtc)}}</td></tr>
          } @empty {<tr><td colspan="3">No enquiries yet.</td></tr>}
        </table>
      </section>
    } @else if(!error()) {<p>Loading...</p>}`
})
export class Dashboard implements OnInit, OnDestroy {
  ist = ist;
  statuses = ['Review', 'Open', 'Quoted', 'Closed'];
  data = signal<Summary | undefined>(undefined);
  error = signal('');
  count = (d: Summary, status: string) => d.byStatus.find(x => x.status === status)?.count ?? 0;

  timer?:number;
  private loading=false;
  ngOnInit() {
    this.refresh();
    this.timer=window.setInterval(()=>{if(!document.hidden) this.refresh();},60000);
  }
  ngOnDestroy(){window.clearInterval(this.timer);}
  async refresh() {
    if(this.loading) return;
    this.loading=true;
    this.error.set('');
    try { this.data.set(await api<Summary>('/api/dashboard')); }
    catch (e) { this.data.set(undefined); this.error.set((e as Error).message); }
    finally {this.loading=false;}
  }
}
