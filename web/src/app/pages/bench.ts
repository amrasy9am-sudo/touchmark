import { Component, computed, effect, ElementRef, inject, input, signal, untracked } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Api, Any, Say, loader } from '../core/api';
import { Paper, TroubleBox } from '../ui/bits';

const NAMES: [string, string][] = [['invoice_number', 'Invoice number'], ['supplier', 'Supplier'], ['invoice_date', 'Invoice date'], ['due_date', 'Due date'], ['order_number', 'Your order'], ['bank_account', 'Bank account'], ['subtotal', 'Subtotal'], ['tax', 'Tax'], ['delivery', 'Delivery charge'], ['total', 'Total']];
interface F { k: string; name: string; value: string; was: string; settled: boolean; reason: string | null; box: number[] | null; page: number | null }

@Component({
  selector: 'tm-bench', imports: [Paper, TroubleBox, RouterLink],
  template: `@if (l.data(); as d) {<div class="hd"><h1>Read {{ d.invoice.number }}</h1><span class="mu" role="status">{{ open() ? open() + ' of ' + fields().length + ' fields need you' : 'Every field is settled' }}</span><div class="ac"><button class="bt" (click)="reject()">Not an invoice</button><button class="bt p" [disabled]="busy()" (click)="confirm()">Confirm and run checks</button></div></div>
  @if (d.invoice.message) {<div class="nt y" style="margin-bottom:14px">{{ d.invoice.message }}</div>}
  <div class="b"><tm-paper [document]="d.invoice.documentId" [pages]="d.invoice.pages ?? 1" [box]="at()?.box ?? null" [at]="at()?.page ?? null" />
  <section class="sh"><div class="fs">@for (f of fields(); track f.k) {<label class="fl" [class.w]="!f.settled"><span>{{ f.name }}</span>
    @if (f.k === 'supplier') {<select [id]="'f-' + f.k" [value]="f.value" (focus)="at.set(f)" (change)="f.value = $any($event.target).value; accept(f, false)"><option value="">Choose a supplier</option>@for (s of suppliers(); track s) {<option [value]="s" [selected]="s === f.value">{{ s }}</option>}</select>}
    @else {<input [id]="'f-' + f.k" [value]="f.value" [attr.tabindex]="f.settled ? -1 : 0" autocomplete="off" (focus)="at.set(f); $any($event.target).select()" (input)="f.value = $any($event.target).value" (keydown.enter)="$event.preventDefault(); accept(f)" (blur)="f.value !== f.was && accept(f, false)">}
    @if (!f.settled) {<small>{{ f.reason ?? 'Please check this value, then press Enter.' }}</small>}</label>}</div>
    <h2 style="margin:6px 0 4px">Lines</h2><div class="tb"><table><thead><tr><th>Description</th><th class="n">Qty</th><th class="n">Price</th><th class="n">Amount</th><th></th></tr></thead><tbody>
    @for (x of lines(); track $index; let n = $index) {<tr><td><input [value]="x.description" [attr.aria-label]="'Description, line ' + (n + 1)" (change)="edit(x, 'description', $event)"></td><td style="width:92px"><input class="n" [value]="x.quantity" [attr.aria-label]="'Quantity, line ' + (n + 1)" (change)="edit(x, 'quantity', $event)"></td><td style="width:104px"><input class="n" [value]="x.unitPrice" [attr.aria-label]="'Price, line ' + (n + 1)" (change)="edit(x, 'unitPrice', $event)"></td><td style="width:116px"><input class="n" [value]="x.amount" [attr.aria-label]="'Amount, line ' + (n + 1)" (change)="edit(x, 'amount', $event)"></td><td style="width:30px"><button class="lk" (click)="drop(n)" [attr.aria-label]="'Remove line ' + (n + 1)">×</button></td></tr>}</tbody></table></div>
    <div class="rw jb" style="margin:10px 0 14px"><button class="lk" (click)="add()">Add a line</button>@if (dirty()) {<button class="bt s" (click)="saveLines()">Save the lines</button>}<span [class.red]="!adds()">Lines add up to {{ sum().toFixed(2) }}{{ adds() ? '' : ', which is not the subtotal' }}</span></div>
    <div class="nt"><b>Tab</b> goes to the next doubtful field. <b>Enter</b> accepts it. Yellow is unsure, white was read clearly. Each change is kept beside the original reading.</div>
    <p style="margin-top:12px"><a [routerLink]="['/invoices', id()]">Back to the record</a></p></section></div>
  } @else {<tm-trouble [error]="l.error()" (again)="l.load()" />}`,
  styles: `.b{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:16px;align-items:start}.b tm-paper{position:sticky;top:76px}.fs{display:grid;grid-template-columns:1fr 1fr;gap:0 16px}td{padding:4px 4px 4px 0;border:0}td input{padding:6px 8px;min-height:35px}@media(max-width:1000px){.b{grid-template-columns:minmax(0,1fr)}.b tm-paper{position:static}}@media(max-width:520px){.fs{grid-template-columns:1fr}}`,
})
export class Bench {
  api = inject(Api); say = inject(Say); router = inject(Router); host = inject(ElementRef<HTMLElement>); id = input.required<string>();
  l = loader(() => this.api.get('/invoices/' + this.id())); fields = signal<F[]>([]); lines = signal<Any[]>([]); at = signal<F | null>(null); busy = signal(false); dirty = signal(false); suppliers = signal<string[]>([]);
  open = computed(() => this.fields().filter(f => !f.settled).length + (this.l.data()?.fields.some((f: Any) => f.field === 'lines' && !f.settled) ? 1 : 0));
  sum = computed(() => this.lines().reduce((a, x) => a + Number(x.amount || 0), 0)); adds = computed(() => Math.abs(this.sum() - Number(this.fields().find(f => f.k === 'subtotal')?.value || 0)) <= 0.05);
  private first = true;
  constructor() { this.api.get<Any[]>('/suppliers').then(s => this.suppliers.set(s.map(x => x.name))); effect(() => { const d = this.l.data(); if (d) untracked(() => this.fill(d)); }); }
  private fill(d: Any) { if (!['needs_reading', 'on_hold'].includes(d.invoice.state)) { this.router.navigate(['/invoices', this.id()]); return; }
    this.fields.set(NAMES.map(([k, name]) => { const f = d.fields.find((x: Any) => x.field === k), v = f?.value ?? ''; return { k, name, value: v, was: v, settled: f?.settled ?? true, reason: f?.reason ?? null, box: f?.box ?? null, page: f?.page ?? null }; }));
    if (!this.dirty()) this.lines.set(d.lines.map((x: Any) => ({ description: x.description, quantity: String(Number(x.quantity)), unitPrice: x.unitPrice, amount: x.amount }))); if (this.first) { this.first = false; this.focusNext(); } }
  private focusNext() { const f = this.fields().find(x => !x.settled); this.at.set(f ?? null); setTimeout(() => (f ? this.host.nativeElement.querySelector('#f-' + f.k) as HTMLElement : this.host.nativeElement.querySelector('.bt.p') as HTMLElement)?.focus()); }
  async accept(f: F, next = true) { const same = f.settled && f.value === f.was; if (same) { if (next) this.focusNext(); return; } f.was = f.value; await this.save({ fields: [{ field: f.k, value: f.value }] }); if (next) this.focusNext(); }
  private queue: Promise<unknown> = Promise.resolve();
  /** One change at a time, always on top of the version just received. */
  save(body: Any) { return this.queue = this.queue.then(async () => { try { this.l.data.set(await this.api.call('PATCH', `/invoices/${this.id()}/fields`, { ...body, version: this.l.data()!.invoice.version })); this.fill(this.l.data()!); } catch (e) { this.say.trouble(e); await this.l.load(); } }); }
  edit(x: Any, k: string, e: Event) { x[k] = (e.target as HTMLInputElement).value.replace(k === 'description' ? /$^/ : /,/g, ''); if (k === 'quantity' || k === 'unitPrice') x.amount = (Math.round(Number(x.quantity) * Number(x.unitPrice) * 100) / 100).toFixed(2); this.lines.update(l => [...l]); this.dirty.set(true); }
  add() { this.lines.update(l => [...l, { description: '', quantity: '1', unitPrice: '0.00', amount: '0.00' }]); this.dirty.set(true); }
  drop(n: number) { this.lines.update(l => l.filter((_, i) => i !== n)); this.dirty.set(true); }
  async saveLines() { this.dirty.set(false); await this.save({ lines: this.lines() }); }
  async confirm() { this.busy.set(true); if (this.dirty()) await this.saveLines(); await this.queue; try { const d = await this.api.post(`/invoices/${this.id()}/confirm`); this.say.show(d.invoice.state === 'waiting_approval' ? 'Five sides struck. It is with the approver now.' : 'Checked. One thing needs you.'); this.router.navigate(d.invoice.state === 'waiting_approval' ? ['/invoices', this.id()] : ['/invoices', this.id(), 'match']); } catch (e) { this.say.trouble(e); this.focusNext(); } finally { this.busy.set(false); } }
  async reject() { const a = await this.say.prompt({ title: 'Not an invoice?', text: 'It leaves the list, and the reason stays in the history.', label: 'What is it?', choices: ['A quotation', 'A statement', 'A delivery note'], action: 'File it away', danger: true }); if (!a) return; try { await this.api.post(`/invoices/${this.id()}/reject`, { text: 'Not an invoice: ' + a.text }); this.say.show('Filed away'); this.router.navigateByUrl('/invoices'); } catch (e) { this.say.trouble(e); } }
}
