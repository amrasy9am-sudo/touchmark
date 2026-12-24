import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { Api, Any, Say, loader } from '../core/api';
import { plural, QtyPipe } from '../core/format';
import { TroubleBox } from '../ui/bits';

/** Counts are kept on the device until the server has them, so a weak signal at the loading bay loses nothing. */
const KEY = 'tm-count-';
@Component({
  selector: 'tm-receive', imports: [TroubleBox, QtyPipe],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Receive {{ d.order.number }}</h1><span class="mu">{{ d.order.supplier }}</span></div>@if (kept()) {<div class="nt y" style="margin-bottom:14px"><b>A count is waiting to be sent.</b> It was saved on this device while the connection was down. <button class="lk" (click)="send(kept())">Send it now</button></div>}
  <div class="split"><div class="col">@for (x of lines(); track x.id) {<section class="sh"><h2 style="font-size:27px;margin:0">{{ x.item }}</h2><p class="mu" style="margin-bottom:16px">{{ x.left ? (x.left | qty) + ' ' + plural(x.unit, x.left) + ' still to come, of ' + (+x.quantity | qty) : 'All ' + (+x.quantity | qty) + ' have arrived' }}</p>
    @if (x.left) {<div class="count"><button (click)="set(x, x.n - 1)" [attr.aria-label]="'One fewer, ' + x.item">−</button><input type="number" inputmode="numeric" min="0" [max]="x.left" [value]="x.n" [attr.aria-label]="'Counted, ' + x.item" (input)="set(x, $any($event.target).valueAsNumber)" (focus)="$any($event.target).select()"><button (click)="set(x, x.n + 1)" [attr.aria-label]="'One more, ' + x.item">+</button></div><div class="rw wrap" style="margin-top:13px"><button class="bt l" (click)="set(x, x.left)">All {{ x.left | qty }} arrived</button><button class="bt l" (click)="set(x, 0)">None arrived</button></div>
      @if (x.n < x.left && any()) {<div class="nt y" style="margin-top:15px"><b>{{ x.left - x.n | qty }} short.</b> What happened to the rest?<div class="rw wrap" style="margin-top:9px">@for (w of why; track w) {<button class="bt" [class.p]="x.reason === w" [attr.aria-pressed]="x.reason === w" (click)="x.reason = w; bump()">{{ w }}</button>}</div></div>}}</section>}</div>
  <div class="col"><section class="sh"><label class="fl"><span>Note for accounts</span><textarea [value]="note()" (input)="note.set($any($event.target).value)" placeholder="Driver informed"></textarea></label><p class="mu" style="margin-bottom:14px">{{ short() ? 'The invoice will be held until the rest arrive or the supplier credits them.' : 'Any invoice waiting for these goods is checked again on its own.' }}</p><button class="bt p l" style="width:100%" [disabled]="!any() || busy()" (click)="save()">Save and finish</button></section></div></div>} @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `.count{display:grid;grid-template-columns:96px minmax(0,1fr) 96px;gap:12px}.count button{font-size:46px;border:2px solid #2536a0;background:#fff;color:#2536a0;cursor:pointer;min-height:112px}.count button:active{background:#e3eef9}.count input{font:800 92px/1 SX;text-align:center;border:2px solid #2536a0;-moz-appearance:textfield}input::-webkit-inner-spin-button{appearance:none}@media(max-width:560px){.count{grid-template-columns:70px minmax(0,1fr) 70px}}`,
})
export class Receive {
  plural = plural;
  api = inject(Api); say = inject(Say); router = inject(Router); id = input.required<string>(); l = loader(() => this.api.get('/orders/' + this.id())); lines = signal<Any[]>([]); note = signal(''); busy = signal(false); kept = signal<Any>(null); why = ['Not on the truck', 'Arrived damaged', 'Wrong item sent'];
  any = computed(() => this.lines().some(x => x.n > 0)); short = computed(() => this.any() && this.lines().some(x => x.n < x.left));
  constructor() { effect(() => { const d = this.l.data(); if (d) untracked(() => { this.lines.set(d.lines.map((x: Any) => ({ ...x, left: Math.max(0, +x.quantity - +x.received), n: 0, reason: null }))); try { this.kept.set(JSON.parse(localStorage.getItem(KEY + this.id()) ?? 'null')); } catch { /* storage may be off */ } }); }); }
  set(x: Any, n: number) { x.n = Math.min(x.left, Math.max(0, Number.isFinite(n) ? n : 0)); this.bump(); } bump() { this.lines.update(l => [...l]); }
  save() { return this.send({ orderId: this.id(), clientKey: crypto.randomUUID(), note: this.note(), lines: this.lines().filter(x => x.n > 0 || x.reason === 'Arrived damaged').map(x => ({ orderLineId: x.id, received: String(x.n), refused: x.reason === 'Arrived damaged' ? String(x.left - x.n) : '0', reason: x.reason })) }); }
  async send(body: Any) { this.busy.set(true); const k = KEY + this.id(); try { localStorage.setItem(k, JSON.stringify(body)); } catch { /* fine */ }
    try { const r = await this.api.post('/goods-receipts', body); try { localStorage.removeItem(k); } catch { /* fine */ } const p = r.passed ?? []; this.say.show(`${r.number} saved.` + (p.length ? ` ${p.map((x: Any) => x.number).join(', ')} passes every check now.` : ''), { ms: 9000 }); this.router.navigateByUrl('/goods'); }
    catch (e: any) { if (e.status === 0) { this.kept.set(body); this.say.show('No connection. The count is saved on this device.', { bad: true }); addEventListener('online', () => this.send(body), { once: true }); } else { try { localStorage.removeItem(k); } catch { /* fine */ } this.kept.set(null); this.say.trouble(e); } } finally { this.busy.set(false); } }
}
