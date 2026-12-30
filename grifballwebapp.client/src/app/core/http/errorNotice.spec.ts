import { HttpClient, provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar } from '@angular/material/snack-bar';
import { backgroundRead } from './backgroundRead';
import { TELEMETRY_URL } from '../telemetry/browserTelemetry';
import { errorNoticeInterceptor, SERVER_UNREACHABLE } from './errorNotice';

const TRACE = '0af7651916cd43dd8448eb211c80319c';
const traceparent = `00-${TRACE}-b7ad6b7169203331-01`;
const NOTICE = `Something went wrong. (500) Trace ID: ${TRACE}`;

describe('errorNoticeInterceptor', () => {
  let client: HttpClient;
  let http: HttpTestingController;
  let snackBar: MatSnackBar;
  let clipboardBefore: PropertyDescriptor | undefined;
  let write: jasmine.Spy;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr(), withInterceptors([errorNoticeInterceptor])), provideHttpClientTesting()],
    });
    client = TestBed.inject(HttpClient);
    http = TestBed.inject(HttpTestingController);
    snackBar = TestBed.inject(MatSnackBar);
    // The spec's own clipboard, taken away after: another spec may have left one on navigator
    clipboardBefore = Object.getOwnPropertyDescriptor(navigator, 'clipboard');
    write = jasmine.createSpy('writeText').and.resolveTo();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: write }, configurable: true });
  });

  afterEach(() => {
    http.verify();
    if (clipboardBefore)
      Object.defineProperty(navigator, 'clipboard', clipboardBefore);
    else
      delete (navigator as { clipboard?: Clipboard }).clipboard;
  });

  /** What the snack bar open now says, and its button. */
  const shown = () => snackBar._openedSnackBarRef?.instance.data as { message: string; action: string } | undefined;
  /** The notice opens once the snack bar's code has loaded, and a closed one takes a moment to go. */
  const settled = () => new Promise(resolve => setTimeout(resolve, 300));

  function fail(method: 'GET' | 'POST', url: string, status: number, body: object | string | null = null, headers: Record<string, string> = {}): void {
    client.request(method, url).subscribe({ error: () => undefined });
    const request = http.expectOne(url);
    if (status === 0)
      request.error(new ProgressEvent('error'));
    else
      request.flush(body, { status, statusText: 'Failed', headers });
  }

  const failTraced = (url = '/api/x') => fail('POST', url, 500, null, { traceresponse: traceparent });

  it('shows a server error with its trace ID, copies the ID, and is done', async () => {
    fail('POST', '/api/x', 500, { detail: 'An unexpected error occurred.' }, { traceresponse: traceparent });
    await settled();
    expect(shown()).toEqual(jasmine.objectContaining({ message: `An unexpected error occurred. (500) Trace ID: ${TRACE}`, action: 'Copy trace ID' }));

    snackBar._openedSnackBarRef!.dismissWithAction();
    await settled();
    expect(write).toHaveBeenCalledOnceWith(TRACE);
    expect(shown()).toBeUndefined();
  });

  it("takes the trace ID from the problem's traceId when there is no header", async () => {
    fail('GET', '/api/x', 503, { title: 'Unavailable', traceId: traceparent });
    await settled();

    expect(shown()?.message).toBe(`Unavailable (503) Trace ID: ${TRACE}`);
  });

  it("does not show a proxy's own page or text", async () => {
    fail('GET', '/api/x', 502, '<html><body>Bad gateway at /api/x?token=abc</body></html>');
    await settled();

    expect(shown()).toEqual(jasmine.objectContaining({ message: 'Something went wrong. (502)', action: 'Close' }));
    snackBar._openedSnackBarRef!.dismissWithAction();
    await settled();
    expect(shown()).toBeUndefined();
  });

  it('shows nothing for a background read that gets a 5xx, and still does for the same read without the mark', async () => {
    client.get('/api/x', { context: backgroundRead() }).subscribe({ error: () => undefined });
    http.expectOne('/api/x').flush(null, { status: 503, statusText: 'Unavailable', headers: { traceresponse: traceparent } });
    await settled();
    expect(shown()).toBeUndefined();

    fail('GET', '/api/x', 503, null, { traceresponse: traceparent });
    await settled();
    expect(shown()?.message).toBe(`Something went wrong. (503) Trace ID: ${TRACE}`);
  });

  it('says a save got no answer, on a hidden page too', async () => {
    spyOnProperty(document, 'visibilityState').and.returnValue('hidden');
    fail('POST', '/api/x', 0);
    await settled();

    expect(shown()?.message).toBe(SERVER_UNREACHABLE);
  });

  it('says nothing of a refusal, a read with no answer, or the telemetry', async () => {
    fail('POST', '/api/x', 403);
    fail('GET', '/api/x', 0);
    fail('POST', TELEMETRY_URL, 500);
    await settled();

    expect(shown()).toBeUndefined();
  });

  it('comes back after another snack bar takes its place, a later failure notwithstanding', async () => {
    failTraced();
    await settled();

    // A second failure, and its caller's own snack bar
    fail('POST', '/api/y', 500);
    snackBar.open('Failed to save', 'Close');
    await settled();
    expect(shown()?.message).toBe('Failed to save');

    snackBar.dismiss();
    await settled();
    expect(shown()?.message).toBe(NOTICE);
  });

  it('shows the next failure once the first notice is closed', async () => {
    failTraced();
    await settled();
    snackBar._openedSnackBarRef!.dismissWithAction();
    await settled();

    fail('POST', '/api/y', 502);
    await settled();
    expect(shown()?.message).toBe('Something went wrong. (502)');
  });

  it('keeps the trace ID on screen when it cannot be copied', async () => {
    write.and.rejectWith(new Error('refused'));
    failTraced();
    await settled();

    snackBar._openedSnackBarRef!.dismissWithAction();
    await settled();
    expect(shown()).toEqual(jasmine.objectContaining({ message: NOTICE, action: 'Close' }));
  });
});
