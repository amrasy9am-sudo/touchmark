import { Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Api, Any, Say } from '../core/api';
import { RmPipe } from '../core/format';

@Component({
  selector: 'tm-order-new', imports: [RmPipe],
  template: `<div class="hd"><h1>New order</h1><span class="mu">Another person approves it before it counts</span></div>
  <form class="sh" style="max-width:940px" (submit)="$event.preventDefault(); save()"><div class="half"><label class="fl"><span>Supplier</span><select required (change)="supplier.set($any($event.target).value)"><option value="">Choose a supplier</option>@for (s of suppliers(); track s.id) {<option [value]="s.id">{{ s.name }}</option>}</select></label><div class="half"><label class="fl"><span>Cost centre</span><input value="General stock" (input)="cost = $any($event.target).value"></label><label class="fl"><span>Needed by</span><input type="date" (change)="need = $any($event.target).value"></label></div></div>
  <h2 style="margin:8px 0">Lines</h2>@for (l of lines(); track $index; let n = $index) {<div class="ln"><label class="fl"><span>Item</span><input required [value]="l.item" (input)="set(l, 'item', $event)"></label><label class="fl"><span>Unit</span><input [value]="l.unit" (input)="set(l, 'unit', $event)"></label><label class="fl"><span>Quantity</span><input class="n" type="number" min="0.0001" step="any" required [value]="l.quantity" (input)="set(l, 'quantity', $event)"></label><label class="fl"><span>Price (RM)</span><input class="n" type="number" min="0" step="0.0001" required [value]="l.unitPrice" (input)="set(l, 'unitPrice', $event)"></label><button type="button" class="lk" (click)="drop(n)" [disabled]="lines().length === 1">Remove</button></div>}
  <button type="button" class="lk" (click)="add()">Add a line</button><div class="rw jb" style="margin-top:20px"><span><span class="mu">Total</span><br><span class="big">RM {{ total() | rm }}</span></span><button class="bt p l" [disabled]="busy()">Send for approval</button></div></form>`,
  styles: `.ln{display:grid;grid-template-columns:minmax(0,2.4fr) 1fr 1fr 1fr auto;gap:12px;align-items:center}@media(max-width:700px){.ln{grid-template-columns:1fr 1fr;border-bottom:1px solid #dce2e4;margin-bottom:12px}}`,
})
export class OrderNew {
  api = inject(Api); say = inject(Say); router = inject(Router); suppliers = signal<Any[]>([]); supplier = signal(''); cost = 'General stock'; need = ''; busy = signal(false); lines = signal<Any[]>([{ item: '', unit: 'box', quantity: '', unitPrice: '' }]); total = computed(() => this.lines().reduce((a, l) => a + Number(l.quantity) * Number(l.unitPrice), 0));
  constructor() { this.api.get<Any[]>('/suppliers').then(s => this.suppliers.set(s.filter(x => x.state !== 'blocked'))).catch(e => this.say.trouble(e)); }
  set(l: Any, k: string, e: Event) { l[k] = (e.target as HTMLInputElement).value; this.lines.update(x => [...x]); } add() { this.lines.update(l => [...l, { item: '', unit: 'box', quantity: '', unitPrice: '' }]); } drop(n: number) { this.lines.update(l => l.filter((_, i) => i !== n)); }
  async save() { if (!this.supplier()) { this.say.show('Choose a supplier first.', { bad: true }); return; } this.busy.set(true); try { const r = await this.api.post('/orders', { supplierId: this.supplier(), costCentre: this.cost, neededBy: this.need || null, lines: this.lines() }); this.say.show(`${r.number} is waiting for approval`); this.router.navigate(['/orders', r.id]); } catch (e) { this.say.trouble(e); } finally { this.busy.set(false); } }
}
