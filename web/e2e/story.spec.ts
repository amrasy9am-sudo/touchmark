import { test, expect, Page } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';

const enter = async (page: Page, who = /Aina/) => { await page.goto('/'); await page.getByRole('button', { name: who }).click(); await expect(page.locator('header.top')).toBeVisible(); };
const step = async (page: Page, name: string) => { await page.locator('tm-guide').getByRole('button', { name }).click(); };
const become = async (page: Page, who: string) => { await page.locator('header.top select').selectOption({ label: who }); await expect(page.locator('header.top .ini')).toHaveAttribute('aria-label', 'Your account, ' + who.split(',')[0]); };

test('the glove story, from a stopped invoice to a closed mark', async ({ page }) => {
  await enter(page);
  await step(page, 'Show me as Aina');
  await expect(page.getByText('10 cartons out of register')).toBeVisible();
  await expect(page.getByText('1,080.00').first()).toBeVisible();
  await step(page, 'Count them as Farid');
  await page.getByRole('button', { name: 'All 10 arrived' }).click();
  await page.getByRole('button', { name: 'Save and finish' }).click();
  await expect(page.getByText('SGG-20418 passes every check now')).toBeVisible();
  await step(page, 'Decide as Mei Ling');
  await page.getByRole('button', { name: 'Seri Gading Gloves' }).click();
  await expect(page.locator('#decide')).toContainText('RM 1,200.00');
  await page.locator('#decide').getByRole('button', { name: 'Approve', exact: true }).click();
  await expect(page.getByText(/Approved\. RM 1,200\.00/)).toBeVisible();
  await step(page, 'Open the audit trail');
  await page.getByRole('button', { name: /Cheat/ }).click();
  const entry = /Entry (\d+)/.exec(await page.getByText(/was changed directly in the database/).innerText())![1];
  await page.getByRole('button', { name: 'Verify the chain' }).click();
  await expect(page.getByText(`The chain is broken at entry ${entry}.`)).toBeVisible();
  await page.getByRole('button', { name: 'Put the entry back' }).click();
  await expect(page.getByText('The chain is whole.')).toBeVisible();
  await step(page, 'See the record');
  await expect(page.getByText('Approved by Tan Mei Ling')).toBeVisible();
});

test('a file dropped in is read, checked and sent on without a person', async ({ page }) => {
  await enter(page);
  await page.goto('/invoices/add');
  await page.getByRole('button', { name: /Everything agrees/ }).click();
  await expect(page.locator('.file').filter({ hasText: 'USS-1700' })).toContainText('Read and checked', { timeout: 30_000 });
});

test('the reading bench can be finished with the keyboard alone', async ({ page }) => {
  await enter(page);
  await page.goto('/invoices'); await page.getByRole('link', { name: 'TGL-33O1' }).or(page.getByRole('link', { name: 'TGL-3301' })).first().click();
  if (!/read$/.test(page.url())) await page.getByRole('link', { name: 'Confirm the reading' }).click();
  await expect(page.locator('#f-invoice_number')).toBeFocused();
  await page.keyboard.type('TGL-3301'); await page.keyboard.press('Enter');
  await expect(page.locator('#f-delivery')).toBeFocused(); await page.keyboard.press('Enter');
  await expect(page.getByText('Every field is settled')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Confirm and run checks' })).toBeFocused(); await page.keyboard.press('Enter');
  await expect(page.getByText(/with the approver now/)).toBeVisible();
});

test('a changed bank account needs two people, evidence and a day', async ({ page }) => {
  await enter(page, /Mei Ling/);
  await page.goto('/invoices'); await page.getByRole('link', { name: 'PMT-0388' }).click();
  await page.getByRole('link', { name: /Settle the difference/ }).or(page.getByRole('button', { name: 'Start the bank change' })).first().click();
  if (await page.getByRole('button', { name: 'Start the bank change' }).isVisible().catch(() => false)) await page.getByRole('button', { name: 'Start the bank change' }).click();
  else await page.getByRole('button', { name: 'Start the bank change' }).click();
  await page.getByRole('button', { name: 'Record the call' }).click(); await page.getByRole('dialog').getByRole('textbox').fill('Puan Salmah confirms they moved'); await page.getByRole('dialog').getByRole('button', { name: 'Save the call' }).click();
  await page.getByRole('button', { name: 'Record it' }).click(); await page.getByRole('dialog').getByRole('textbox').fill('Bank letter, 22 December'); await page.getByRole('dialog').getByRole('button', { name: 'Save it' }).click();
  await page.getByRole('button', { name: 'Agree', exact: true }).click();
  await expect(page.getByText(/second person|someone else|other than|called/i).first()).toBeVisible();
  const url = page.url(); await become(page, 'Suresh Nair, finance director'); await page.goto(url);
  await page.getByRole('button', { name: 'Agree', exact: true }).click(); await page.getByRole('button', { name: 'Demo: skip the wait' }).click();
  await expect(page.getByRole('heading', { name: 'The new account is live' })).toBeVisible();
});

test('a passkey, once registered, is asked for', async ({ page, context }) => {
  const cdp = await context.newCDPSession(page); await cdp.send('WebAuthn.enable');
  await cdp.send('WebAuthn.addVirtualAuthenticator', { options: { protocol: 'ctap2', transport: 'internal', hasResidentKey: true, hasUserVerification: true, isUserVerified: true, automaticPresenceSimulation: true } });
  await enter(page, /Mei Ling/); await page.goto('/account'); await page.getByRole('button', { name: 'Register a passkey' }).click(); await expect(page.getByText('Passkey registered')).toBeVisible();
  await page.goto('/approvals'); await page.getByRole('button', { name: 'Approve with passkey' }).click(); await expect(page.getByText(/^Approved\. RM/)).toBeVisible();
});

test('a link to someone else’s company shows nothing', async ({ page, browser }) => {
  await enter(page); await page.goto('/invoices'); await page.getByRole('link', { name: 'SGG-20418' }).click(); await expect(page).toHaveURL(/invoices\/.+-/); const url = page.url();
  const other = await (await browser.newContext()).newPage(); await enter(other); await other.goto(url); await expect(other.getByText(/was not found/i)).toBeVisible();
});

test('every page is accessible and quiet', async ({ page }) => {
  const errors: string[] = []; page.on('console', m => { if (m.type() === 'error' && !/401/.test(m.text())) errors.push(m.text()); }); page.on('pageerror', e => errors.push(e.message));
  test.setTimeout(180_000); await page.goto('/'); const bad: string[] = [];
  const check = async (at: string) => { const r = await new AxeBuilder({ page }).withTags(['wcag2a', 'wcag2aa', 'wcag21aa']).analyze(); for (const v of r.violations) bad.push(`${at}: ${v.id}, ${v.nodes.slice(0, 2).map(n => n.target.join(' ') + ' ' + (n.any[0]?.message ?? '')).join(' | ')}`); };
  await check('welcome'); await enter(page);
  const visit = async (paths: string[]) => { for (const p of paths) { await page.goto(p); await page.locator('h1').first().waitFor(); await check(p); } };
  await visit(['/today', '/invoices', '/invoices/add', '/invoices/on-hold', '/orders', '/orders/new', '/suppliers', '/exports', '/insight', '/insight/accuracy']);
  await page.goto('/invoices'); await page.getByRole('link', { name: 'SGG-20418' }).click(); await page.locator('h1').waitFor(); await check('record'); await page.goto(page.url().replace(/\/match$/, '') + '/match'); await page.locator('h1').waitFor(); await check('match');
  await become(page, 'Farid Osman, storekeeper'); await visit(['/goods']); await page.locator('.g a').first().click(); await page.locator('.count').first().waitFor(); await check('receive');
  await become(page, 'Tan Mei Ling, finance manager'); await visit(['/approvals', '/audit', '/rules']);
  await become(page, 'Haziq Roslan, administrator'); await visit(['/people', '/health', '/account']);
  expect(bad).toEqual([]); expect(errors).toEqual([]);
});
