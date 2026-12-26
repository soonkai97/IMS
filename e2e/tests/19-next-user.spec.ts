import { expect, test } from '../src/fixtures';
import { loadPage, signInThroughForm } from '../src/pages/shell';

test.describe('The next user on the same device', () => {
  test('given an admin saw all receipts and signed out, when staff signs in on the same page and the connection is slow, then no row of the admin shows', async ({
    page,
    shell,
    api
  }) => {
    const product = await api().createProduct();
    const receipt = await api('admin').createDocument('receipts', [
      { productId: product.id, qty: 1 }
    ]);
    // Through the form on purpose: the scenario changes user in one tab, so no session of it may be kept under a role.
    await loadPage(page, '/login');
    await signInThroughForm(page, 'admin');
    await expect(shell.account).toBeVisible();
    await shell.nav.getByRole('link', { name: 'Receipts' }).click();
    await page.getByRole('tab', { name: 'All' }).click();
    const row = page.getByRole('row').filter({ hasText: receipt.no });
    await expect(row).toBeVisible();

    await shell.signOut();
    await expect(page).toHaveURL(/\/login/);
    await signInThroughForm(page, 'staff');
    await expect(shell.account).toBeVisible();
    await page.route(/\/api\/documents\?/, async route => {
      await new Promise(resolve => setTimeout(resolve, 2500));
      await route.continue();
    });
    await shell.nav.getByRole('link', { name: 'Receipts' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Receipts' })).toBeVisible();
    // Checked while the answer is still on its way: the old rows would stand here for 2.5 seconds.
    await expect(page.locator('[aria-busy=true]').first()).toBeAttached();
    expect(await row.count()).toBe(0);
  });
});
