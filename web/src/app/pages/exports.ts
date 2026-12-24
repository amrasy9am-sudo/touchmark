import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, Say, loader } from '../core/api';
import { DayPipe, RmPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-exports', imports: [RouterLink, Mark, TroubleBox, RmPipe, DayPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Exports</h1><span class="mu">{{ ready().length }} ready, RM {{ sum() | rm }}</span><div class="ac"><button class="bt p" [disabled]="!ready().length || busy()" (click)="go()">Export now</button></div></div>
  <div class="split"><section class="sh"><h2>Next batch</h2><div class="tb"><table><thead><tr><th>Invoice</th><th>Supplier</th><th class="hide">Account code</th><th class="hide">Due</th><th class="n">To pay (RM)</th></tr></thead><tbody>@for (i of d.next; track i.id) {<tr><td><a class="row" [routerLink]="['/invoices', i.id]">{{ i.number }}</a></td><td>{{ i.supplier }}@if (!i.clear) {<br><span class="tg y">Waits for the undo minute or a bank check</span>}</td><td class="hide">{{ i.account }}</td><td class="hide nw">{{ i.dueDate | day }}</td><td class="n">{{ i.pay | rm }}</td></tr>} @empty {<tr><td colspan="5"><div class="empty"><tm-mark state="000000" [size]="54" /><div><b>Nothing is ready yet.</b><br><span class="mu">Approved invoices appear here.</span></div></div></td></tr>}@if (ready().length) {<tr><td colspan="2"><b>Control total</b></td><td class="hide"></td><td class="hide"></td><td class="n"><b>{{ sum() | rm }}</b></td></tr>}</tbody></table></div></section>
  <div class="col"><div class="nt"><b>Touchmark prepares payments. It never moves money.</b> Each batch has a number and a control total, and can never be sent as new twice.</div><section class="sh"><h2>Earlier batches</h2><div class="tb"><table><thead><tr><th>Batch</th><th class="n">Invoices</th><th class="n">Total (RM)</th><th></th></tr></thead><tbody>@for (b of d.batches; track b.id) {<tr><td><b>{{ b.number }}</b><br><span class="mu sm nw">{{ b.createdAt | day }}</span></td><td class="n">{{ b.count }}</td><td class="n">{{ b.controlTotal | rm }}</td><td class="n">@if (b.state === 'sent') {<a class="lk" [href]="'/api/v1/exports/' + b.id + '/file'" download>File</a><br><button class="lk" (click)="received(b)">Received</button>} @else {<span class="tg g">Received</span>}</td></tr>}</tbody></table></div></section></div></div>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
})
export class Exports {
  api = inject(Api); say = inject(Say); busy = signal(false); l = loader(() => this.api.get('/exports'), 15000); ready = computed(() => this.l.data()!.next.filter((x: Any) => x.clear)); sum = computed(() => this.ready().reduce((a: number, x: Any) => a + Number(x.pay), 0));
  async go() { this.busy.set(true); try { const b = await this.api.post('/exports'); this.say.show(`Batch ${b.number} is ready, with ${b.count} invoices.`); const a = document.createElement('a'); a.href = `/api/v1/exports/${b.id}/file`; a.download = ''; a.click(); this.l.load(); } catch (e) { this.say.trouble(e); } finally { this.busy.set(false); } }
  async received(b: Any) { try { await this.api.post(`/exports/${b.id}/received`); this.say.show(`Batch ${b.number} is closed`); this.l.load(); } catch (e) { this.say.trouble(e); } }
}
