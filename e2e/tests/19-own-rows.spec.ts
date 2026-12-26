import type { Page } from '@playwright/test';
import { expect, test } from '../src/fixtures';
import { DocumentListPage } from '../src/pages/documents';

/** A slow connection: every call that matches waits before it goes out. */
async function slowDown(page: Page, url: RegExp): Promise<void> {
  await page.route(url, async route => {
    await new Promise(resolve => setTimeout(resolve, 2500));
    await route.continue();
  });
}

test.describe('A page shows only its own rows while it loads', () => {
  test('given the receipts on screen and a slow connection, when staff opens Issues, then no receipt stands under the title Issues', async ({
    page,
    signIn,
    shell,
    api
  }) => {
    const product = await api().createProduct();
    const receipt = await api('staff').createDocument('receipts', [
      { productId: product.id, qty: 1 }
    ]);
    await signIn('staff');
    await new DocumentListPage(page, 'receipts').open();
    const row = page.getByRole('row').filter({ hasText: receipt.no });
    await expect(row).toBeVisible();
    await slowDown(page, /\/api\/documents\?/);

    await shell.nav.getByRole('link', { name: 'Issues' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Issues' })).toBeVisible();
    // Checked while the issues are still on their way: the old rows would stand here for 2.5 seconds.
    await expect(page.locator('[aria-busy=true]').first()).toBeAttached();
    expect(await row.count()).toBe(0);
  });

  test('given the stock page of one product and a slow connection, when another product is opened, then the first one is gone at once', async ({
    page,
    signIn,
    api
  }) => {
    const first = await api().createProduct();
    const second = await api().createProduct();
    await signIn('supervisor');
    const go = (id: string): Promise<void> =>
      page.evaluate(target => {
        window.history.pushState(null, '', target);
        window.dispatchEvent(new PopStateEvent('popstate', { state: null }));
      }, `/stock/${id}`);
    await go(first.id);
    await expect(page.getByRole('heading', { level: 1, name: first.name })).toBeVisible();
    await page.getByRole('link', { name: 'Stock', exact: true }).first().click();
    await expect(page).toHaveURL(/\/stock$/);
    await slowDown(page, /\/api\/(products|stock)\b/);

    await go(second.id);
    await expect(page.getByRole('heading', { level: 2, name: 'Stock ledger' })).toBeVisible();
    await expect(page.getByText(first.sku)).toHaveCount(0, { timeout: 500 });
    await expect(page.getByText('No stock for this product.')).toHaveCount(0, { timeout: 500 });
    await expect(page.getByRole('heading', { level: 1, name: second.name })).toBeVisible();
  });

  test('given a scrolled list, when staff opens a document and goes Back on a slow connection, then the list is still at the same place', async ({
    page,
    signIn,
    api
  }) => {
    await page.setViewportSize({ width: 360, height: 740 });
    const product = await api().createProduct();
    let last = '';
    for (let i = 0; i < 12; i++) {
      last = (await api('staff').createDocument('receipts', [{ productId: product.id, qty: 1 }]))
        .no;
    }
    await signIn('staff');
    await new DocumentListPage(page, 'receipts').open();
    await expect(page.getByRole('row').filter({ hasText: last })).toBeVisible();
    const target = page.getByRole('row').nth(9);
    await target.scrollIntoViewIfNeeded();
    const before = await page.evaluate(() => Math.round(window.scrollY));
    expect(before).toBeGreaterThan(300);
    await target.getByRole('link').first().click();
    await expect(page).toHaveURL(/\/receipts\/[0-9a-f-]{36}$/);
    await slowDown(page, /\/api\/documents\?/);

    await page.goBack();
    await expect(page).toHaveURL(/\/receipts$/);
    await expect.poll(() => page.evaluate(() => Math.round(window.scrollY))).toBe(before);
  });
});
