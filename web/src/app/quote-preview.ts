import { Component, signal } from '@angular/core';
import { api, inr } from './api';

interface Quote {
  subtotal: number;
  tax: number;
  total: number;
  lines: {sku: string; ordered: number; canPack: number; shortage: number; amount: number}[];
}

@Component({
  selector: 'erp-quote-preview',
  template: `
    <h1>Quotation preview</h1>
    <p>Sample prices and stock. Nothing is saved or sent.</p>
    <form class="panel row" (submit)="$event.preventDefault(); calculate(b.valueAsNumber, n.valueAsNumber)"
          (input)="quote.set(undefined); error.set('')">
      <label>M10 bolts<input #b type="number" required min="0" max="100000" value="1000"></label>
      <label>M12 nuts<input #n type="number" required min="0" max="100000" value="500"></label>
      <button [disabled]="busy()">{{busy() ? 'Checking...' : 'Preview quotation'}}</button>
    </form>
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(quote(); as q){
      <section class="panel" aria-live="polite">
        <table>
          <tr><th>Item</th><th>Qty</th><th>Can pack</th><th>Short</th><th>Value</th></tr>
          @for(line of q.lines; track line.sku){
            <tr><td>{{line.sku}}</td><td>{{line.ordered}}</td><td>{{line.canPack}}</td>
            <td [class.warn]="line.shortage > 0">{{line.shortage}}</td><td>{{inr.format(line.amount)}}</td></tr>
          }
        </table>
        <p>Subtotal {{inr.format(q.subtotal)}} / Sample tax (18%) {{inr.format(q.tax)}}</p>
        <h2>Total {{inr.format(q.total)}}</h2>
      </section>
    }`
})
export class QuotePreview {
  inr = inr;
  quote = signal<Quote | undefined>(undefined);
  error = signal('');
  busy = signal(false);

  async calculate(bolts: number, nuts: number) {
    this.busy.set(true);
    this.error.set('');
    try {
      this.quote.set(await api<Quote>('/api/demo/quotation', 'POST', {bolts, nuts}));
    } catch (e) {
      this.error.set((e as Error).message);
    } finally { this.busy.set(false); }
  }
}
