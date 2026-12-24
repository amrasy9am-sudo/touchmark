import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Api, Say, Session } from '../core/api';
import { Mark } from '../ui/mark';

@Component({
  selector: 'tm-welcome', imports: [Mark],
  template: `<div class="page">
    <section class="hero dark"><div class="name"><tm-mark [dark]="true" [size]="46" />Touchmark</div>
      <h1>Nothing is paid until it has earned the mark.</h1>
      <p>A supplier billed for 100 cartons and delivered 90. Touchmark reads the invoice, compares it with the order and the goods, and holds it until the difference is settled.</p></section>
    <section class="choose"><h2>Step into a company</h2><p class="mu">You get a private copy of an invented company for two hours. No sign-up, and nothing you do is seen by others.</p>
      <div class="roles">@for (r of roles; track r[0]) {<button (click)="go(r[0])" [disabled]="busy()"><span class="ini">{{ r[3] }}</span><span><b>{{ r[1] }}</b><br><span class="mu">{{ r[2] }}</span></span></button>}</div>
      @if (busy()) {<p class="nt y" role="status">{{ api.waking() ? 'The free server was asleep and is waking up. This can take up to a minute.' : 'Setting up your company, with a year of invoices…' }}</p>}
      @else if (s.me()) {<p class="nt">You are already inside as {{ s.me()!.name }}. <button class="lk" (click)="router.navigateByUrl(s.home())">Continue</button></p>}
      <div class="six">@for (x of sides; track x[0]) {<div><tm-mark [state]="x[2]" [size]="34" /><b>{{ x[0] }}</b><span class="mu">{{ x[1] }}</span></div>}</div>
      <p class="mu sm">Every company, person, number and account here is invented. A touchmark is the small stamp a pewter maker strikes into finished work.</p></section></div>`,
  styles: `.page{display:grid;grid-template-columns:minmax(0,1.05fr) minmax(0,1fr);min-height:100vh}.hero{background:#151c50 url(/img/cover.webp) 72% 50%/cover;color:#fff;padding:44px 48px;display:flex;flex-direction:column}.name{display:flex;gap:13px;align-items:center;font:800 42px/1 SX}.hero h1{font:800 clamp(46px,5.4vw,84px)/.93 SX;margin-top:auto;max-width:560px;text-shadow:0 0 34px #151c50,0 0 12px #151c50}.hero p{max-width:470px;font-size:18px;margin-top:18px;background:#151c50d9;padding:13px 16px;margin-left:-16px}.choose{background:#fff;padding:44px 52px;display:flex;flex-direction:column;gap:17px;justify-content:center}.choose h2{font:780 38px/1 SX}.roles{display:grid;gap:9px}.roles button{display:flex;gap:14px;align-items:center;text-align:left;padding:11px 14px;border:1.6px solid #c3cace;background:#fff;cursor:pointer}.roles button:hover:not(:disabled){border-color:#2536a0;background:#e3eef9}.roles button:disabled{opacity:.55}.six{display:grid;grid-template-columns:repeat(3,1fr);gap:14px 18px;border-top:1.6px solid #12173a;padding-top:17px}.six div{display:grid;grid-template-columns:42px 1fr;align-items:center;font-size:14px;line-height:1.3}.six span.mu{grid-column:2}@media(max-width:900px){.page{grid-template-columns:minmax(0,1fr)}.hero{min-height:62vh;padding:26px 22px}.choose{padding:28px 22px 40px}.six{grid-template-columns:1fr 1fr}}`,
})
export class Welcome {
  api = inject(Api); s = inject(Session); router = inject(Router); say = inject(Say); busy = signal(false);
  roles = [['clerk', 'Aina, accounts clerk', 'Start here. Three invoices need you before noon.', 'AR'], ['storekeeper', 'Farid, storekeeper', 'Count what the driver brought.', 'FO'], ['finance_manager', 'Mei Ling, finance manager', 'Approve, and stop a bank account swap.', 'ML'], ['finance_director', 'Suresh, finance director', 'Decide on the large ones from your phone.', 'SN'], ['administrator', 'Haziq, administrator', 'People, rules and system health.', 'HZ'], ['auditor', 'Nurul, auditor', 'See everything, change nothing.', 'NH']];
  sides = [['Read', 'What does the page say?', '100000'], ['Sums', 'Does it add up?', '110000'], ['Supplier', 'Is it really them?', '111000'], ['Single', 'Seen it before?', '111100'], ['Match', 'Ordered, and arrived?', '111110'], ['Authority', 'Who agreed to pay?', '111111']];
  constructor() { this.api.get('/ping').then(() => this.s.load()).catch(() => null); }
  async go(role: string) { this.busy.set(true); try { try { sessionStorage.removeItem('tm-step'); sessionStorage.removeItem('tm-guide'); } catch { /* fine */ } for (let n = 0; ; n++) { try { await this.s.start(role); break; } catch (e: any) { if (n < 4 && (e.status === 0 || e.status >= 502 && e.code !== 'DEMO_FULL')) { this.api.waking.set(true); await new Promise(r => setTimeout(r, 7000)); continue; } throw e; } } await this.router.navigateByUrl(this.s.home()); } catch (e) { this.say.trouble(e); } finally { this.busy.set(false); } }
}
