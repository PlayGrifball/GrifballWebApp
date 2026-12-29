import { HttpContext } from '@angular/common/http';
import { fakeAsync, tick } from '@angular/core/testing';
import { of } from 'rxjs';
import { BACKGROUND_READ, backgroundRead, pollQuietly } from './backgroundRead';

describe('backgroundRead', () => {
  it('marks its context as a background read, and a plain one is not', () => {
    expect(backgroundRead().get(BACKGROUND_READ)).toBeTrue();
    expect(new HttpContext().get(BACKGROUND_READ)).toBeFalse();
  });

  it('pollQuietly reads once for the user, then every delay in the background', fakeAsync(() => {
    const seen: (boolean | undefined)[] = [];
    const sub = pollQuietly(context => {
      seen.push(context?.get(BACKGROUND_READ));
      return of(1);
    }, 1000).subscribe();
    expect(seen).toEqual([undefined]);
    tick(2000);
    expect(seen).toEqual([undefined, true, true]);
    sub.unsubscribe();
  }));
});
