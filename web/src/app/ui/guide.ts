import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Api, Any, Say, Session } from '../core/api';

interface Step { title: string; text: string; role: string; go: () => Promise<string>; label: string }
/** The five-minute story, for someone who has never seen the system. */
@Component({
  selector: 'tm-guide',
  template: `<aside class="guide" [class.shut]="!open()" aria-label="Guided story">
    <button class="head" (click)="toggle()" [attr.aria-expanded]="open()"><b>{{ at() < steps.length ? 'The glove story, ' + (at() + 1) + ' of ' + steps.length : 'The mark is closed' }}</b><span>{{ open() ? 'Hide' : 'Show' }}</span></button>
    @if (open()) {@if (steps[at()]; as s) {<div class="in"><h3>{{ s.title }}</h3><p>{{ s.text }}</p><div class="rw jb"><button class="bt p s" [disabled]="busy()" (click)="run(s)">{{ s.label }}</button><span class="rw">@if (at() > 0) {<button class="lk" (click)="set(at() - 1)">Back</button>}<button class="lk" (click)="set(at() + 1)">Next</button></span></div></div>}
      @else {<div class="in"><p>A machine read the invoice, code checked it, and a person agreed. Now try your own file, or one of the samples under Invoices.</p><button class="lk" (click)="set(0)">Start again</button></div>}}
  </aside>`,
  styles: `.guide{position:fixed;right:18px;bottom:18px;width:330px;background:#fff;z-index:30;box-shadow:0 0 0 2px #151c50}.head{width:100%;display:flex;justify-content:space-between;background:#f2cc3d;border:0;padding:10px 14px;cursor:pointer;text-align:left}.in{padding:13px 15px 15px}h3{margin-bottom:5px}p{margin-bottom:12px;color:#3b4160;font-size:14.5px}.shut{width:250px}@media(max-width:640px){.guide{right:8px;left:8px;bottom:8px;width:auto}.shut{left:auto;width:230px}}`,
})
export class Guide {
  private api = inject(Api); private s = inject(Session); private router = inject(Router); private say = inject(Say);
  open = signal(true); at = signal(0); busy = signal(false);
  private find = async () => (await this.api.get<Any>('/invoices?q=SGG-20418')).rows[0]?.id;
  private order = async () => (await this.api.get<Any[]>('/orders')).find(o => o.number === 'PO-1042')!.id;
  steps: Step[] = [
    { title: 'One invoice is stopped', text: 'The supplier billed for 100 cartons of gloves. The store received 90. See where the bars do not line up.', role: 'clerk', go: async () => `/invoices/${await this.find()}/match`, label: 'Show me as Aina' },
    { title: 'The missing cartons arrive', text: 'Farid counts 10 more at the loading bay. He sees no prices, only what to count.', role: 'storekeeper', go: async () => `/goods/${await this.order()}`, label: 'Count them as Farid' },
    { title: 'The check closed on its own', text: 'Nobody pressed “check again”. The invoice is now with Mei Ling. Approve it, and undo it within 60 seconds if you like.', role: 'finance_manager', go: async () => '/approvals', label: 'Decide as Mei Ling' },
    { title: 'Now try to cheat', text: 'Change an old approval directly in the database, then verify the chain. It names the exact entry.', role: 'finance_manager', go: async () => '/audit', label: 'Open the audit trail' },
    { title: 'Six sides, closed', text: 'Look at the finished record: every check, every person and every time.', role: 'finance_manager', go: async () => `/invoices/${await this.find()}`, label: 'See the record' },
  ];
  constructor() { try { this.at.set(Number(sessionStorage.getItem('tm-step') ?? 0)); this.open.set(sessionStorage.getItem('tm-guide') !== 'shut' && innerWidth > 640); } catch { /* storage may be off */ } }
  toggle() { this.open.update(o => !o); try { sessionStorage.setItem('tm-guide', this.open() ? 'open' : 'shut'); } catch { /* fine */ } }
  set(n: number) { this.at.set(n); try { sessionStorage.setItem('tm-step', String(n)); } catch { /* fine */ } }
  async run(step: Step) { this.busy.set(true); try { const path = await this.asAny(step); await this.s.become(step.role); await this.router.navigateByUrl(path); this.set(this.at() + 1); } catch (e) { this.say.trouble(e); } finally { this.busy.set(false); } }
  /** The address is looked up as someone who may see it, before changing role. */
  private async asAny(step: Step) { if (step.role === 'storekeeper') { await this.s.become('storekeeper'); return step.go(); } if (!this.s.can('see_invoices')) await this.s.become('clerk'); return step.go(); }
}
