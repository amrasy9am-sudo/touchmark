import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, Say, Session, loader } from '../core/api';
import { AgoPipe, CAUSE, DayPipe, RmPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-holds', imports: [RouterLink, Mark, TroubleBox, RmPipe, AgoPipe, DayPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>On hold</h1><span class="mu">{{ d.rows.length }} invoice{{ d.rows.length === 1 ? '' : 's' }}, RM {{ value() | rm }}</span></div>
  <div class="g"><section class="sh"><h2>Why they stopped</h2>@for (c of causes(); track c.k) {<button class="why" [class.on]="cause() === c.k" [attr.aria-pressed]="cause() === c.k" (click)="cause.set(cause() === c.k ? null : c.k)"><span class="rw jb"><span>{{ c.t }}</span><b>{{ c.n }}</b></span><span class="bar"><i style="background:#cb2d27" [style.width.%]="c.n / d.rows.length * 100"></i></span></button>} @empty {<p class="mu">Nothing has stopped.</p>}</section>
  <section class="sh"><div class="tb"><table><thead><tr><th>Mark</th><th>Invoice</th><th>What is wrong</th><th class="n">Difference (RM)</th><th>Owner</th><th class="hide">Age</th></tr></thead><tbody>
  @for (r of shown(); track r.id) {<tr><td><tm-mark [state]="r.mark" [size]="30" /></td><td><a class="row" [routerLink]="['/invoices', r.id, 'match']">{{ r.number }}</a><br><span class="mu">{{ r.supplier }}</span></td><td>{{ r.sentence }}@if (r.more) {<span class="mu"> And {{ r.more }} more.</span>}<br>@if (r.nextStep) {<span class="sm">Next: {{ r.nextStep }}@if (r.nextOn) {, by {{ r.nextOn | day }}}</span>}@if (s.can('edit_invoices')) {<button class="lk sm" (click)="step(r)">{{ r.nextStep ? 'Change' : 'Record a next step' }}</button>}</td><td class="n">{{ r.difference | rm }}</td><td>@if (s.can('edit_invoices')) {<select [attr.aria-label]="'Owner of ' + r.number" style="min-width:128px" (change)="give(r, $event)">@for (p of d.people; track p.id) {<option [value]="p.id" [selected]="p.id === r.ownerId">{{ p.name }}</option>}</select>} @else {{{ r.owner }}}</td><td class="hide nw">{{ r.openedAt | ago }}</td></tr>}
  @empty {<tr><td colspan="6"><div class="empty"><tm-mark [size]="54" /><div><b>Nothing on hold.</b><br><span class="mu">Every invoice received so far agrees with its order and goods.</span></div></div></td></tr>}</tbody></table></div></section></div>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `.g{display:grid;grid-template-columns:270px minmax(0,1fr);gap:16px;align-items:start}.why{display:block;width:100%;background:none;border:0;text-align:left;padding:7px 8px;margin:0 -8px 4px;cursor:pointer}.why.on,.why:hover{background:#fbe5e3}.bar{display:block;margin-top:4px}@media(max-width:1000px){.g{grid-template-columns:minmax(0,1fr)}}`,
})
export class Holds {
  api = inject(Api); s = inject(Session); say = inject(Say); l = loader(() => this.api.get('/exceptions'), 20000); cause = signal<string | null>(null);
  value = computed(() => this.l.data()!.rows.reduce((a: number, r: Any) => a + Number(r.total), 0));
  causes = computed(() => { const n: Record<string, number> = {}; for (const r of this.l.data()!.rows) n[r.cause] = (n[r.cause] ?? 0) + 1; return Object.entries(n).map(([k, v]) => ({ k, t: CAUSE[k] ?? k, n: v })).sort((a, b) => b.n - a.n); });
  shown = computed(() => this.l.data()!.rows.filter((r: Any) => !this.cause() || r.cause === this.cause()));
  async step(r: Any) { const a = await this.say.prompt({ title: 'What happens next?', text: r.number + ', ' + r.supplier, label: 'Next step', value: r.nextStep, choices: ['Waiting for a credit note', 'Asked the supplier to correct it', 'The store is checking'], action: 'Save the step' }); if (!a) return; try { await this.api.post(`/exceptions/${r.id}/next-step`, { text: a.text }); this.say.show('Next step saved'); this.l.load(); } catch (e) { this.say.trouble(e); } }
  async give(r: Any, e: Event) { try { await this.api.post(`/exceptions/${r.id}/assign`, { userId: (e.target as HTMLSelectElement).value }); this.say.show('Owner changed'); } catch (x) { this.say.trouble(x); } this.l.load(); }
}
