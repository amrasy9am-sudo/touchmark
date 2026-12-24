import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, loader } from '../core/api';
import { DayPipe, QtyPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-goods', imports: [RouterLink, Mark, TroubleBox, QtyPipe, DayPipe],
  template: `@if (l.data()) {<div class="hd"><h1>Goods in</h1><span class="mu">Which delivery is here?</span></div><div class="g">@for (o of due(); track o.id) {<a [routerLink]="['/goods', o.id]"><h2>{{ o.supplier }}</h2><span>{{ o.what }}</span><span class="bar"><i style="background:#e0b51f" [style.width.%]="+o.receivedQuantity / +o.quantity * 100"></i></span><span class="rw jb"><b>{{ +o.quantity - +o.receivedQuantity | qty }} still to come</b><span class="mu">{{ o.number }}@if (o.neededBy) {, by {{ o.neededBy | day }}}</span></span></a>} @empty {<div class="sh empty"><tm-mark [size]="60" /><div><b>Everything ordered has arrived.</b><br><span class="mu">New orders appear here once they are approved.</span></div></div>}</div>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `.g{display:grid;grid-template-columns:repeat(auto-fill,minmax(310px,1fr));gap:14px}.g a{background:#fff;border-top:9px solid #f2cc3d;padding:18px 20px;color:inherit;text-decoration:none;display:flex;flex-direction:column;gap:9px;font-size:16px}.g a:hover{background:#fffbea}h2{font-size:23px}`,
})
export class Goods { api = inject(Api); l = loader<Any[]>(() => this.api.get('/orders'), 30000); due = computed(() => this.l.data()!.filter(o => o.state === 'sent' && +o.receivedQuantity < +o.quantity).sort((a, b) => +b.receivedQuantity / +b.quantity - +a.receivedQuantity / +a.quantity)); }
