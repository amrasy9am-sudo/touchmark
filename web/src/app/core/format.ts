import { Pipe, PipeTransform } from '@angular/core';
const nf = new Intl.NumberFormat('en-MY', { minimumFractionDigits: 2, maximumFractionDigits: 2 }), qf = new Intl.NumberFormat('en-MY', { maximumFractionDigits: 4 });
const z = 'Asia/Kuala_Lumpur', f = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('en-GB', { timeZone: z, ...o });
const short = f({ day: 'numeric', month: 'short' }), long = f({ day: 'numeric', month: 'long', year: 'numeric' }), time = f({ day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', hour12: true }), exact = f({ day: 'numeric', month: 'short', hour: 'numeric', minute: '2-digit', second: '2-digit', hour12: true }), month = f({ month: 'short' });
@Pipe({ name: 'rm' }) export class RmPipe implements PipeTransform { transform(v: unknown) { return v === null || v === undefined || v === '' ? '' : nf.format(Number(v)).replace('-', '−'); } }
@Pipe({ name: 'qty' }) export class QtyPipe implements PipeTransform { transform(v: unknown) { return v === null || v === undefined ? '' : qf.format(Number(v)); } }
@Pipe({ name: 'day' }) export class DayPipe implements PipeTransform {
  transform(v: string | null | undefined, how: 'short' | 'long' | 'time' | 'exact' | 'month' = 'short') { if (!v) return ''; const d = new Date(v.length === 7 ? v + '-15' : v.length === 10 ? v + 'T12:00:00+08:00' : v); return { short, long, time, exact, month }[how].format(d); }
}
@Pipe({ name: 'ago' }) export class AgoPipe implements PipeTransform {
  transform(v: string | null | undefined) { if (!v) return ''; const m = Math.max(0, (Date.now() - +new Date(v)) / 60000); const p = (n: number, w: string) => `${n} ${w}${n === 1 ? '' : 's'}`; return m < 1 ? 'just now' : m < 60 ? p(Math.floor(m), 'minute') : m < 1440 ? p(Math.floor(m / 60), 'hour') : p(Math.floor(m / 1440), 'day'); }
}
export const STATE: Record<string, [string, string]> = { received: ['Reading', 'b'], reading: ['Reading', 'b'], checking: ['Checking', 'b'], needs_reading: ['Needs reading', 'y'], on_hold: ['On hold', 'r'], waiting_approval: ['For approval', 'b'], approved: ['Ready to export', 'g'], exported: ['Exported', 'k'], rejected: ['Rejected', 'k'] };
export const ROLE: Record<string, string> = { clerk: 'Accounts clerk', storekeeper: 'Storekeeper', finance_manager: 'Finance manager', finance_director: 'Finance director', managing_director: 'Managing director', administrator: 'Administrator', auditor: 'Auditor, read only' };
export const SIDES = ['Read', 'Sums', 'Supplier', 'Single', 'Match', 'Authority'];
export const CAUSE: Record<string, string> = { quantity_high: 'Quantity differs', price_high: 'Price differs', bank_changed: 'Bank account changed', certain_copy: 'Sent twice', possible_copy: 'Possible copy', no_order_number: 'No order number', order_not_found: 'Order not found', goods_not_received: 'Goods not received', item_not_on_order: 'Item not on the order', sums_wrong: 'Sums do not add up', supplier_unknown: 'Supplier unknown', supplier_blocked: 'Supplier blocked', fields_unclear: 'Fields unclear' };

export const plural = (unit: string, n: number) => n === 1 ? unit : /(x|ch|sh|s)$/.test(unit) ? unit + 'es' : unit + 's';
