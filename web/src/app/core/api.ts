import { Injectable, inject, signal, computed, DestroyRef, effect } from '@angular/core';
import { Router } from '@angular/router';

/* eslint-disable @typescript-eslint/no-explicit-any */
export type Any = any;
export class Trouble extends Error { constructor(message: string, readonly detail: string | null, readonly code: string, readonly status: number, readonly reference?: string) { super(message); } }

@Injectable({ providedIn: 'root' })
export class Api {
  readonly waking = signal(false);
  async call<T = Any>(method: string, path: string, body?: unknown): Promise<T> {
    let r: Response; const slow = setTimeout(() => this.waking.set(true), 6000);
    try {
      r = await fetch('/api/v1' + path, { method, credentials: 'same-origin', headers: { 'X-Touchmark': '1', ...(body instanceof FormData || body === undefined ? {} : { 'Content-Type': 'application/json' }) }, body: body instanceof FormData ? body : body === undefined ? (method === 'GET' ? undefined : '{}') : JSON.stringify(body), ...(method !== 'GET' && body === undefined ? { headers: { 'X-Touchmark': '1', 'Content-Type': 'application/json' } } : {}) });
    } catch { throw new Trouble('The connection was lost. Nothing was changed.', null, 'OFFLINE', 0); }
    finally { clearTimeout(slow); this.waking.set(false); }
    const text = await r.text(); let data: Any = null; try { data = text ? JSON.parse(text) : null; } catch { /* a proxy page, not our answer */ }
    if (!r.ok) throw new Trouble(data?.title ?? 'The server did not answer. Please try again.', data?.detail ?? null, data?.code ?? 'NO_ANSWER', r.status, data?.reference);
    return data as T;
  }
  get<T = Any>(path: string) { return this.call<T>('GET', path); }
  post<T = Any>(path: string, body?: unknown) { return this.call<T>('POST', path, body); }
}

@Injectable({ providedIn: 'root' })
export class Session {
  private api = inject(Api); private router = inject(Router);
  readonly me = signal<Any | null>(null);
  readonly role = computed(() => this.me()?.role as string | undefined);
  can(p: string) { return !!this.me()?.can.includes(p); }
  async load() { try { this.me.set(await this.api.get('/me')); } catch (e) { if (e instanceof Trouble && e.status === 401) this.me.set(null); else throw e; } return this.me(); }
  async start(role: string) { await this.api.post('/demo/start', { role }); await this.load(); }
  async become(role: string) { const p = this.me()?.people.find((x: Any) => x.role === role); if (!p || p.id === this.me()?.id) return; await this.api.post('/demo/become', { userId: p.id }); await this.load(); }
  home() { return { storekeeper: '/goods', finance_manager: '/approvals', finance_director: '/approvals', managing_director: '/approvals', administrator: '/people', auditor: '/audit' }[this.role() ?? ''] ?? '/today'; }
  async signOut() { await this.api.post('/auth/sign-out').catch(() => null); this.me.set(null); this.router.navigateByUrl('/'); }
}

/** Messages at the foot of the page, and the one dialog that asks for a reason. */
@Injectable({ providedIn: 'root' })
export class Say {
  readonly toast = signal<{ text: string; detail?: string | null; bad?: boolean; undo?: () => void } | null>(null); private timer = 0;
  readonly ask = signal<Any | null>(null);
  show(text: string, o: { detail?: string | null; bad?: boolean; undo?: () => void; ms?: number } = {}) { clearTimeout(this.timer); this.toast.set({ text, ...o }); this.timer = window.setTimeout(() => this.toast.set(null), o.ms ?? (o.bad ? 9000 : 5000)); }
  trouble(e: unknown) { const t = e as Trouble; this.show(t.message ?? 'Something unexpected happened.', { detail: t.detail ?? (t.reference && t.status === 500 ? 'Reference ' + t.reference : null), bad: true }); }
  /** Opens the dialog and gives back what was typed, or null when it was closed. */
  prompt(o: { title: string; text?: string; label: string; value?: string; choices?: string[]; action: string; danger?: boolean; second?: { label: string; value?: string } }): Promise<{ text: string; second?: string } | null> { return new Promise(done => this.ask.set({ ...o, done })); }
}

/** Loads something, keeps it fresh, and remembers trouble in words. */
export function loader<T = Any>(fetcher: () => Promise<T>, every = 0) {
  const data = signal<T | null>(null), error = signal<Trouble | null>(null), router = inject(Router), session = inject(Session); let timer = 0, gone = false, turn = 0;
  const load = async (): Promise<void> => {
    const mine = ++turn;
    try { const d = await fetcher(); if (mine !== turn) return; data.set(d); error.set(null); }
    catch (e) { if (mine !== turn) return; const t = e as Trouble; if (t.status === 401) { session.me.set(null); router.navigateByUrl('/'); } else if (!data()) error.set(t); }
    clearTimeout(timer); if (every && !gone) timer = window.setTimeout(() => document.hidden ? (timer = window.setTimeout(load, every)) : load(), every);
  };
  inject(DestroyRef).onDestroy(() => { gone = true; clearTimeout(timer); });
  // In an effect, so that the first load waits for the page's inputs and a new record number loads again.
  effect(() => { load(); });
  return { data, error, load };
}
