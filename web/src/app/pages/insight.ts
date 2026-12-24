import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, loader } from '../core/api';
import { DayPipe, RmPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';

@Component({
  selector: 'tm-insight', imports: [RouterLink, TroubleBox, RmPipe, DayPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Insight</h1><span class="mu">The last twelve months, invented for the demo</span><div class="ac"><a class="bt" routerLink="/insight/accuracy">How well we read</a></div></div>
  <div class="split"><div class="col"><section class="sh"><h2>Invoices that needed no one until approval</h2><svg viewBox="0 0 700 262" role="img" [attr.aria-label]="'Share by month, now ' + last().v + ' percent'">@for (g of [0, 25, 50, 75, 100]; track g) {<line x1="46" x2="690" [attr.y1]="y(g)" [attr.y2]="y(g)" stroke="#dce2e4" /><text x="38" [attr.y]="y(g) + 4" text-anchor="end">{{ g }}%</text>}<polyline [attr.points]="line()" fill="none" stroke="#2536A0" stroke-width="4" />@for (p of points(); track p.m) {<circle [attr.cx]="p.x" [attr.cy]="p.y" r="4.5" fill="#2536A0"><title>{{ p.m | day: 'month' }}: {{ p.v }}% of {{ p.n }}</title></circle><text [attr.x]="p.x" y="254" text-anchor="middle">{{ p.m | day: 'month' }}</text>}<text [attr.x]="last().x" [attr.y]="last().y + 34" text-anchor="end" class="b">{{ last().v }}%</text></svg><p class="mu">This month is counted so far.</p></section>
  <section class="sh"><h2>Overcharges stopped before payment</h2><div class="rw wrap jb" style="gap:18px"><div><div class="big">RM {{ saved() | rm }}</div><span class="mu">from {{ count() }} invoices, each settled by a credit note or a rejection</span></div><div style="min-width:260px">@for (x of d.savings; track x.cause) {<div class="rw jb"><span>{{ x.cause }}</span><b>{{ x.amount | rm }}</b></div><div class="bar" style="margin:3px 0 9px"><i style="background:#cb2d27" [style.width.%]="+x.amount / +d.savings[0].amount * 100"></i></div>}</div></div></section></div>
  <section class="sh"><h2>Days from arrival to approval</h2><table><thead><tr><th></th><th class="n">Middle</th><th class="n">Slowest tenth</th></tr></thead><tbody>@for (t of d.time; track t.month) {<tr><td>{{ t.month | day: 'month' }}</td><td class="n">{{ +t.middle }}</td><td class="n">{{ +t.slowest }}</td></tr>}</tbody></table><p class="mu" style="margin-top:13px">The middle, not the average, because one lost invoice should not hide a good month.</p></section></div>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `svg{width:100%;display:block}text{font:14px SC;fill:#515c74}.b{font:800 26px SX;fill:#12173a}`,
})
export class Insight {
  api = inject(Api); l = loader(() => this.api.get('/insight')); y = (v: number) => 230 - v * 2.12;
  points = computed(() => { const f = this.l.data()!.flow; return f.map((p: Any, i: number) => ({ m: p.month, v: Math.round(Number(p.untouched)), n: p.invoices, x: 66 + i * 610 / Math.max(1, f.length - 1), y: this.y(Number(p.untouched)) })); }); line = computed(() => this.points().map((p: Any) => `${p.x},${p.y}`).join(' ')); last = computed(() => this.points().at(-1));
  saved = computed(() => this.l.data()!.savings.reduce((a: number, x: Any) => a + Number(x.amount), 0)); count = computed(() => this.l.data()!.savings.reduce((a: number, x: Any) => a + Number(x.invoices), 0));
}
