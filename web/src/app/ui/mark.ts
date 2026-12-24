import { Component, computed, input } from '@angular/core';
import { SIDES } from '../core/format';
const WORD: Record<string, string> = { '1': 'passed', x: 'failed', w: 'waiting for a person', '0': 'not started' };
const pt = (r: number, a: number) => [50 + r * Math.cos(a * Math.PI / 180), 50 + r * Math.sin(a * Math.PI / 180)];
const shapes = [0, 1, 2, 3, 4, 5].map(i => {
  const edge = (r: number) => { const p = pt(r, -120 + 60 * i), q = pt(r, -60 + 60 * i), l = Math.hypot(q[0] - p[0], q[1] - p[1]), u = [(q[0] - p[0]) / l * 2.6, (q[1] - p[1]) / l * 2.6]; return [[p[0] + u[0], p[1] + u[1]], [q[0] - u[0], q[1] - u[1]]]; };
  const [a, b] = edge(48), [d, e] = edge(33); return [a, b, e, d].map(x => x.map(n => n.toFixed(2)).join()).join(' ');
});
/** Six sides, clockwise from the top. The logo is also the status of an invoice. */
@Component({
  selector: 'tm-mark',
  template: `<svg [attr.width]="size()" [attr.height]="size()" viewBox="0 0 100 100" role="img" [attr.aria-label]="label()">@for (s of shapes; track $index) {<polygon [attr.points]="s" [attr.fill]="color(state()[$index])" [class.hit]="state()[$index] !== '0'" />}<path d="M33 35H67V45H55V67H45V45H33Z" [attr.fill]="letter()" /></svg>`,
  styles: `:host{display:inline-flex;flex:none}svg{display:block}.hit{animation:strike .16s ease-out}@keyframes strike{from{transform:translateY(-3px)}}`,
})
export class Mark {
  state = input('111111'); size = input(26); dark = input(false); shapes = shapes;
  color(c: string) { return c === '1' ? (this.dark() ? '#fff' : '#2536A0') : c === 'x' ? '#CB2D27' : c === 'w' ? '#E3B917' : '#C3CACE'; }
  letter = computed(() => this.dark() ? '#F2CC3D' : this.state() === '111111' ? '#2536A0' : this.state().includes('x') ? '#CB2D27' : '#737E85');
  label = computed(() => this.dark() ? 'Touchmark' : this.state() === '111111' ? 'All six sides closed' : `${[...this.state()].filter(c => c === '1').length} of six checks passed. ` + [...this.state()].map((c, i) => c === '1' ? '' : `${SIDES[i]} ${WORD[c]}. `).join(''));
}
