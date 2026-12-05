import { TestBed } from '@angular/core/testing';
import { ProfilePictureRefresh } from './profilePictureRefresh.service';

describe('ProfilePictureRefresh', () => {
  let refresh: ProfilePictureRefresh;

  beforeEach(() => refresh = TestBed.inject(ProfilePictureRefresh));

  it('replaces the browser\'s copy of a changed picture, then gives that user alone a new address', async () => {
    const fetched = spyOn(window, 'fetch').and.resolveTo(new Response());
    expect(refresh.version(7)).toBeNull();

    await refresh.changed(7);

    expect(fetched).toHaveBeenCalledOnceWith('/api/users/7/profile-picture', { cache: 'reload' });
    expect(refresh.version(7)).not.toBeNull();
    expect(refresh.version(8)).toBeNull();
  });

  it('still asks again on screen when the copy cannot be replaced', async () => {
    spyOn(window, 'fetch').and.rejectWith(new TypeError('offline'));

    await refresh.changed(7);

    expect(refresh.version(7)).not.toBeNull();
  });
});
