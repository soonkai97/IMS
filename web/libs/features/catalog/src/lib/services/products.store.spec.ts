import { HttpContext } from '@angular/common/http';
import { createServiceFactory, mockProvider, SpectatorService } from '@ngneat/spectator/jest';
import { firstValueFrom, of } from 'rxjs';
import { ProductDto, ProductSaveRequest, ProductsClient } from '@ims/api';
import { IF_MATCH, isHandledInline } from '@ims/core/http';
import { HTTP_STATUS } from '@ims/models';
import { ProductsStore, toProductRef } from './products.store';

const ID = '00000000-0000-4000-8000-000000000009';
const PRODUCT = { id: ID, sku: 'TEA-1', concurrencyToken: 'AAAA' } as ProductDto;
const FRESH = { ...PRODUCT, concurrencyToken: 'BBBB' } as ProductDto;
const BODY: ProductSaveRequest = {
  sku: 'TEA-1',
  name: 'Tea',
  baseUomId: 'u',
  safetyStock: 0,
  isActive: true,
  categoryId: undefined,
  barcodes: [],
  conversions: []
};

describe('ProductsStore: save', () => {
  let spectator: SpectatorService<ProductsStore>;
  const createService = createServiceFactory({
    service: ProductsStore,
    providers: [mockProvider(ProductsClient)]
  });
  const client = () => spectator.inject(ProductsClient);

  beforeEach(() => {
    spectator = createService();
    client().create.mockReturnValue(of(FRESH));
    client().update.mockReturnValue(of(FRESH));
  });

  it('replaces a product with the version the person opened (If-Match) and keeps the answer as the opened one', async () => {
    await firstValueFrom(spectator.service.save.run({ ref: toProductRef(PRODUCT), body: BODY }));

    const [id, body, context] = client().update.mock.calls[0];
    expect([id, body]).toEqual([ID, BODY]);
    expect((context as HttpContext).get(IF_MATCH)).toBe('AAAA');
    expect(spectator.service.detail.$data()).toBe(FRESH);
  });

  it('creates a product without a token', async () => {
    await firstValueFrom(spectator.service.save.run({ body: BODY }));

    expect(client().update).not.toHaveBeenCalled();
    expect((client().create.mock.calls[0][1] as HttpContext).get(IF_MATCH)).toBeUndefined();
  });

  it('leaves a 409 to the page in both cases, and only a 409', async () => {
    await firstValueFrom(spectator.service.save.run({ body: BODY }));
    await firstValueFrom(spectator.service.save.run({ ref: toProductRef(PRODUCT), body: BODY }));

    for (const context of [client().create.mock.calls[0][1], client().update.mock.calls[0][2]]) {
      expect(isHandledInline(context as HttpContext, HTTP_STATUS.Conflict)).toBe(true);
      expect(isHandledInline(context as HttpContext, HTTP_STATUS.Forbidden)).toBe(false);
    }
  });
});
