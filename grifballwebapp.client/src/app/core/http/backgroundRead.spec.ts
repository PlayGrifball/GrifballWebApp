import { HttpContext } from '@angular/common/http';
import { of } from 'rxjs';
import { BACKGROUND_READ, backgroundRead, pollQuietly } from './backgroundRead';

describe('backgroundRead', () => {
  it('marks its context as a background read, and a plain one is not', () => {
    expect(backgroundRead().get(BACKGROUND_READ)).toBeTrue();
    expect(new HttpContext().get(BACKGROUND_READ)).toBeFalse();
  });

  it('pollQuietly reads once for the user, then every delay in the background', async () => {
    const seen: (boolean | undefined)[] = [];
    const sub = pollQuietly(context => {
      seen.push(context?.get(BACKGROUND_READ));
      return of(1);
    }, 10).subscribe();
    expect(seen).toEqual([undefined]);
    await new Promise(resolve => setTimeout(resolve, 100));
    sub.unsubscribe();
    expect(seen.length).toBeGreaterThan(2);
    expect(seen.slice(1).every(x => x === true)).toBeTrue();
  });
});
