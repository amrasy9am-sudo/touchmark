import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, Say, Session, loader } from '../core/api';
import { AgoPipe, DayPipe, RmPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-today', imports: [RouterLink, Mark, TroubleBox, RmPipe, DayPipe, AgoPipe],
  template: `@if (l.data(); as d) {
  <div class="hd"><h1>{{ hello() }}, {{ first() }}</h1><span class="mu">{{ now | day: 'long' }}. @if (d.start.length) {{{ d.start.length }} waiting for you.} @else {Nothing is waiting for you.}</span><div class="ac">@if (s.can('edit_invoices')) {<a class="bt p" routerLink="/invoices/add">Add invoices</a>}</div></div>
  <div class="five">@for (c of cards(); track c.label) {<a [routerLink]="c.to" [queryParams]="c.q" [style.border-color]="c.color"><span class="big">{{ c.n }}</span><b>{{ c.label }}</b><span class="mu sm">{{ c.note }}</span></a>}</div>
  <div class="split" style="margin-top:16px"><div class="col">
    @for (q of d.questions; track q.id) {<div class="nt y rw jb wrap"><span><b>{{ q.name }} asks about {{ q.number }}.</b> “{{ q.question }}”</span><button class="bt s" (click)="answer(q)">Answer</button></div>}
    <section class="sh"><h2>Start here</h2><div class="tb"><table><thead><tr><th>Mark</th><th>What to do</th><th class="hide">Supplier</th><th class="n">Value (RM)</th><th class="hide">Waiting</th></tr></thead><tbody>
    @for (r of d.start; track r.id) {<tr><td><tm-mark [state]="r.mark" [size]="36" /></td><td><a class="row" [routerLink]="link(r)">{{ r.sentence ?? 'Confirm the fields the reader was unsure of' }}</a><br><span class="mu">{{ r.number }}. {{ step(r) }}</span></td><td class="hide">{{ r.supplier }}</td><td class="n">{{ r.total | rm }}</td><td class="hide nw">{{ r.receivedAt | ago }}</td></tr>}
    @empty {<tr><td colspan="5"><div class="empty"><tm-mark [size]="54" /><div><b>Every invoice agrees with its order and goods.</b><br><span class="mu">New ones appear here when they need a person.</span></div></div></td></tr>}</tbody></table></div></section></div>
  <div class="col"><section class="sh"><h2>Due for payment</h2>@for (b of due(); track b.t) {<div class="rw jb"><span>{{ b.t }}</span><b>RM {{ b.v | rm }}</b></div><div class="bar" style="margin:5px 0 13px"><i [style.width.%]="b.w"></i></div>}</section>
    <section class="sh"><h2>Lately</h2>@for (e of d.events; track $index) {<p style="margin-bottom:10px"><a [routerLink]="['/invoices', e.id]" style="color:inherit"><b>{{ e.number }}</b></a> {{ e.title.toLowerCase() }}. <span class="mu">{{ e.actor === 'System' ? '' : e.actor + ', ' }}{{ e.at | ago }}{{ (e.at | ago) === 'just now' ? '' : ' ago' }}</span></p>}</section></div></div>
  } @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `.five{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:12px}.five a{background:#fff;border-left:8px solid;padding:13px 15px;color:inherit;text-decoration:none;display:flex;flex-direction:column}.five a:hover b{text-decoration:underline}@media(max-width:900px){.five{grid-template-columns:repeat(2,minmax(0,1fr))}}`,
})
export class Today {
  api = inject(Api); s = inject(Session); say = inject(Say); l = loader(() => this.api.get('/today'), 15000); now = new Date().toISOString();
  first = computed(() => { const n = (this.s.me()?.name ?? '').split(' '); return n[0] === 'Tan' ? 'Mei Ling' : n[0]; });
  hello() { const h = Number(new Intl.DateTimeFormat('en-GB', { hour: 'numeric', hour12: false, timeZone: 'Asia/Kuala_Lumpur' }).format(new Date())); return h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'; }
  cards = computed(() => { const c = this.l.data()!.counts, rm = (v: string) => new RmPipe().transform(v); return [{ n: c.needsReading, label: 'Need reading', note: 'A person confirms the page', color: '#f2cc3d', to: '/invoices', q: { state: 'needs_reading' } }, { n: c.onHold, label: 'On hold', note: `RM ${rm(c.heldValue)} held back`, color: '#cb2d27', to: '/invoices/on-hold', q: null }, { n: c.waitingApproval, label: 'With approvers', note: 'All five checks passed', color: '#9cc4e8', to: '/invoices', q: { state: 'waiting_approval' } }, { n: c.approved, label: 'Ready to export', note: `RM ${rm(c.readyValue)}`, color: '#0f7a57', to: this.s.can('export') ? '/exports' : '/invoices', q: this.s.can('export') ? null : { state: 'approved' } }, { n: c.exportedThisMonth, label: 'Exported this month', note: `${c.receivedThisMonth} received`, color: '#c3cace', to: '/invoices', q: { state: 'exported' } }]; });
  due = computed(() => { const d = this.l.data()!.due, v = [Number(d.week), Number(d.fortnight), Number(d.month)], m = Math.max(...v, 1); return ['Next 7 days', '8 to 14 days', '15 to 30 days'].map((t, i) => ({ t, v: v[i], w: v[i] / m * 100 })); });
  link(r: Any) { return r.state === 'needs_reading' ? (this.s.can('edit_invoices') ? ['/invoices', r.id, 'read'] : ['/invoices', r.id]) : ['/invoices', r.id, 'match']; }
  step(r: Any) { return ({ quantity_high: 'Ask for a credit note, or wait for the missing goods', price_high: 'Ask for a corrected invoice', bank_changed: 'Call the supplier on the number we already hold', certain_copy: 'Compare the two, then reject the copy', possible_copy: 'Compare the two and decide', no_order_number: 'Link it to an order', sums_wrong: 'Correct a misread, or ask for a new invoice', goods_not_received: 'Ask the store', item_not_on_order: 'Match the item to an order line' } as Record<string, string>)[r.cause] ?? 'Press Enter on each doubtful field'; }
  async answer(q: Any) { const a = await this.say.prompt({ title: `Answer ${q.name}`, text: q.question, label: 'Your answer', action: 'Send the answer' }); if (!a) return; try { await this.api.post(`/questions/${q.id}/answer`, { answer: a.text }); this.say.show('Answer sent'); this.l.load(); } catch (e) { this.say.trouble(e); } }
}
