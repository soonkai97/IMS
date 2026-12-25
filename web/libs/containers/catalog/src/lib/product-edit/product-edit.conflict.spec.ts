import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { createComponentFactory, Spectator } from '@ngneat/spectator/jest';
import { errorInterceptor, ifMatchInterceptor } from '@ims/core/http';
import { PermissionService } from '@ims/core/identity';
import { ToastService } from '@ims/core/notification';
import { CatalogStore, ProductsStore } from '@ims/features/catalog';
import { ProductEditPageComponent } from './product-edit.component';

const ID = '00000000-0000-4000-8000-000000000009';
const UNIT = '00000000-0000-4000-8000-0000000000aa';
const URL = `/api/products/${ID}`;

const PRODUCT = {
  id: ID,
  sku: 'TEA-1',
  name: 'Tea',
  baseUomId: UNIT,
  baseUomCode: 'PCS',
  safetyStock: 5,
  isActive: true,
  barcodes: ['9501234'],
  conversions: [],
  concurrencyToken: 'AAAA'
};

const STALE = {
  status: 409,
  title: 'Conflict',
  code: 'document_changed',
  detail: 'TEA-1 was changed by someone else since you opened it.'
};

/** The page with the real store and the real interceptors: what a refused save shows, and what happens to the typed input. */
describe('ProductEditPageComponent: a save the API refuses with 409', () => {
  let spectator: Spectator<ProductEditPageComponent>;
  let http: HttpTestingController;
  const createComponent = createComponentFactory({
    component: ProductEditPageComponent,
    detectChanges: false,
    providers: [
      provideRouter([{ path: 'products/:id', children: [] }]),
      provideHttpClient(withInterceptors([errorInterceptor, ifMatchInterceptor])),
      provideHttpClientTesting(),
      { provide: PermissionService, useValue: { has: () => true } },
      {
        provide: CatalogStore,
        useValue: { ensureLoaded: jest.fn(), $units: signal([]), $categories: signal([]) }
      }
    ]
  });

  const text = () => spectator.element.textContent ?? '';
  const toasts = () =>
    spectator
      .inject(ToastService)
      .$toasts()
      .map(toast => toast.message);
  const form = () => spectator.component.form;

  async function settle(): Promise<void> {
    spectator.detectChanges();
    await spectator.fixture.whenStable();
    spectator.detectChanges();
  }

  /** Answers the one open call and waits until the store has read the body (a Blob, read in the background). */
  async function answer(
    method: string,
    body: object,
    status = 200,
    url = URL
  ): Promise<string | null> {
    const call = http.expectOne(request => request.method === method && request.url.endsWith(url));
    call.flush(new Blob([JSON.stringify(body)]), { status, statusText: String(status) });
    const store = spectator.inject(ProductsStore);
    while (store.detail.$isLoading() || store.save.$isRunning()) {
      await new Promise(resolve => setTimeout(resolve));
    }
    await settle();
    return call.request.headers.get('If-Match');
  }

  async function openAndType(): Promise<void> {
    spectator = createComponent({ props: { id: ID } as never });
    http = spectator.inject(HttpTestingController);
    await settle();
    await answer('GET', PRODUCT);
    form().controls.name.setValue('Green tea');
    form().controls.barcodes.setValue(['9501234', '777']);
    form().markAsDirty();
  }

  const button = (label: string) =>
    [...spectator.element.querySelectorAll('button')].find(
      item => item.textContent?.trim() === label
    );

  const typedIsKept = () => {
    expect(form().controls.name.value).toBe('Green tea');
    expect(form().controls.barcodes.value).toEqual(['9501234', '777']);
    expect(spectator.component.hasUnsavedChanges()).toBe(true);
  };

  afterEach(() => http.verify());

  it.each(['SKU TEA-2 already exists.', 'Barcode 777 is already used by another product.'])(
    'a taken SKU or barcode is told once, in the sentence of the API, and the form stays: %s',
    async detail => {
      await openAndType();

      spectator.component.onSave();
      await answer('PUT', { status: 409, title: 'Conflict', detail }, 409);

      expect(toasts()).toEqual([detail]);
      expect(text()).not.toContain('changed since you opened it');
      typedIsKept();
    }
  );

  it('a taken SKU on a new product is told once too', async () => {
    spectator = createComponent();
    http = spectator.inject(HttpTestingController);
    await settle();
    form().patchValue({ sku: 'TEA-2', name: 'Tea', baseUomId: UNIT });

    spectator.component.onSave();
    await answer(
      'POST',
      { status: 409, detail: 'SKU TEA-2 already exists.' },
      409,
      '/api/products'
    );

    expect(toasts()).toEqual(['SKU TEA-2 already exists.']);
    expect(form().controls.sku.value).toBe('TEA-2');
  });

  it('a save sends the version the person opened, and the next save the version the last one returned', async () => {
    await openAndType();

    spectator.component.onSave();
    expect(await answer('PUT', { ...PRODUCT, name: 'Green tea', concurrencyToken: 'BBBB' })).toBe(
      '"AAAA"'
    );
    form().controls.name.setValue('Black tea');
    spectator.component.onSave();

    expect(await answer('PUT', { ...PRODUCT, name: 'Black tea' })).toBe('"BBBB"');
  });

  it('a stale copy shows who is out of date and a Reload button, once, and keeps what was typed', async () => {
    await openAndType();

    spectator.component.onSave();
    await answer('PUT', STALE, 409);

    const banner = spectator.query('app-banner[role="alert"]');
    expect(banner?.textContent).toContain('TEA-1 changed since you opened it');
    expect(banner?.textContent).toContain(
      'Someone else changed this product. Reload to see the latest version. Your changes were not saved.'
    );
    expect(spectator.queryAll('app-banner').length).toBe(1);
    expect(toasts()).toEqual([]);
    expect(button('Save')?.disabled).toBe(true);
    typedIsKept();
  });

  it('a double tap on Save sends one save, so nobody is warned about their own', async () => {
    await openAndType();

    spectator.component.onSave();
    spectator.component.onSave();

    await answer('PUT', { ...PRODUCT, name: 'Green tea', concurrencyToken: 'BBBB' });
    expect(text()).not.toContain('changed since you opened it');
  });

  it('nothing is sent while the copy is stale, not even by Enter in a field', async () => {
    await openAndType();
    spectator.component.onSave();
    await answer('PUT', STALE, 409);

    spectator.component.onSave();
    await settle();

    http.expectNone(request => request.method === 'PUT');
    typedIsKept();
  });

  it('Reload brings the version of the other person, and the next save goes from there', async () => {
    await openAndType();
    spectator.component.onSave();
    await answer('PUT', STALE, 409);

    button('Reload')?.click();
    await settle();
    await answer('GET', { ...PRODUCT, name: 'Oolong', concurrencyToken: 'CCCC' });

    expect(form().controls.name.value).toBe('Oolong');
    expect(form().controls.barcodes.value).toEqual(['9501234']);
    expect(spectator.component.hasUnsavedChanges()).toBe(false);
    expect(text()).not.toContain('changed since you opened it');
    spectator.component.onSave();
    expect(await answer('PUT', PRODUCT)).toBe('"CCCC"');
  });

  it('a Reload that fails leaves the typed input where it was', async () => {
    await openAndType();
    spectator.component.onSave();
    await answer('PUT', STALE, 409);

    button('Reload')?.click();
    await settle();
    await answer('GET', { status: 500, detail: 'Something went wrong.' }, 500);

    typedIsKept();
  });

  it('a product that could not be loaded is not saved: there is no version to save from', async () => {
    spectator = createComponent({ props: { id: ID } as never });
    http = spectator.inject(HttpTestingController);
    await settle();
    await answer('GET', { status: 500, detail: 'Something went wrong.' }, 500);
    form().patchValue({ sku: 'TEA-1', name: 'Tea', baseUomId: UNIT });

    spectator.component.onSave();
    await settle();

    http.expectNone(request => request.method === 'PUT');
  });
});
