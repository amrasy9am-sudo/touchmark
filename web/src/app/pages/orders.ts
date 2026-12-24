import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Api, Any, Session, loader } from '../core/api';
import { DayPipe, RmPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';

@Component({
  selector: 'tm-orders', imports: [RouterLink, TroubleBox, RmPipe, DayPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Purchase orders</h1><span class="mu">{{ open() }} open</span><div class="ac">@if (s.can('edit_orders')) {<a class="bt p" routerLink="/orders/new">New order</a>}</div></div>
  <section class="sh"><div class="tb"><table><thead><tr><th>Order</th><th>Supplier</th><th class="hide">Placed</th>@if (prices()) {<th class="n">Ordered (RM)</th>}<th class="hide">Goods received</th>@if (prices()) {<th class="hide">Billed</th>}<th>State</th></tr></thead><tbody>
  @for (o of shown(); track o.id) {<tr class="go" (click)="router.navigate(['/orders', o.id])"><td><a class="row" [routerLink]="['/orders', o.id]" (click)="$event.stopPropagation()">{{ o.number }}</a></td><td>{{ o.supplier }}<br><span class="mu sm">{{ o.what }}</span></td><td class="hide nw">{{ o.placedOn | day }}</td>@if (prices()) {<td class="n">{{ o.ordered | rm }}</td>}<td class="hide"><div class="bar"><i style="background:#e0b51f" [style.width.%]="+o.receivedQuantity / +o.quantity * 100"></i></div></td>@if (prices()) {<td class="hide"><div class="bar"><i style="background:#6fa6d8" [style.width.%]="min(100, +o.billed / +o.ordered * 100)"></i></div></td>}<td><span class="tg {{ state(o)[1] }}">{{ state(o)[0] }}</span></td></tr>}</tbody></table></div>@if (d.length > shown().length) {<div style="margin-top:14px"><button class="bt s" (click)="all.set(true)">Show {{ d.length - shown().length }} closed orders</button></div>}</section>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
})
export class Orders {
  api = inject(Api); s = inject(Session); router = inject(Router); min = Math.min; all = signal(false); shown = computed(() => this.all() ? this.l.data()! : this.l.data()!.filter(o => o.state !== 'closed')); l = loader<Any[]>(() => this.api.get('/orders')); prices = computed(() => this.s.role() !== 'storekeeper'); open = computed(() => this.l.data()!.filter(o => o.state === 'sent').length);
  state(o: Any): [string, string] { if (o.state === 'closed') return ['Closed', 'k']; if (o.state === 'waiting_approval') return ['Needs approval', 'y']; const r = +o.receivedQuantity / +o.quantity, b = o.billed === undefined ? 0 : +o.billed / +o.ordered; if (b > (o.received === undefined ? 1 : +o.received / +o.ordered) + 1e-6) return ['Billed more than received', 'r']; return r === 0 ? ['Sent to supplier', 'k'] : r < 1 ? ['Part delivered', 'y'] : b >= 1 || this.s.role() === 'storekeeper' ? ['Complete', 'g'] : ['Waiting for invoice', 'b']; }
}
