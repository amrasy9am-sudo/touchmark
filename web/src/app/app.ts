import { Component, HostListener, computed, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { Api, Any, Say, Session } from './core/api';
import { ROLE } from './core/format';
import { Talk } from './ui/bits';
import { Mark } from './ui/mark';
import { Guide } from './ui/guide';

const NAV: [string, string, string, string][] = [['Today', '/today', 'see_invoices', 't'], ['Invoices', '/invoices', 'see_invoices', 'i'], ['Approvals', '/approvals', 'approve', 'a'], ['Orders', '/orders', 'see_orders', 'o'], ['Goods in', '/goods', 'receive_goods', 'g'], ['Suppliers', '/suppliers', 'see_suppliers', 's'], ['Exports', '/exports', 'export', 'e'], ['Insight', '/insight', 'see_insight', 'n'], ['People', '/people', 'see_people', 'p'], ['Rules', '/rules', 'see_rules', 'r'], ['Audit trail', '/audit', 'see_audit', 'c'], ['Health', '/health', 'see_health', 'h']];

@Component({
  selector: 'app-root', imports: [RouterOutlet, RouterLink, Mark, Talk, Guide],
  template: `
  <a class="visually-hidden" href="#content">Skip to the page</a>
  @if (inside()) {
    <header class="top"><a class="lg" [routerLink]="s.home()"><tm-mark [dark]="true" [size]="31" />Touchmark</a>
      <nav aria-label="Main">@for (n of nav(); track n[0]) {<a [routerLink]="n[1]" [class.on]="url().startsWith(n[1])" [attr.aria-current]="url().startsWith(n[1]) ? 'page' : null">{{ n[0] }}@if (n[0] === 'Approvals' && s.me()!.approvals) {<i>{{ s.me()!.approvals }}</i>}</a>}</nav>
      <div class="sp">
        @if (s.me()!.demo) {<label class="who"><span class="visually-hidden">Act as</span><select [value]="s.me()!.id" (change)="become($event)">@for (p of s.me()!.people; track p.id) {<option [value]="p.id" [selected]="p.id === s.me()!.id">{{ p.name }}, {{ role[p.role].toLowerCase() }}</option>}</select></label>}
        <a class="ini" routerLink="/account" [attr.aria-label]="'Your account, ' + s.me()!.name" style="text-decoration:none">{{ s.me()!.initials }}</a></div></header>
    <main id="content" tabindex="-1" style="outline:0"><router-outlet /></main>
    @if (s.me()!.demo) {<tm-guide />}
  } @else {<router-outlet />}
  @if (api.waking()) {<div class="wake" role="status">The free server is waking up. This can take up to a minute.</div>}
  <dialog #keys><h2>Keyboard</h2><div style="display:grid;grid-template-columns:110px 1fr;gap:7px 14px;margin:12px 0 18px"><b>J, K</b><span>Next and previous row</span><b>Enter</b><span>Open the row, or accept a field</span><b>/</b><span>Search invoices</span>@for (n of nav(); track n[0]) {<b>G then {{ n[3].toUpperCase() }}</b><span>{{ n[0] }}</span>}</div><button class="bt p" (click)="keys.close()">Close</button></dialog>
  <tm-talk />`,
  styles: `.who select{background:#26307a;color:#fff;border-color:#5b68b4;min-height:36px;padding:5px 8px;max-width:240px}.who option{background:#fff;color:#12173a}.wake{position:fixed;inset:auto 0 0;background:#f2cc3d;padding:11px;text-align:center;font-weight:640;z-index:70}`,
})
export class App {
  api = inject(Api); s = inject(Session); router = inject(Router); say = inject(Say); role = ROLE; url = signal(''); private g = 0;
  inside = computed(() => !!this.s.me() && this.url() !== '/' && this.url() !== '');
  nav = computed(() => NAV.filter(n => this.s.me()?.can.includes(n[2])));
  constructor() { this.router.events.subscribe(e => { if (e instanceof NavigationEnd) { const before = this.url(); this.url.set(e.urlAfterRedirects.split('?')[0]); if (before && before !== this.url()) setTimeout(() => document.getElementById('content')?.focus({ preventScroll: true })); } }); }
  async become(e: Event) { const id = (e.target as HTMLSelectElement).value, p = this.s.me()!.people.find((x: Any) => x.id === id); try { await this.s.become(p.role); this.router.navigateByUrl(this.s.home()); } catch (x) { this.say.trouble(x); } }

  @HostListener('document:keydown', ['$event']) key(e: KeyboardEvent) {
    const t = e.target as HTMLElement; if (/INPUT|SELECT|TEXTAREA/.test(t.tagName) || e.ctrlKey || e.metaKey || e.altKey || !this.inside() || document.querySelector('dialog[open]')) return;
    if (Date.now() - this.g < 1200) { this.g = 0; const n = this.nav().find(x => x[3] === e.key.toLowerCase()); if (n) { this.router.navigateByUrl(n[1]); e.preventDefault(); } return; }
    if (e.key === 'g') { this.g = Date.now(); return; }
    if (e.key === '?') document.querySelector<HTMLDialogElement>('app-root > dialog')?.showModal();
    if (e.key === '/' && this.s.can('see_invoices')) { e.preventDefault(); this.router.navigateByUrl('/invoices').then(() => setTimeout(() => document.querySelector<HTMLInputElement>('input[type=search]')?.focus(), 60)); }
    if (e.key === 'j' || e.key === 'k') { const rows = [...document.querySelectorAll<HTMLElement>('main a.row')]; if (!rows.length) return; const at = rows.indexOf(document.activeElement as HTMLElement); rows[Math.min(rows.length - 1, Math.max(0, at + (e.key === 'j' ? 1 : -1)))].focus(); }
  }
}
