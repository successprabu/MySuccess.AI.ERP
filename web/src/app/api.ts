import { signal } from '@angular/core';

const origin = ['localhost', '127.0.0.1'].includes(location.hostname)
  ? '' : 'https://mysuccesserpapi-hegbf4ckhqd0h0bq.southindia-01.azurewebsites.net';

// The token lives only for this browser tab.
const activeCompany = sessionStorage.getItem('erp-company');
export const token = signal(sessionStorage.getItem('erp-token') ?? '');
export function setToken(value: string) {
  token.set(value);
  if (value) sessionStorage.setItem('erp-token', value);
  else {
    sessionStorage.removeItem('erp-token');
    sessionStorage.removeItem('erp-company');
  }
}

export async function api<T = void>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const headers: Record<string, string> = {};
  if (body) headers['Content-Type'] = body instanceof File ? 'application/pdf' : 'application/json';
  if (token()) headers['Authorization'] = `Bearer ${token()}`;
  if (token() && activeCompany && sessionStorage.getItem('erp-company') === activeCompany)
    headers['X-Erp-Company'] = activeCompany;
  let response: Response;
  try {
    response = await fetch(origin + path, {method, headers, body: body instanceof File ? body : body ? JSON.stringify(body) : undefined});
  } catch {
    throw Error('Could not reach the server. Check your connection and try again.');
  }
  if (response.status === 401) {
    if (path === '/api/auth/login') throw Error('Wrong email or password, or the account is temporarily locked.');
    setToken('');
    throw Error('Your session ended. Sign in again.');
  }
  if (!response.ok) {
    if (path === '/api/auth/setup' && response.status === 403)
      throw Error('Invalid or disabled setup key.');
    const problem = await response.json().catch(() => ({}));
    const fields = Object.values(problem.errors ?? {}).flat().join(' ');
    throw Error(fields || problem.error || problem.detail ||
      (response.status === 403 ? 'Your role does not allow this.' : `Request failed (${response.status}).`));
  }
  if (response.headers.get('Content-Type')?.startsWith('application/pdf')) return await response.blob() as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const inr = new Intl.NumberFormat('en-IN', {style: 'currency', currency: 'INR'});
export const ist = (utc: string) => new Intl.DateTimeFormat('en-IN', {
  timeZone: 'Asia/Kolkata', dateStyle: 'medium', timeStyle: 'short'
}).format(new Date(/Z|\+\d\d:\d\d$/.test(utc) ? utc : utc + 'Z'));
export const day = (date: string) => new Intl.DateTimeFormat('en-IN', {timeZone: 'UTC', dateStyle: 'medium'})
  .format(new Date(date));
