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
  conversions: []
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
  async function answer(method: string, body: object, status = 200): Promise<void> {
    http
      .expectOne(request => request.method === method && request.url.endsWith(URL))
      .flush(new Blob([JSON.stringify(body)]), { status, statusText: String(status) });
    const store = spectator.inject(ProductsStore);
    while (store.detail.$isLoading() || store.save.$isRunning()) {
      await new Promise(resolve => setTimeout(resolve));
    }
    await settle();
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
});
