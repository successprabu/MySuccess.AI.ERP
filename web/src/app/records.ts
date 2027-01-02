import { Component, OnInit, computed, input, signal } from '@angular/core';
import { api, inr, ist } from './api';

export interface Field {
  key: string;
  label: string;
  type?: 'text' | 'email' | 'number' | 'password' | 'select' | 'checkbox';
  options?: string[];
  required?: boolean;
  money?: boolean;
}
export interface Page {
  title: string;
  path: string;
  fields: Field[];
  editable?: boolean; // records can be changed after creation
  writers: string[];
  readonly?: boolean;
}

type Row = Record<string, unknown>;

/** One list-and-form screen, shared by customers, products, users and Tally stock. */
@Component({
  selector: 'erp-records',
  template: `
    <h1>{{page().title}}</h1>
    @if(page().path==='/api/tally/stock'){
      <p>To link a stock item, open Tally sync → Products and stock → Review. An admin can select an existing ERP product or create one there.</p>
    }
    @if(page().path==='/api/products'){
      <p>Already in Tally? Use Tally sync → Products and stock to link or create the product and approve its price.</p>
    }
    @if(error()){<p role="alert">{{error()}}</p>}
    @if(canWrite()){
      <form class="panel row" #form (submit)="$event.preventDefault(); save(form)">
        @for(f of page().fields; track f.key){
          <label>{{f.label}}
            @if(f.type === 'select'){
              <select [name]="f.key">@for(o of f.options; track o){<option [selected]="value(f) === o">{{o}}</option>}</select>
            } @else if(f.type === 'checkbox'){
              <input [name]="f.key" type="checkbox" [checked]="editing() ? value(f) : true">
            } @else {
              <input [name]="f.key" [type]="f.type ?? 'text'" [required]="f.required" [value]="value(f) ?? ''" step="any">
            }
          </label>
        }
        <button [disabled]="busy()">{{editing() ? 'Save changes' : 'Add'}}</button>
        @if(editing()){<button type="button" class="secondary" (click)="editing.set(undefined); form.reset()">Cancel</button>}
      </form>
    }
    <section class="panel">
      <input type="search" aria-label="Filter list" placeholder="Filter..." (input)="filter.set($any($event.target).value)">
      <table>
        <tr>@for(f of columns(); track f.key){<th>{{f.label}}</th>}@if(canEdit()){<th></th>}</tr>
        @for(row of visible(); track $index){
          <tr>
            @for(f of columns(); track f.key){<td [class.warn]="(f.key==='quantity' && (row['quantity']==null || +$any(row['quantity'])<0)) || (f.key==='mapping' && row['mapping']!=='Linked')">{{show(row, f)}}</td>}
            @if(canEdit()){<td><button class="secondary" (click)="editing.set(row)">Edit</button></td>}
          </tr>
        } @empty {<tr><td [attr.colspan]="columns().length + 1">{{loading() ? 'Loading...' : 'Nothing to show.'}}</td></tr>}
      </table>
    </section>`
})
export class Records implements OnInit {
  page = input.required<Page>();
  roles = input.required<string[]>();
  rows = signal<Row[]>([]);
  filter = signal('');
  editing = signal<Row | undefined>(undefined);
  error = signal('');
  busy = signal(false);
  loading = signal(true);
  canWrite = computed(() => !this.page().readonly && this.page().writers.some(r => this.roles().includes(r)));
  canEdit = computed(() => this.canWrite() && !!this.page().editable);
  columns = computed(() => this.page().fields.filter(f => f.type !== 'password'));
  visible = computed(() => {
    const q = this.filter().toLowerCase();
    return this.rows().filter(r => Object.values(r).some(v => String(v).toLowerCase().includes(q)));
  });

  value = (f: Field) => this.editing()?.[f.key] as string | undefined;
  show(row: Row, f: Field) {
    const v = row[f.key];
    if (f.key === 'quantity' && v == null) return 'Unknown · Check Tally';
    if (f.type === 'checkbox') return v ? 'Yes' : 'No';
    if (f.money) return inr.format(v as number);
    if (f.key === 'syncedAtUtc') return ist(v as string);
    return v ?? '';
  }

  ngOnInit() { return this.load(); }

  async load() {
    try { this.rows.set(await api<Row[]>(this.page().path)); }
    catch (e) { this.error.set((e as Error).message); }
    finally { this.loading.set(false); }
  }

  async save(form: HTMLFormElement) {
    const body: Row = {};
    for (const f of this.page().fields) {
      const element = form.elements.namedItem(f.key) as HTMLInputElement;
      body[f.key] = f.type === 'checkbox' ? element.checked
        : f.type === 'number' ? element.valueAsNumber
        : element.value.trim() || null;
    }
    const id = this.editing()?.['id'];
    this.busy.set(true);
    this.error.set('');
    try {
      await api(id ? `${this.page().path}/${id}` : this.page().path, id ? 'PUT' : 'POST', body);
      this.editing.set(undefined);
      form.reset();
      await this.load();
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }
}
