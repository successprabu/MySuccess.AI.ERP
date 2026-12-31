import { Component, OnInit, signal } from '@angular/core';
import { api, ist } from './api';
import { Enquiry } from './enquiries';

interface Summary {
  customers: number;
  products: number;
  byStatus: {status: string; count: number}[];
  recent: Enquiry[];
  tallyLastSyncUtc: string | null;
}

@Component({
  selector: 'erp-dashboard',
  template: `
    <h1>Dashboard</h1>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(data(); as d){
      <div class="cards">
        <div class="panel"><small>Customers</small><strong>{{d.customers}}</strong></div>
        <div class="panel"><small>Products</small><strong>{{d.products}}</strong></div>
        @for(s of statuses; track s){
          <div class="panel"><small>{{s}} enquiries</small><strong>{{count(d, s)}}</strong></div>
        }
      </div>
      <section class="panel">
        <h2>Recent enquiries</h2>
        <table>
          <tr><th>Customer</th><th>Status</th><th>Received (IST)</th></tr>
          @for(e of d.recent; track e.id){
            <tr><td>{{e.customer}}</td><td>{{e.status}}</td><td>{{ist(e.receivedAtUtc)}}</td></tr>
          } @empty {<tr><td colspan="3">No enquiries yet.</td></tr>}
        </table>
      </section>
      <p>Tally stock last synced: {{d.tallyLastSyncUtc ? ist(d.tallyLastSyncUtc) : 'never'}}</p>
    } @else if(!error()) {<p>Loading...</p>}`
})
export class Dashboard implements OnInit {
  ist = ist;
  statuses = ['Review', 'Open', 'Quoted', 'Closed'];
  data = signal<Summary | undefined>(undefined);
  error = signal('');
  count = (d: Summary, status: string) => d.byStatus.find(x => x.status === status)?.count ?? 0;

  async ngOnInit() {
    try { this.data.set(await api<Summary>('/api/dashboard')); }
    catch (e) { this.error.set((e as Error).message); }
  }
}
