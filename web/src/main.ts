import { Component, computed, effect, signal, untracked } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { api, setToken, token } from './app/api';
import { Dashboard } from './app/dashboard';
import { Enquiries } from './app/enquiries';
import { QuotePreview } from './app/quote-preview';
import { Page, Records } from './app/records';

const pages: Record<string, Page> = {
  Customers: {title: 'Customers', path: '/api/customers', editable: true, writers: ['Admin', 'Sales'], fields: [
    {key: 'name', label: 'Name', required: true},
    {key: 'email', label: 'Email', type: 'email'},
    {key: 'phone', label: 'Phone'},
    {key: 'gstin', label: 'GSTIN'},
    {key: 'isActive', label: 'Active', type: 'checkbox'}]},
  Products: {title: 'Products', path: '/api/products', editable: true, writers: ['Admin'], fields: [
    {key: 'sku', label: 'SKU', required: true},
    {key: 'name', label: 'Name', required: true},
    {key: 'unit', label: 'Unit', required: true},
    {key: 'price', label: 'Price (INR)', type: 'number', required: true, money: true},
    {key: 'isActive', label: 'Active', type: 'checkbox'}]},
  'Tally stock': {title: 'Tally stock (read-only)', path: '/api/tally/stock', readonly: true, writers: [], fields: [
    {key: 'name', label: 'Item'},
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
  imports: [Dashboard, Enquiries, QuotePreview, Records],
  template: `
    <header>
      <strong>MySuccess / ERP</strong>
      @if(token()){
        <span>{{email()}} ({{roles().join(', ')}})</span>
        <button class="secondary" (click)="signOut()">Sign out</button>
      }
    </header>
    @if(!token()){
      <main class="narrow">
        @if(preview()){
          <erp-quote-preview />
          <button class="secondary" (click)="preview.set(false)">Back to sign in</button>
        } @else {
          <h1>Sign in</h1>
          @if(error()){<p role="alert">{{error()}}</p>}
          <form class="panel" (submit)="$event.preventDefault(); signIn(u.value, p.value)">
            <label>Email<input #u type="email" required autocomplete="username"></label>
            <label>Password<input #p type="password" required autocomplete="current-password"></label>
            <button [disabled]="busy()">{{busy() ? 'Signing in...' : 'Sign in'}}</button>
          </form>
          <button class="secondary" (click)="preview.set(true)">Try the quotation preview</button>
        }
      </main>
    } @else {
      <div class="shell">
        <nav aria-label="Main">
          @for(item of menu(); track item){
            <button [class.active]="item === current()" (click)="current.set(item)">{{item}}</button>
          }
        </nav>
        <main>
          @if(error()){<p role="alert">{{error()}}</p>}
          @if(roles().length){
            @switch(current()){
              @case('Dashboard'){<erp-dashboard />}
              @case('Enquiries'){<erp-enquiries [roles]="roles()" />}
              @case('Quote preview'){<erp-quote-preview />}
              @case('Customers'){<erp-records [page]="pages['Customers']" [roles]="roles()" />}
              @case('Products'){<erp-records [page]="pages['Products']" [roles]="roles()" />}
              @case('Tally stock'){<erp-records [page]="pages['Tally stock']" [roles]="roles()" />}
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
  email = signal('');
  roles = signal<string[]>([]);
  current = signal('Dashboard');
  preview = signal(false);
  error = signal('');
  busy = signal(false);
  menu = computed(() => ['Dashboard', 'Enquiries', 'Customers', 'Products', 'Tally stock', 'Quote preview',
    ...(this.roles().includes('Admin') ? ['Users'] : [])]);

  constructor() {
    effect(() => {
      if (token()) untracked(() => this.loadMe());
      else { this.roles.set([]); this.current.set('Dashboard'); }
    });
  }

  async loadMe() {
    try {
      const me = await api<{email: string; roles: string[]}>('/api/auth/me');
      this.email.set(me.email);
      this.roles.set(me.roles);
      this.error.set('');
    } catch (e) { this.error.set((e as Error).message); }
  }

  async signIn(email: string, password: string) {
    this.busy.set(true);
    this.error.set('');
    try {
      const result = await api<{accessToken: string}>('/api/auth/login', 'POST', {email, password});
      setToken(result.accessToken);
    } catch (e) { this.error.set((e as Error).message); }
    finally { this.busy.set(false); }
  }

  signOut() { setToken(''); this.error.set(''); }
}
bootstrapApplication(App).catch(console.error);
