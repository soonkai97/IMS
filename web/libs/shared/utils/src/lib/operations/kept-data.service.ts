import { Injectable } from '@angular/core';
import { Observable, Subject } from 'rxjs';

/**
 * Tells everything that keeps API data between pages to forget it, because the data belongs to a user who has left.
 * The stores are app-wide and a sign-out does not reload the page, so without this the next user on the same device sees the last
 * user's rows until their own arrive. Every `QueryLoader` listens by itself; a store that keeps API data in a signal of its own
 * listens too. The session owner (AuthService) is the only caller of `drop()`.
 */
@Injectable({ providedIn: 'root' })
export class KeptDataService {
  private readonly dropped = new Subject<void>();
  readonly dropped$: Observable<void> = this.dropped.asObservable();

  drop(): void {
    this.dropped.next();
  }
}
