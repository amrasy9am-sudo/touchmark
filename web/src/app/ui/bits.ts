import { Component, computed, effect, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { QtyPipe } from '../core/format';
import { Any, Say, Trouble } from '../core/api';
import { STATE } from '../core/format';
import { Mark } from './mark';

@Component({ selector: 'tm-state', template: `<span class="tg {{ s()[1] }}">{{ s()[0] }}</span>` })
export class StateTag { of = input.required<string>(); s = computed(() => STATE[this.of()] ?? [this.of(), 'k']); }

/** Three bars that should end in the same place. What sticks out is the money at risk. */
@Component({
  selector: 'tm-lanes', imports: [QtyPipe],
  template: `@for (l of rows(); track l.name) {<div class="lane"><span>{{ l.name }}</span><div><i [style.width.%]="l.w" [style.background]="l.color">{{ l.text ?? (l.value | qty) }}</i>@if (l.gap > 0.4) {<u [style.left.%]="l.w" [style.width.%]="l.gap"></u>}</div></div>}`,
  styles: `.lane{display:grid;grid-template-columns:84px 1fr;gap:12px;align-items:center;margin:5px 0}.lane>div{height:30px;position:relative;background:#f5f7f7}i{position:absolute;inset:0 auto 0 0;font-style:normal;font-weight:680;padding:4px 10px;white-space:nowrap;transition:width .45s cubic-bezier(.2,.8,.2,1)}u{position:absolute;top:0;bottom:0;background:repeating-linear-gradient(45deg,#cb2d27 0 3px,#fbe5e3 3px 8px)}`,
})
export class Lanes {
  bars = input.required<{ name: string; value: number; color: string; text?: string }[]>();
  rows = computed(() => { const most = Math.max(...this.bars().map(b => b.value), 1e-9) / 0.92; return this.bars().map(b => ({ ...b, w: b.value / most * 100, gap: b.name === 'Received' ? Math.max(0, (Math.max(...this.bars().map(x => x.value)) - b.value) / most * 100) : 0 })); });
}

@Component({ selector: 'tm-trouble', imports: [Mark], template: `@if (error(); as e) {<div class="sh empty"><tm-mark state="000000" [size]="60" /><div><h2>{{ e.message }}</h2><p class="mu">{{ e.detail ?? (e.status === 0 ? 'Check your connection, then try again.' : '') }}</p><button class="bt" style="margin-top:12px" (click)="again.emit()">Try again</button></div></div>} @else {<p class="load" role="status">Loading…</p>}` })
export class TroubleBox { error = input<Trouble | null>(null); again = output(); }

/** The page as our server redrew it. The place a value came from is outlined. */
@Component({
  selector: 'tm-paper',
  template: `<div class="tools"><span>Page {{ page() }} of {{ pages() }}</span><span class="rw"><button (click)="page.set(max(1, page() - 1))" [disabled]="page() < 2" aria-label="Previous page">‹</button><button (click)="page.set(page() + 1)" [disabled]="page() >= pages()" aria-label="Next page">›</button><button (click)="zoom.set(max(.6, zoom() - .2))" aria-label="Smaller">−</button><button (click)="zoom.set(zoom() + .2)" aria-label="Larger">+</button></span></div>
  <div class="view"><div class="leaf" [style.width.%]="zoom() * 100">@if (failed()) {<p class="load">This page could not be drawn.</p>} @else {<img [src]="'/api/v1/documents/' + document() + '/pages/' + page()" alt="The invoice page as received" (error)="failed.set(true)" (load)="ready.set(true)">}
  @if (!ready() && !failed()) {<p class="load">Drawing the page…</p>}@if (box(); as b) {@if (ready() && (at() ?? 1) === page()) {<div #hit class="hit" [style.left.%]="b[0] * 100 - 1" [style.top.%]="b[1] * 100 - .6" [style.width.%]="(b[2] - b[0]) * 100 + 2" [style.height.%]="(b[3] - b[1]) * 100 + 1.2"></div>}}</div></div>`,
  styles: `:host{display:block;background:#65707a;padding:12px}.tools{display:flex;justify-content:space-between;color:#fff;padding-bottom:9px;align-items:center}button{background:#151c50;color:#fff;border:0;width:34px;height:32px;font-size:18px;cursor:pointer}button:disabled{opacity:.4}.view{overflow:auto;max-height:min(76vh,920px)}.leaf{position:relative;background:#edf4fb;min-height:200px}img{display:block;width:100%}.hit{position:absolute;border:3px solid #e3b917;box-shadow:0 0 0 9999px #12173a14;transition:all .2s;pointer-events:none}`,
})
export class Paper {
  document = input.required<string>(); pages = input(1); box = input<number[] | null>(null); at = input<number | null>(null);
  page = signal(1); zoom = signal(1); failed = signal(false); ready = signal(false); max = Math.max; hit = viewChild<ElementRef<HTMLElement>>('hit');
  constructor() { effect(() => { const p = this.at(); if (p) this.page.set(p); }); effect(() => this.hit()?.nativeElement.scrollIntoView({ block: 'nearest', behavior: 'smooth' })); }
}

@Component({
  selector: 'tm-talk',
  template: `@if (say.toast(); as t) {<div class="toast" [class.bad]="t.bad" role="status"><div><b>{{ t.text }}</b>@if (t.detail) {<div>{{ t.detail }}</div>}</div>@if (t.undo) {<button (click)="t.undo()">Undo</button>}<button (click)="say.toast.set(null)" aria-label="Close message">×</button></div>}
  <dialog #d (close)="closed()"><form method="dialog" (submit)="ok = true">@if (say.ask(); as a) {<h2>{{ a.title }}</h2>@if (a.text) {<p class="mu" style="margin-bottom:14px">{{ a.text }}</p>}
    @if (a.choices) {<div class="rw wrap" style="margin-bottom:12px">@for (c of a.choices; track c) {<button type="button" class="tg b" (click)="box.value = c; box.focus()">{{ c }}</button>}</div>}
    <label class="fl"><span>{{ a.label }}</span><input #box [value]="a.value ?? ''" required autocomplete="off"></label>@if (a.second) {<label class="fl"><span>{{ a.second.label }}</span><input #two [value]="a.second.value ?? ''" required autocomplete="off"></label>}
    <div class="rw" style="justify-content:flex-end;margin-top:16px"><button type="button" class="bt" (click)="d.close()">Cancel</button><button class="bt p" [class.r]="a.danger" [style.background]="a.danger ? '#cb2d27' : null">{{ a.action }}</button></div>}</form></dialog>`,
  styles: `.toast{position:fixed;left:50%;bottom:22px;transform:translateX(-50%);background:#151c50;color:#fff;padding:13px 16px;display:flex;gap:16px;align-items:center;z-index:60;width:max-content;max-width:min(640px,calc(100vw - 24px))}.toast.bad{background:#a51f1a}.toast button{background:none;border:0;color:#fff;font-weight:680;cursor:pointer;text-decoration:underline;font-size:16px}`,
})
export class Talk {
  say = inject(Say); d = viewChild.required<ElementRef<HTMLDialogElement>>('d'); box = viewChild<ElementRef<HTMLInputElement>>('box'); two = viewChild<ElementRef<HTMLInputElement>>('two'); ok = false;
  constructor() { effect(() => { if (this.say.ask() && !this.d().nativeElement.open) { this.ok = false; this.d().nativeElement.showModal(); setTimeout(() => this.box()?.nativeElement.select()); } }); }
  closed() { const a = this.say.ask() as Any; if (!a) return; const text = this.box()?.nativeElement.value.trim() ?? '', second = this.two()?.nativeElement.value.trim(); this.say.ask.set(null); a.done(this.ok && text ? { text, second } : null); }
}
