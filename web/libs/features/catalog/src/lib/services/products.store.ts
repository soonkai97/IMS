import { HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, tap } from 'rxjs';
import {
  PagedResultOfProductDto,
  ProductDto,
  ProductLookupResult,
  ProductSaveRequest,
  ProductSort,
  ProductsClient
} from '@ims/api';
import { HANDLED_INLINE, withIfMatch } from '@ims/core/http';
import { HTTP_STATUS, PagedQuery, PublicId } from '@ims/models';
import { ApiCommand, QueryLoader } from '@ims/utils';

export interface ProductQuery extends PagedQuery {
  readonly search?: string;
  readonly categoryId?: PublicId;
  readonly active?: boolean;
  readonly sortBy?: ProductSort;
}

/** The product a save replaces and the version the person opened: the server refuses with 409 when it changed since. */
export interface ProductRef {
  readonly id: PublicId;
  readonly concurrencyToken: string;
}

/** Save: without `ref` the product is created, with one it is replaced (If-Match) from the version the person opened. */
export interface SaveProductArgs {
  readonly ref?: ProductRef;
  readonly body: ProductSaveRequest;
}

export function toProductRef(product: ProductDto): ProductRef {
  return { id: product.id, concurrencyToken: product.concurrencyToken };
}

const PICKER_RESULT_COUNT = 8;
/** The page tells a stale copy (a banner with Reload) from a taken SKU or barcode, so the interceptor raises no toast for a 409. */
const SHOWN_BY_PAGE = [HTTP_STATUS.Conflict];

@Injectable({ providedIn: 'root' })
export class ProductsStore {
  private readonly client = inject(ProductsClient);

  readonly list = new QueryLoader<ProductQuery, PagedResultOfProductDto>(query =>
    this.client.list(
      query.search,
      query.categoryId,
      query.active,
      query.page,
      query.pageSize,
      query.sortBy,
      query.desc
    )
  );
  readonly detail = new QueryLoader<PublicId, ProductDto>(id => this.client.get(id));
  /** Exclusive: a second tap would send the version the first save just replaced, and warn the person about their own change. */
  readonly save = new ApiCommand<SaveProductArgs, ProductDto>(args => {
    const context = (args.ref ? withIfMatch(args.ref.concurrencyToken) : new HttpContext()).set(
      HANDLED_INLINE,
      SHOWN_BY_PAGE
    );
    return (
      args.ref
        ? this.client.update(args.ref.id, args.body, context)
        : this.client.create(args.body, context)
    ).pipe(tap(product => this.detail.$data.set(product)));
  }, true);

  /** Type-ahead for product pickers: active products only. */
  search(term: string): Observable<PagedResultOfProductDto> {
    return this.client.list(term, undefined, true, 1, PICKER_RESULT_COUNT);
  }

  /** Exact SKU or barcode (scanner input). An unknown code is `{ found: false }`, not an error. */
  lookup(code: string): Observable<ProductLookupResult> {
    return this.client.lookup(code);
  }
}
