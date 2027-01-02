import {General} from './app/general';
import {logo} from './logo';
import {SavedData} from './app/saved-data';
import {ProductLinks} from './app/product-links';
import { Component, computed, effect, signal, untracked } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { api, setToken, token } from './app/api';
import { Finance } from './app/finance';
import { TallyPilot } from './app/tally-pilot';
import { Dashboard } from './app/dashboard';
import { Enquiries } from './app/enquiries';
import { Orders } from './app/orders';
import { Quotations } from './app/quotations';
import { QuotePreview } from './app/quote-preview';
import { Page, Records } from './app/records';

const pages: Record<string, Page> = {
  Customers: {title: 'Customers', path: '/api/customers', editable: true, writers: ['Admin', 'Sales'], fields: [
    {key: 'name', label: 'Name', required: true},
    {key: 'email', label: 'Email', type: 'email'},
    {key: 'phone', label: 'Phone'},
    {key: 'gstin', label: 'GSTIN'},
    {key: 'address', label: 'Billing address'},
    {key: 'isActive', label: 'Active', type: 'checkbox'}]},
  Products: {title: 'Products', path: '/api/products', editable: true, writers: ['Admin'], fields: [
    {key: 'sku', label: 'SKU', required: true},
    {key: 'name', label: 'Name', required: true},
    {key: 'unit', label: 'Unit', required: true},
    {key: 'price', label: 'Price (INR)', type: 'number', required: true, money: true},
    {key: 'isActive', label: 'Active', type: 'checkbox'}]},
  'Tally stock': {title: 'Tally stock (read-only)', path: '/api/tally/stock', readonly: true, writers: [], fields: [
    {key: 'name', label: 'Item'},
    {key: 'sku', label: 'ERP SKU'},
    {key: 'mapping', label: 'ERP link'},
    {key: 'quantity', label: 'Quantity'},
    {key: 'unit', label: 'Unit'},
    {key: 'syncedAtUtc', label: 'Synced (IST)'}]},
  Users: {title: 'Users', path: '/api/users', writers: ['Admin'], fields: [
    {key: 'email', label: 'Email', type: 'email', required: true},
    {key: 'password', label: 'Temporary password', type: 'password', required: true},
    {key: 'role', label: 'Role', type: 'select', options: ['Sales', 'Viewer', 'Admin']}]}
};

@Component({
  selector: 'erp-root',
  imports: [Orders,General,SavedData,ProductLinks,Finance, TallyPilot, Dashboard, Enquiries, Quotations, QuotePreview, Records],
  template: `
    <header>
      <strong class="brand"><img [src]="badge" width="38" height="42" alt=""> MySuccess <em>ERP</em></strong>
      @if(token()){
        @if(companies().length){
          <label class="company">Active company
            <select #company [disabled]="companies().length===1" (change)="switchCompany(company.value)">
              @for(c of companies(); track c.id){
                <option [value]="c.id" [selected]="c.id===activeCompany()">{{c.name}}</option>
              }
            </select>
          </label>
        }
        <span class="user">{{email()}} <b>{{roles().join(', ')}}</b></span>
        <button class="secondary" (click)="signOut()">Sign out</button>
      }
    </header>
    @if(!token()){
      <main class="narrow">
        @if(preview()){
          <erp-quote-preview />
          <button class="secondary" (click)="preview.set(false)">Back to sign in</button>
        } @else {
          <h1>{{setup() ? 'Create first administrator' : 'Sign in'}}</h1>
          @if (setup()) {
            <p>Use the one-time setup key from the ERP App Service. Choose a separate password with at least 10 characters, including uppercase, lowercase, a number and a symbol.</p>
          }
          @if(error()){<p role="alert">{{error()}}</p>}
          @if(notice()){<p role="status">{{notice()}}</p>}
          <form #form class="panel" (submit)="$event.preventDefault(); signIn(u.value, p.value, form)">
            <label>Email<input #u type="email" required autocomplete="username"></label>
            <label>Password<input #p type="password" required [attr.autocomplete]="setup() ? 'new-password' : 'current-password'"></label>
            @if(setup()){
              <label>Setup key<input name="key" type="password" required minlength="32" maxlength="1024" autocomplete="off"></label>
            }
            <button [disabled]="busy()">{{busy() ? 'Please wait...' : setup() ? 'Create administrator' : 'Sign in'}}</button>
          </form>
          @if(canSetup()){
            <button class="secondary" [disabled]="busy()" (click)="form.reset(); setup.set(!setup()); error.set('')">
              {{setup() ? 'Back to sign in' : 'Set up the first administrator'}}
            </button>
          }
          <button class="secondary" (click)="preview.set(true)">Try the quotation preview</button>
        }
      </main>
    } @else {
      <div class="shell">
        <nav aria-label="Main">
          @for(item of menu(); track item){
            <button [attr.aria-current]="item===current()?'page':null" [class.active]="item === current()" (click)="current.set(item)">{{item}}</button>
          }
        </nav>
        <main>
          @if(error()){<p role="alert">{{error()}}</p>}
          @if(roles().length){
            @if(['Products','Customers','Tally stock','Enquiries','Quotations'].includes(current())){
              <erp-saved-data />
            }
            @switch(current()){
              @case('Dashboard'){<erp-dashboard />}
              @case('Enquiries'){<erp-enquiries [roles]="roles()" (navigate)="reviewPrices($event)" />}
              @case('Orders'){<erp-orders [admin]="roles().includes('Admin')" />}
              @case('Quotations'){<erp-quotations [roles]="roles()" />}
              @case('Customers'){<erp-records [page]="pages['Customers']" [roles]="roles()" />}
              @case('Products'){<erp-records [page]="pages['Products']" [roles]="roles()" />}
              @case('Tally stock'){<erp-records [page]="pages['Tally stock']" [roles]="roles()" />}
              @case('Tally finance'){<erp-finance />}
              @case('Product mapping'){@if(roles().includes('Admin')){<section class="panel"><erp-links /></section>}}
              @case('Tally sync'){<erp-tally-pilot />}
              @case('General'){@if(roles().includes('Admin')){<erp-general />}}
              @case('Users'){<erp-records [page]="pages['Users']" [roles]="roles()" />}
            }
          }
        </main>
      </div>
    }`
})
class App {
  pages = pages;
  token = token;
  companies = signal<{id:string; name:string}[]>([]);
  activeCompany = signal('');
  switchCompany(id:string) {
    if (!this.companies().some(c => c.id === id)) return;
    sessionStorage.setItem('erp-company', id);
    location.reload();
  }
  email = signal('');
  roles = signal<string[]>([]);
  current = signal('Dashboard');
  reviewPrices(page:string){
    if(this.roles().includes('Admin') && ['Products','Tally sync'].includes(page) &&
      confirm('Open '+page+'? Unsaved review edits will be lost. The original email stays in the inbox.')) this.current.set(page);
  }
  preview = signal(false);
  error = signal('');
  busy = signal(false);
  canSetup = signal(false);
  setup = signal(false);
  notice = signal('');
  badge = logo;
  menu = computed(() => ['Dashboard', 'Enquiries', 'Quotations', ...(this.roles().some(r=>r==='Admin'||r==='Sales')?['Orders']:[]), 'Customers', 'Products', 'Tally stock',
    ...(this.roles().includes('Admin') ? ['Product mapping', 'Tally sync', 'Tally finance', 'General', 'Users'] : [])]);

  constructor() {
    if (!token()) {
      api<{setupAvailable: boolean}>('/health/ready')
        .then(r => this.canSetup.set(r.setupAvailable))
        .catch(() => this.notice.set('The ERP database is not ready. Please contact your administrator.'));
    }
    effect(() => {
      if (token()) untracked(() => this.loadMe());
      else { this.companies.set([]); this.roles.set([]); this.current.set('Dashboard'); }
    });
  }

  async loadMe() {
    try {
      const me = await api<{email: string; roles: string[]}>('/api/auth/me');
      const scope = await api<{active:string; companies:{id:string; name:string}[]}>('/api/auth/companies');
      this.activeCompany.set(scope.active);
      this.companies.set(scope.companies);
      this.email.set(me.email);
      this.roles.set(me.roles);
      this.error.set('');
    } catch (e) { this.error.set((e as Error).message); }
  }

  async signIn(email: string, password: string, form: HTMLFormElement) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      if (this.setup()) {
        const key = new FormData(form).get('key');
        await api('/api/auth/setup', 'POST', {email, password, key});
        form.reset();
        this.setup.set(false);
        this.canSetup.set(false);
        this.notice.set('Administrator created. Remove ERP_BOOTSTRAP_KEY in Azure, then sign in.');
        return;
      }
      const result = await api<{accessToken: string}>('/api/auth/login', 'POST', {email, password});
      setToken(result.accessToken);
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }

  signOut() { setToken(''); this.error.set(''); }
}
bootstrapApplication(App).catch(console.error);
