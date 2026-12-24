import { Component, inject, signal } from '@angular/core';
import { Api, Any, Say, Session, loader } from '../core/api';
import { DayPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';
@Component({
  selector: 'tm-audit', imports: [Mark, TroubleBox, DayPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Audit trail</h1><span class="mu">{{ d.total }} entries, each sealed to the one before it</span><div class="ac">@if (s.me()?.demo) {@if (verdict()?.whole === false) {<button class="bt" (click)="mend()">Put the entry back</button>} @else {<button class="bt r" (click)="cheat()">Cheat: change the database</button>}}<a class="bt" href="/api/v1/audit/export" download>Export for auditor</a><button class="bt p" (click)="verify()">Verify the chain</button></div></div>
  @if (verdict(); as v) {<div class="nt {{ v.whole ? 'g' : 'r' }} rw" style="margin-bottom:16px" role="status"><tm-mark [state]="v.whole ? '111111' : 'xxxxxx'" [size]="42" /><div><b>{{ v.whole ? 'The chain is whole.' : 'The chain is broken at entry ' + v.firstBad + '.' }}</b> {{ v.sentence }}</div></div>} @else if (changed()) {<div class="nt y" style="margin-bottom:16px"><b>Entry {{ changed() }} was changed directly in the database.</b> The page looks normal, and the amount is wrong. Now verify the chain.</div>}
  <section class="sh"><input type="search" placeholder="Person, action or record" aria-label="Search the trail" style="max-width:320px;margin-bottom:8px" (input)="search($event)"><div class="tb"><table><thead><tr><th>Entry</th><th>When</th><th>Who</th><th>Did what</th><th>To</th><th class="hide">Seal</th></tr></thead><tbody>@for (r of d.rows; track r.sequence) {<tr [class.bad]="verdict()?.firstBad === r.sequence" class="go" (click)="open.set(open() === r.sequence ? 0 : r.sequence)"><td><b>{{ r.sequence }}</b></td><td class="nw">{{ r.at | day: 'exact' }}</td><td>{{ r.actor }}</td><td>{{ r.action }}</td><td>{{ r.record }}</td><td class="hide nw">{{ r.seal.slice(0, 4) }}…{{ r.seal.slice(-4) }}</td></tr>@if (open() === r.sequence) {<tr><td colspan="6" style="background:#f5f7f7;overflow-wrap:anywhere"><b>Detail</b> {{ r.detail }}<br><b>Seal</b> {{ r.seal }}<br><b>Holds the seal before it</b> {{ r.previous }}</td></tr>}}</tbody></table></div></section>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `tr.bad td{background:#fbe5e3!important}`,
})
export class Audit {
  api = inject(Api); s = inject(Session); say = inject(Say); q = ''; open = signal(0); verdict = signal<Any>(null); changed = signal(0); l = loader(() => this.api.get('/audit?q=' + encodeURIComponent(this.q))); private t = 0;
  search(e: Event) { clearTimeout(this.t); this.q = (e.target as HTMLInputElement).value; this.t = window.setTimeout(() => this.l.load(), 250); }
  async verify() { try { this.verdict.set(await this.api.post('/audit/verify')); } catch (e) { this.say.trouble(e); } }
  async cheat() { try { this.changed.set((await this.api.post('/demo/tamper')).sequence); this.verdict.set(null); this.l.load(); } catch (e) { this.say.trouble(e); } }
  async mend() { try { await this.api.post('/demo/untamper'); this.changed.set(0); this.l.load(); await this.verify(); } catch (e) { this.say.trouble(e); } }
}
