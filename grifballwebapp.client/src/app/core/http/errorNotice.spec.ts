import { HttpClient, provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MatSnackBar, MatSnackBarRef, TextOnlySnackBar } from '@angular/material/snack-bar';
import { Subject } from 'rxjs';
import { TELEMETRY_URL } from '../telemetry/browserTelemetry';
import { errorNoticeInterceptor, SERVER_UNREACHABLE } from './errorNotice';

const TRACE = '0af7651916cd43dd8448eb211c80319c';
const traceparent = `00-${TRACE}-b7ad6b7169203331-01`;

describe('errorNoticeInterceptor', () => {
  let client: HttpClient;
  let http: HttpTestingController;
  let open: jasmine.Spy;
  let action: Subject<void>;
  let dismissed: Subject<void>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr(), withInterceptors([errorNoticeInterceptor])), provideHttpClientTesting()],
    });
    client = TestBed.inject(HttpClient);
    http = TestBed.inject(HttpTestingController);
    action = new Subject<void>();
    dismissed = new Subject<void>();
    open = spyOn(TestBed.inject(MatSnackBar), 'open').and.returnValue({
      onAction: () => action.asObservable(),
      afterDismissed: () => dismissed.asObservable(),
    } as unknown as MatSnackBarRef<TextOnlySnackBar>);
  });

  afterEach(() => http.verify());

  /** The notice opens once the snack bar's code has loaded. */
  const settled = () => new Promise(resolve => setTimeout(resolve, 100));

  function fail(method: 'GET' | 'POST', url: string, status: number, body: object | null = null, headers: Record<string, string> = {}): void {
    client.request(method, url).subscribe({ error: () => undefined });
    const request = http.expectOne(url);
    if (status === 0)
      request.error(new ProgressEvent('error'));
    else
      request.flush(body, { status, statusText: 'Failed', headers });
  }

  it('shows a server error with its trace ID, and copies the ID', async () => {
    // The spec's own clipboard, taken away after: another spec may have left one on navigator
    const before = Object.getOwnPropertyDescriptor(navigator, 'clipboard');
    const write = jasmine.createSpy('writeText').and.resolveTo();
    Object.defineProperty(navigator, 'clipboard', { value: { writeText: write }, configurable: true });
    fail('POST', '/api/x', 500, { detail: 'An unexpected error occurred.' }, { traceresponse: traceparent });
    await settled();

    expect(open).toHaveBeenCalledOnceWith(`An unexpected error occurred. (500) Trace ID: ${TRACE}`, 'Copy trace ID', { duration: 0 });
    action.next();
    expect(write).toHaveBeenCalledOnceWith(TRACE);

    if (before)
      Object.defineProperty(navigator, 'clipboard', before);
    else
      delete (navigator as { clipboard?: Clipboard }).clipboard;
  });

  it("takes the trace ID from the problem's traceId when there is no header", async () => {
    fail('GET', '/api/x', 503, { title: 'Unavailable', traceId: traceparent });
    await settled();

    expect(open).toHaveBeenCalledOnceWith(`Unavailable (503) Trace ID: ${TRACE}`, 'Copy trace ID', { duration: 0 });
  });

  it('shows an error without a trace, with nothing to copy', async () => {
    fail('GET', '/api/x', 502);
    await settled();

    expect(open).toHaveBeenCalledOnceWith('Something went wrong. (502)', 'Close', { duration: 0 });
  });

  it('says a save got no answer', async () => {
    fail('POST', '/api/x', 0);
    await settled();

    expect(open).toHaveBeenCalledOnceWith(SERVER_UNREACHABLE, 'Close', { duration: 0 });
  });

  it('says nothing of a refusal, a read with no answer, or the telemetry', async () => {
    fail('POST', '/api/x', 403);
    fail('GET', '/api/x', 0);
    fail('POST', TELEMETRY_URL, 500);
    await settled();

    expect(open).not.toHaveBeenCalled();
  });

  it('keeps the first notice until it is closed', async () => {
    fail('POST', '/api/x', 500);
    fail('POST', '/api/y', 500);
    await settled();
    expect(open).toHaveBeenCalledTimes(1);

    dismissed.next();
    fail('POST', '/api/z', 500);
    await settled();
    expect(open).toHaveBeenCalledTimes(2);
  });
});
