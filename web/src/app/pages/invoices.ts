import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Api, Any, Session, Trouble } from '../core/api';
import { DayPipe, RmPipe } from '../core/format';
import { StateTag, TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-invoices', imports: [RouterLink, Mark, StateTag, TroubleBox, RmPipe, DayPipe],
  template: `<div class="hd"><h1>Invoices</h1>@if (data(); as d) {<span class="mu">{{ d.counts.all }} in all, {{ d.counts.receivedThisMonth }} received this month</span>}<div class="ac"><a class="bt" routerLink="/invoices/on-hold">On hold by cause</a>@if (s.can('edit_invoices')) {<a class="bt p" routerLink="/invoices/add">Add invoices</a>}</div></div>
  @if (data(); as d) {<div class="rw wrap jb" style="margin-bottom:12px"><div class="rw wrap" style="gap:8px" role="group" aria-label="State">@for (f of filters(); track f.k) {<button class="tg {{ f.c }}" [class.on]="(state() || 'all') === f.k" [attr.aria-pressed]="(state() || 'all') === f.k" (click)="go({ state: f.k === 'all' ? null : f.k })">{{ f.t }} {{ f.n }}</button>}</div>
    <input type="search" style="width:290px" placeholder="Number, supplier, order or amount" aria-label="Search invoices" [value]="q() ?? ''" (input)="search($event)"></div>
  <section class="sh"><div class="tb"><table><thead><tr><th>Mark</th><th>Invoice</th><th>Supplier</th><th class="hide">Order</th><th class="hide">Dated</th><th class="n">Value (RM)</th><th>Where it is</th></tr></thead><tbody>
    @for (r of rows(); track r.id) {<tr class="go" (click)="router.navigate(['/invoices', r.id])"><td><tm-mark [state]="r.mark" [size]="27" /></td><td><a class="row" [routerLink]="['/invoices', r.id]" (click)="$event.stopPropagation()">{{ r.number }}</a></td><td>{{ r.supplier ?? 'Not known yet' }}</td><td class="hide">{{ r.orderNumber ?? 'None' }}</td><td class="hide nw">{{ r.invoiceDate | day }}</td><td class="n">{{ r.total | rm }}</td><td><tm-state [of]="r.state" /></td></tr>}
    @empty {<tr><td colspan="7"><div class="empty"><tm-mark state="000000" [size]="54" /><div><b>No invoices here.</b><br><span class="mu">{{ q() ? 'Nothing matches “' + q() + '”.' : 'None are in this state.' }}</span> <button class="lk" (click)="go({ state: null, q: null })">Show all</button></div></div></td></tr>}</tbody></table></div>
    <div class="rw jb mu" style="padding-top:13px"><span>Showing {{ rows().length }}</span>@if (more()) {<button class="bt s" (click)="next()">Show 25 more</button>}<span class="hide">J and K move, Enter opens, ? lists the keys</span></div></section>
  } @else {<tm-trouble [error]="error()" (again)="load()" />}`,
})
export class Invoices {
  api = inject(Api); s = inject(Session); router = inject(Router); state = input<string>(); q = input<string>();
  data = signal<Any>(null); rows = signal<Any[]>([]); more = signal(false); error = signal<Trouble | null>(null); private t = 0; private turn = 0;
  constructor() { effect(() => { this.state(); this.q(); untracked(() => this.load()); }); }
  filters = computed(() => { const c = this.data()!.counts; return [{ k: 'all', t: 'All', n: c.all, c: 'b' }, { k: 'needs_reading', t: 'Need reading', n: c.needsReading, c: 'y' }, { k: 'on_hold', t: 'On hold', n: c.onHold, c: 'r' }, { k: 'waiting_approval', t: 'For approval', n: c.waitingApproval, c: 'b' }, { k: 'approved', t: 'Ready to export', n: c.approved, c: 'g' }, { k: 'exported', t: 'Exported', n: c.exported, c: 'k' }, { k: 'rejected', t: 'Rejected', n: c.rejected, c: 'k' }]; });
  private path(before?: string) { return '/invoices?' + new URLSearchParams({ ...(this.state() ? { state: this.state()! } : {}), ...(this.q() ? { q: this.q()! } : {}), ...(before ? { before } : {}) }); }
  async load() { const n = ++this.turn; try { const d = await this.api.get(this.path()); if (n !== this.turn) return; this.data.set(d); this.rows.set(d.rows); this.more.set(d.more); } catch (e) { this.error.set(e as Trouble); } }
  async next() { const d = await this.api.get(this.path(this.rows().at(-1).receivedAt)); this.rows.update(r => [...r, ...d.rows]); this.more.set(d.more); }
  go(q: Any) { this.router.navigate([], { queryParams: q, queryParamsHandling: 'merge', replaceUrl: true }); }
  search(e: Event) { clearTimeout(this.t); const v = (e.target as HTMLInputElement).value; this.t = window.setTimeout(() => this.go({ q: v || null }), 250); }
}
