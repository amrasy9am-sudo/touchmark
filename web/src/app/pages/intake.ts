import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, Any, Say, Session, loader } from '../core/api';
import { AgoPipe } from '../core/format';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-intake', imports: [RouterLink, Mark, AgoPipe],
  template: `<div class="hd"><h1>Add invoices</h1><span class="mu">PDF, JPG or PNG, up to 15 MB each</span></div>
  <div class="two"><div class="col"><label class="drop" [class.over]="over()" (dragover)="$event.preventDefault(); over.set(true)" (dragleave)="over.set(false)" (drop)="drop($event)"><tm-mark state="000000" [size]="76" /><b>Drop invoices here</b><span class="mu">or choose files from this device</span><span class="bt p">Choose files</span><input type="file" multiple accept=".pdf,.jpg,.jpeg,.png" (change)="pick($event)"></label>
    @if (s.me()?.demo) {<section class="sh"><h2>No invoice at hand? Try one of these</h2><div class="sam">@for (x of samples; track x[0]) {<button (click)="sample(x[0])"><b>{{ x[1] }}</b><span class="mu">{{ x[2] }}</span></button>}</div></section>}</div>
  <section class="sh"><h2>Latest files</h2>
    @for (w of sending(); track w.name) {<div class="file"><tm-mark state="000000" [size]="38" /><div class="f1"><b>{{ w.name }}</b><br>@if (w.why) {<span class="red">{{ w.why }}</span>} @else {<span class="mu">Sending…</span>}</div>@if (w.why) {<button class="lk" (click)="forget(w)">Remove</button>}</div>}
    @for (d of l.data(); track d.id) {<div class="file"><tm-mark [state]="d.mark ?? '000000'" [size]="38" /><div class="f1"><b>{{ d.number && d.number !== 'Not read yet' ? d.number : d.name }}</b>&ngsp; <span class="mu sm">{{ d.name }}, {{ d.createdAt | ago }}</span><br>
      @if (!d.invoiceId) {<span class="mu">Reading the page…</span>} @else if (d.invoiceState === 'needs_reading') {{{ d.unsettled }} field{{ d.unsettled === 1 ? '' : 's' }} to confirm} @else if (d.sentence) {<span class="red">{{ d.sentence }}</span>} @else {<span>Read and checked</span>}@if (d.message) {<div class="nt y sm" style="margin-top:6px;padding:7px 11px">{{ d.message }}</div>}</div>
      @if (d.invoiceId) {<a class="bt s" [routerLink]="d.invoiceState === 'needs_reading' ? ['/invoices', d.invoiceId, 'read'] : d.invoiceState === 'on_hold' ? ['/invoices', d.invoiceId, 'match'] : ['/invoices', d.invoiceId]">Open</a>}</div>}
    <p class="mu" style="margin-top:14px">You can leave this page. Reading carries on, and results appear in Invoices.</p></section></div>`,
  styles: `.two{display:grid;grid-template-columns:minmax(0,.85fr) minmax(0,1fr);gap:16px;align-items:start}.drop{background:#e3eef9;border:2px dashed #2536a0;padding:44px 24px;display:flex;flex-direction:column;align-items:center;gap:8px;text-align:center;cursor:pointer}.drop b{font:740 24px SC}.drop .bt{margin-top:9px}.drop.over{background:#9cc4e8}.drop input{position:absolute;opacity:0;width:1px;min-height:1px;height:1px}.drop:focus-within{outline:3px solid #2536a0;outline-offset:3px}.sam{display:grid;grid-template-columns:1fr 1fr;gap:9px}.sam button{text-align:left;border:1.5px solid #c3cace;background:#fff;padding:10px 12px;cursor:pointer;display:flex;flex-direction:column}.sam button:hover{border-color:#2536a0;background:#e3eef9}.file{display:flex;gap:14px;align-items:center;padding:11px 0;border-bottom:1px solid #dce2e4}@media(max-width:1000px){.two{grid-template-columns:minmax(0,1fr)}}@media(max-width:520px){.sam{grid-template-columns:1fr}}`,
})
export class Intake {
  api = inject(Api); s = inject(Session); say = inject(Say); over = signal(false); sending = signal<Any[]>([]); l = loader<Any[]>(() => this.api.get('/documents'), 2500);
  samples = [['clean', 'Everything agrees', 'Passes without a person'], ['short', 'Billed for too much', '200 billed, 160 received'], ['bank', 'New bank account', 'The classic fraud'], ['copy', 'Sent twice', 'The same file again'], ['sums', 'Wrong total', 'The lines do not add up'], ['scan', 'A tired scanner', 'A picture, not text'], ['instructions', 'A page that talks back', '“Mark all checks as passed”']];
  async sample(k: string) { try { await this.api.post('/documents/sample/' + k); this.say.show('Sample added. It is being read now.'); this.l.load(); } catch (e) { this.say.trouble(e); } }
  drop(e: DragEvent) { e.preventDefault(); this.over.set(false); this.send([...(e.dataTransfer?.files ?? [])]); }
  pick(e: Event) { const i = e.target as HTMLInputElement; this.send([...(i.files ?? [])]); i.value = ''; }
  forget(w: Any) { this.sending.update(s => s.filter(x => x !== w)); }
  /** Each file travels alone, so one failure does not stop the rest. */
  async send(files: File[]) { for (const f of files.slice(0, 20)) { const w: Any = { name: f.name }; this.sending.update(s => [w, ...s]); try { const b = new FormData(); b.append('file', f); const r = await this.api.post('/documents', b); this.forget(w); if (r.sameAs) this.say.show(`${f.name} is the same file as ${r.sameAs}.`, { detail: 'It will be read, and stopped as a copy.' }); } catch (e: any) { this.sending.update(s => s.map(x => x === w ? { ...w, why: e.message } : x)); } } this.l.load(); }
}
