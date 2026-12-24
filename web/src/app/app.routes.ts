import { inject } from '@angular/core';
import { CanActivateFn, Router, Routes } from '@angular/router';
import { Session } from './core/api';

const needs = (permission: string): CanActivateFn => async () => {
  const s = inject(Session), router = inject(Router);
  if (!s.me()) await s.load().catch(() => null);
  if (!s.me()) return router.parseUrl('/');
  return s.can(permission) || router.parseUrl(s.home());
};
const page = (path: string, title: string, permission: string, load: () => Promise<any>) => ({ path, title: `${title} · Touchmark`.replace(' · ', ', '), canActivate: [needs(permission)], loadComponent: load });
export const routes: Routes = [
  { path: '', title: 'Touchmark: supplier invoices, checked six ways', loadComponent: () => import('./pages/welcome').then(m => m.Welcome) },
  page('today', 'Today', 'see_invoices', () => import('./pages/today').then(m => m.Today)),
  page('invoices', 'Invoices', 'see_invoices', () => import('./pages/invoices').then(m => m.Invoices)),
  page('invoices/add', 'Add invoices', 'edit_invoices', () => import('./pages/intake').then(m => m.Intake)),
  page('invoices/on-hold', 'On hold', 'see_invoices', () => import('./pages/holds').then(m => m.Holds)),
  page('invoices/:id', 'Invoice', 'see_invoices', () => import('./pages/record').then(m => m.Record_)),
  page('invoices/:id/read', 'Reading bench', 'edit_invoices', () => import('./pages/bench').then(m => m.Bench)),
  page('invoices/:id/match', 'Match', 'see_invoices', () => import('./pages/match').then(m => m.Match)),
  page('approvals', 'Approvals', 'approve', () => import('./pages/approvals').then(m => m.Approvals)),
  page('orders', 'Purchase orders', 'see_orders', () => import('./pages/orders').then(m => m.Orders)),
  page('orders/new', 'New order', 'edit_orders', () => import('./pages/order-new').then(m => m.OrderNew)),
  page('orders/:id', 'Order', 'see_orders', () => import('./pages/order').then(m => m.Order)),
  page('goods', 'Goods in', 'receive_goods', () => import('./pages/goods').then(m => m.Goods)),
  page('goods/:id', 'Receive goods', 'receive_goods', () => import('./pages/receive').then(m => m.Receive)),
  page('suppliers', 'Suppliers', 'see_suppliers', () => import('./pages/suppliers').then(m => m.Suppliers)),
  page('suppliers/:id', 'Supplier', 'see_suppliers', () => import('./pages/supplier').then(m => m.Supplier)),
  page('exports', 'Exports', 'export', () => import('./pages/exports').then(m => m.Exports)),
  page('insight', 'Insight', 'see_insight', () => import('./pages/insight').then(m => m.Insight)),
  page('insight/accuracy', 'Reading accuracy', 'see_insight', () => import('./pages/accuracy').then(m => m.Accuracy)),
  page('audit', 'Audit trail', 'see_audit', () => import('./pages/audit').then(m => m.Audit)),
  page('people', 'People and roles', 'see_people', () => import('./pages/people').then(m => m.People)),
  page('rules', 'Rules', 'see_rules', () => import('./pages/rules').then(m => m.Rules)),
  page('health', 'System health', 'see_health', () => import('./pages/health').then(m => m.Health)),
  page('account', 'Your account', 'self', () => import('./pages/account').then(m => m.Account)),
  { path: '**', redirectTo: '' },
];
