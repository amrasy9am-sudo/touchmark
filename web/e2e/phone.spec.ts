import { test, expect } from '@playwright/test';
test('nothing runs off the side of a phone', async ({ page }) => {
  await page.goto('/'); await page.getByRole('button', { name: /Mei Ling/ }).click(); await page.locator('header.top').waitFor(); const wide: string[] = [];
  for (const p of ['/today', '/invoices', '/approvals', '/orders', '/suppliers', '/exports', '/insight', '/audit', '/rules', '/invoices/on-hold']) { await page.goto(p); await page.locator('h1').first().waitFor(); const w = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth); if (w > 1) wide.push(`${p} by ${w}`); }
  expect(wide).toEqual([]);
});
test('an approver can decide on a phone', async ({ page }) => { await page.goto('/'); await page.getByRole('button', { name: /Suresh/ }).click(); await page.locator('header.top').waitFor(); await page.goto('/approvals'); await page.locator('#decide').getByRole('button', { name: 'Approve', exact: true }).click(); await expect(page.getByText(/^Approved\. RM/)).toBeVisible(); });
test('nothing covers the buttons of a decision', async ({ page }) => {
  await page.goto('/'); await page.getByRole('button', { name: /Suresh/ }).click(); await page.locator('header.top').waitFor(); await page.goto('/approvals');
  for (const name of ['Approve', 'Ask a question', 'Reject']) { const b = page.locator('#decide').getByRole('button', { name, exact: true }); await b.scrollIntoViewIfNeeded(); expect(await b.evaluate(e => { const r = e.getBoundingClientRect(); return [0.1, 0.5, 0.9].every(x => e.contains(document.elementFromPoint(r.left + r.width * x, r.top + r.height / 2))); }), name).toBe(true); }
});
