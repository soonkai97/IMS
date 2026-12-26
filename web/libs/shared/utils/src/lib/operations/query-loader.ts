import { HttpContext } from '@angular/common/http';
import { DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Observable, Subject, catchError, switchMap, tap } from 'rxjs';
import { ApiOperation, IDLE_OPERATION, isFailure, isLoading } from '@ims/models';
import { KeptDataService } from './kept-data.service';
import { trackOperation } from './track-operation';

interface LoadRequest<Query> {
  readonly query: Query;
  readonly context?: HttpContext;
}

/**
 * Latest-wins loader for a read call: `load(query)` cancels the previous request, records the operation status and
 * keeps the last successful result in `$data`, with the query it answers in `$loadedQuery`. The result outlives the page and stays while
 * the next one loads, so a loader that serves several subjects (receipts and issues, one product and the next) needs that check: show
 * `$data` only when `$loadedQuery` is about the subject on screen. Create it in an injection context (field initializer).
 * The data is forgotten when the user changes (`KeptDataService`). `reset()` also cancels a request on its way.
 * `load(query, handledInline())` forwards an HttpContext to the call; `reload()` repeats it with the same context.
 */
export class QueryLoader<Query, Result> {
  readonly $data = signal<Result | undefined>(undefined);
  /** The query `$data` answers; not the one that is on its way. */
  readonly $loadedQuery = signal<Query | undefined>(undefined);
  readonly $operation = signal<ApiOperation>(IDLE_OPERATION);
  readonly $isLoading = computed(() => isLoading(this.$operation()));
  readonly $isFailed = computed(() => isFailure(this.$operation()));

  private readonly request$ = new Subject<LoadRequest<Query> | undefined>();
  private lastRequest: LoadRequest<Query> | undefined;

  constructor(
    private readonly fetch: (query: Query, context?: HttpContext) => Observable<Result>,
    destroyRef: DestroyRef = inject(DestroyRef)
  ) {
    this.request$
      .pipe(
        switchMap(request => (request === undefined ? EMPTY : this.answer(request))),
        takeUntilDestroyed(destroyRef)
      )
      .subscribe();
    inject(KeptDataService)
      .dropped$.pipe(takeUntilDestroyed(destroyRef))
      .subscribe(() => this.reset());
  }

  load(query: Query, context?: HttpContext): void {
    this.lastRequest = { query, context };
    this.request$.next(this.lastRequest);
  }

  reload(): void {
    if (!this.lastRequest) {
      return;
    }
    this.request$.next(this.lastRequest);
  }

  /** Forgets everything; the answer of a request on its way is dropped, so it cannot fill the loader again. */
  reset(): void {
    this.request$.next(undefined);
    this.lastRequest = undefined;
    this.$data.set(undefined);
    this.$loadedQuery.set(undefined);
    this.$operation.set(IDLE_OPERATION);
  }

  private answer({ query, context }: LoadRequest<Query>): Observable<Result> {
    return this.fetch(query, context).pipe(
      trackOperation(this.$operation),
      tap(result => {
        this.$data.set(result);
        this.$loadedQuery.set(query);
      }),
      catchError(() => EMPTY)
    );
  }
}
