import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { createComponentFactory, Spectator } from '@ngneat/spectator/jest';
import { ProductsStore } from '@ims/features/catalog';
import { StockStore } from '@ims/features/stock';
import { ProductStockPageComponent } from './product-stock.component';

const PRODUCT_ID = 'abcdef01-2345-4678-89ab-cdef01234567';
const OTHER_ID = 'abcdef01-2345-4678-89ab-cdef01234568';

describe('ProductStockPageComponent follows the URL', () => {
  let spectator: Spectator<ProductStockPageComponent>;
  const productLoad = jest.fn();
  const stockLoad = jest.fn();
  const ledgerLoad = jest.fn();
  const $product = signal<{ id: string; name: string; sku: string } | undefined>(undefined);
  const $stock = signal<unknown>(undefined);
  const $stockOf = signal<string | undefined>(undefined);
  const $stockLoading = signal(false);
  const $stockFailed = signal(false);
  const $ledger = signal<unknown>(undefined);
  const $ledgerOf = signal<{ productId?: string; sourceDocId?: string } | undefined>(undefined);
  const createComponent = createComponentFactory({
    component: ProductStockPageComponent,
    detectChanges: false,
    providers: [
      provideRouter([]),
      {
        provide: ProductsStore,
        useValue: { detail: { $data: $product, load: productLoad } }
      },
      {
        provide: StockStore,
        useValue: {
          productStock: {
            $data: $stock,
            $loadedQuery: $stockOf,
            $isLoading: $stockLoading,
            $isFailed: $stockFailed,
            load: stockLoad
          },
          ledger: {
            $data: $ledger,
            $loadedQuery: $ledgerOf,
            $isLoading: signal(false),
            $isFailed: signal(false),
            load: ledgerLoad,
            reload: jest.fn()
          }
        }
      }
    ]
  });

  async function settle(): Promise<void> {
    spectator.detectChanges();
    await spectator.fixture.whenStable();
    spectator.detectChanges();
  }

  beforeEach(() => {
    productLoad.mockClear();
    stockLoad.mockClear();
    ledgerLoad.mockClear();
    $product.set(undefined);
    $stock.set(undefined);
    $stockOf.set(undefined);
    $stockLoading.set(false);
    $stockFailed.set(false);
    $ledger.set(undefined);
    $ledgerOf.set(undefined);
  });

  it('loads the product, its stock and its ledger by the GUID in the URL, lower-cased', async () => {
    spectator = createComponent({ props: { productId: PRODUCT_ID.toUpperCase() } as never });
    await settle();

    expect(productLoad).toHaveBeenCalledWith(PRODUCT_ID);
    expect(stockLoad).toHaveBeenCalledWith(PRODUCT_ID);
    expect(ledgerLoad).toHaveBeenCalledWith(expect.objectContaining({ productId: PRODUCT_ID }));
  });

  describe('what the store still holds', () => {
    const NO_STOCK = 'No stock for this product';

    function hold(productId: string): void {
      $product.set({ id: productId, name: 'Blue paint', sku: 'BLUE-1' });
      $stock.set({
        items: [
          {
            warehouseId: 'w',
            warehouseName: 'North store',
            qtyOnHand: 7,
            uomCode: 'PCS',
            safetyStock: 0
          }
        ]
      });
      $stockOf.set(productId);
      $ledger.set({
        items: [
          { sourceDocNo: 'RCV-WH01-2612-0001', sourceDocId: 'd', qtyDelta: 7, user: 'clerk' }
        ],
        page: 1,
        pageSize: 25,
        total: 1
      });
      $ledgerOf.set({ productId });
    }

    async function open(): Promise<string> {
      spectator = createComponent({ props: { productId: PRODUCT_ID } as never });
      await settle();
      return spectator.element.textContent ?? '';
    }

    it('of another product is not shown under this one: no name, stock or movement', async () => {
      hold(OTHER_ID);
      $stockLoading.set(true);
      const text = await open();

      expect(text).not.toContain('Blue paint');
      expect(text).not.toContain('BLUE-1');
      expect(text).not.toContain('North store');
      expect(text).not.toContain('RCV-WH01-2612-0001');
      expect(spectator.query('app-pager')).toBeNull();
    });

    it('of a document (its movements share the loader) is not shown as the movements of the product', async () => {
      hold(PRODUCT_ID);
      $ledgerOf.set({ sourceDocId: 'd' });

      expect(await open()).not.toContain('RCV-WH01-2612-0001');
    });

    it('of this product stays on screen while it is read again', async () => {
      hold(PRODUCT_ID);
      const text = await open();

      expect(text).toContain('Blue paint');
      expect(text).toContain('North store');
      expect(text).toContain('RCV-WH01-2612-0001');
    });

    it.each([
      ['is still loading', () => $stockLoading.set(true)],
      ['could not be read', () => $stockFailed.set(true)]
    ])('says nothing about no stock when the stock %s', async (_, state) => {
      state();

      expect(await open()).not.toContain(NO_STOCK);
    });

    it('says there is no stock when the answer for this product is empty', async () => {
      $stock.set({ items: [] });
      $stockOf.set(PRODUCT_ID);

      expect(await open()).toContain(NO_STOCK);
    });
  });

  it('an old numeric bookmark is a not-found page and makes no request', async () => {
    spectator = createComponent({ props: { productId: '123' } as never });
    await settle();

    expect(productLoad).not.toHaveBeenCalled();
    expect(stockLoad).not.toHaveBeenCalled();
    expect(ledgerLoad).not.toHaveBeenCalled();
    expect(spectator.query('h1')?.textContent).toContain('Page not found');
    expect(spectator.query('app-table')).toBeNull();
  });
});
