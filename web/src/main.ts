import { Component } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';

interface Quote {
  subtotal: number;
  tax: number;
  total: number;
  lines: {sku: string; ordered: number; canPack: number; shortage: number; amount: number}[];
}

@Component({
  selector: 'erp-root',
  template: `
    <header><strong>MySuccess / ERP</strong><span>Demo / Tally offline</span></header>
    <main>
      <small>SALES &nbsp; / &nbsp; ABC INDUSTRIES</small>
      <h1>Quotation desk</h1>
      <p>Check prices and packing capacity using sample stock. Nothing is saved or sent.</p>
      <form (submit)="$event.preventDefault(); calculate(b.valueAsNumber, n.valueAsNumber)"
            (input)="quote = undefined; error = ''">
        <label>M10 bolts<input #b [readonly]="busy" type="number" required min="0" max="100000" value="1000"></label>
        <label>M12 nuts<input #n [readonly]="busy" type="number" required min="0" max="100000" value="500"></label>
        <button [disabled]="busy">{{busy ? 'Checking...' : 'Preview quotation'}}</button>
      </form>
      <div aria-live="polite">
        @if(error){<p role="alert">{{error}}</p>}
        @if(quote; as q){
          <section>
            <small>PACKING ESTIMATE</small>
            <table>
              <tr><th>Item</th><th>Qty</th><th>Can pack</th><th>Short</th><th>Value</th></tr>
              @for(line of q.lines; track line.sku){
                <tr><td>{{line.sku}}</td><td>{{line.ordered}}</td><td>{{line.canPack}}</td>
                <td [class.warn]="line.shortage > 0">{{line.shortage}}</td><td>{{money.format(line.amount)}}</td></tr>
              }
            </table>
            <p>Subtotal {{money.format(q.subtotal)}} / Sample tax (18%) {{money.format(q.tax)}}</p>
            <h2>Total {{money.format(q.total)}}</h2>
          </section>
        }
      </div>
    </main>`
})
class App {
  quote?: Quote;
  error = '';
  busy = false;
  money = new Intl.NumberFormat('en-IN', {style:'currency', currency:'INR'});

  async calculate(bolts: number, nuts: number) {
    if (this.busy) return;
    this.busy = true;
    this.quote = undefined;
    this.error = '';
    try {
      const origin = ['localhost', '127.0.0.1'].includes(location.hostname)
        ? '' : 'https://mysuccesserpapi-hegbf4ckhqd0h0bq.southindia-01.azurewebsites.net';
      const response = await fetch(origin + '/api/demo/quotation', {
        method: 'POST', headers: {'Content-Type': 'application/json'},
        body: JSON.stringify({bolts, nuts})
      });
      if (response.status === 400) this.error = 'Enter at least one unit.';
      else if (!response.ok) throw Error();
      else this.quote = await response.json();
    } catch {
      this.error = 'Could not load the quote. Check your connection and try again.';
    } finally { this.busy = false; }
  }
}
bootstrapApplication(App).catch(console.error);
