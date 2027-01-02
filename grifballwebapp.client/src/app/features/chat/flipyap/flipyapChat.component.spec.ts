import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Component, PLATFORM_ID, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { Router, provideRouter } from '@angular/router';
import { HubConnectionBuilder, HubConnectionState, type HubConnection, type IStreamSubscriber } from '@microsoft/signalr';
import type { ChatActionDto, ChatChunkDto, ChatConfirmDto } from '@api/models';
import { AccountService } from '@core/auth/account.service';
import { CHAT_STORAGE_KEY, CONFIRMED } from '../chat.store';
import { ChatComponent } from '../chat.component';
import { FlipyapChatComponent } from './flipyapChat.component';
import { visit } from '@core/auth/signIn.testing';

@Component({ template: '' })
class Blank {}

describe('FlipyapChatComponent', () => {
  let fixture: ComponentFixture<FlipyapChatComponent>;
  let stream: jasmine.Spy;
  let answers: { subscriber: IStreamSubscriber<ChatChunkDto>; disposed: boolean }[];
  let hubWaiting: ChatActionDto | null;
  let closed: jasmine.Spy;
  let talking: jasmine.Spy;
  const isLoggedIn = signal(false);

  const el = () => fixture.nativeElement as HTMLElement;
  const text = () => el().textContent!.replace(/\s+/g, ' ');
  const textarea = () => el().querySelector<HTMLTextAreaElement>('textarea')!;
  const button = (label: string) => [...el().querySelectorAll<HTMLButtonElement>('button')].find(b => b.textContent!.trim() === label);
  const turns = () => [...el().querySelectorAll('.flipyap-chat__turn')].map(t => [t.querySelector('.flipyap-chat__who')!.textContent!.trim(), t.querySelector('.flipyap-chat__text')!.textContent]);
  const answer = () => answers.at(-1)!;

  /** A piece of the answer's text, as the hub streams it. */
  const said = (text: string): ChatChunkDto => ({ text, status: null });
  /** What the hub says the chat is doing. */
  const doing = (status: string): ChatChunkDto => ({ text: null, status });

  function type(question: string): void {
    textarea().value = question;
    textarea().dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  function press(key: string, shiftKey = false): KeyboardEvent {
    const event = new KeyboardEvent('keydown', { key, shiftKey, cancelable: true });
    textarea().dispatchEvent(event);
    fixture.detectChanges();
    return event;
  }

  beforeEach(() => {
    // The page's title outlives a test: one set before must not reach the next ask
    document.title = '';
    sessionStorage.removeItem(CHAT_STORAGE_KEY);
    isLoggedIn.set(false);
    answers = [];
    hubWaiting = null;
    const invoke = jasmine.createSpy('invoke').and.callFake((method: string) =>
      Promise.resolve(method === 'Waiting' ? hubWaiting : { models: [{ id: 'ollama', name: 'llama3.2:3b' }], selected: 'ollama' }));
    stream = jasmine.createSpy('stream').and.callFake(() => ({
      subscribe: (subscriber: IStreamSubscriber<ChatChunkDto>) => {
        const entry = { subscriber, disposed: false };
        answers.push(entry);
        return { dispose: () => { entry.disposed = true; } };
      },
    }));
    const connection = {
      start: () => Promise.resolve(), stop: () => Promise.resolve(), on: () => undefined,
      onreconnected: () => undefined, onclose: () => undefined, stream, invoke,
      state: HubConnectionState.Connected,
    };
    spyOn(HubConnectionBuilder.prototype, 'build').and.returnValue(connection as unknown as HubConnection);
    TestBed.configureTestingModule({
      imports: [FlipyapChatComponent],
      providers: [provideRouter([{ path: '**', component: Blank }]), { provide: PLATFORM_ID, useValue: 'browser' }, { provide: AccountService, useValue: { isLoggedIn } }],
    });
    fixture = TestBed.createComponent(FlipyapChatComponent);
    closed = jasmine.createSpy('closed');
    talking = jasmine.createSpy('talking');
    fixture.componentInstance.closed.subscribe(closed);
    fixture.componentInstance.talking.subscribe(talking);
    document.body.append(el());
    fixture.detectChanges();
  });

  afterEach(() => {
    el().remove();
    sessionStorage.removeItem(CHAT_STORAGE_KEY);
  });

  it('sends a signed-out visitor back to the page they were on after logging in', async () => {
    await visit('/season/3?tab=bracket');
    fixture.detectChanges();

    expect(el().querySelector('a[href="/login?followUp=%2Fseason%2F3%3Ftab%3Dbracket"]')).not.toBeNull();
  });

  it('puts the cursor in the question box, and asks a signed-out visitor to name the player', () => {
    expect(document.activeElement).toBe(textarea());
    expect(text()).toContain('Ask Flipyap about seasons');
    expect(text()).toContain("Flipyap no know who you are");
    expect(text()).toContain('Frontier models');
    expect(el().querySelector('a[href="/login"]')).not.toBeNull();

    isLoggedIn.set(true);
    fixture.detectChanges();
    expect(text()).not.toContain("Flipyap no know who you are");
    expect(text()).not.toContain('Frontier models');
  });

  it('tells the chat which page he stands on, without its query or fragment, and its title', async () => {
    await TestBed.inject(Router).navigateByUrl('/season/12?tab=stats#top');
    TestBed.inject(Title).setTitle('Spring 2026 - Grifball');
    type('Who is first?');
    button('Ask')!.click();
    fixture.detectChanges();

    expect(stream).toHaveBeenCalledOnceWith('Ask', { question: 'Who is first?', history: [], model: null, autoApprove: null, page: '/season/12', pageTitle: 'Spring 2026 - Grifball' });

    answer().subscriber.complete();
    await TestBed.inject(Router).navigateByUrl('/leaderboards');
    TestBed.inject(Title).setTitle('Leaderboards - Grifball');
    type('And here?');
    button('Ask')!.click();
    expect(stream.calls.mostRecent().args[1]).toEqual(jasmine.objectContaining({ page: '/leaderboards', pageTitle: 'Leaderboards - Grifball' }));
  });

  it('shows a site page the answer names as a link to it, and any other path as plain text', () => {
    type('Where?');
    button('Ask')!.click();
    answer().subscriber.next(said('See /season/12 and /admin/1.'));
    fixture.detectChanges();

    const link = el().querySelector<HTMLAnchorElement>('[role="log"] a')!;
    expect(link.getAttribute('href')).toBe('/season/12');
    expect(link.textContent).toBe('/season/12');
    expect(el().querySelectorAll('[role="log"] a')).toHaveSize(1);
    expect(turns()).toEqual([['You', 'Where?'], ['Flipyap', 'See /season/12 and /admin/1.']]);
  });

  it('shows a player\'s picture the answer names, and no other image address', () => {
    type('Show me.');
    button('Ask')!.click();
    answer().subscriber.next(said('Here: /api/users/12/halo-emblem and /api/users/12/secret and /pictures/x.png'));
    fixture.detectChanges();

    const images = el().querySelectorAll<HTMLImageElement>('[role="log"] img');
    expect(images).toHaveSize(1);
    expect(images[0].getAttribute('src')).toBe('/api/users/12/halo-emblem');
    expect(images[0].getAttribute('alt')).toBe('Player halo emblem');
  });

  it('hides a picture that fails to load', () => {
    type('Show me.');
    button('Ask')!.click();
    answer().subscriber.next(said('Here: /api/users/12/halo-emblem'));
    fixture.detectChanges();

    el().querySelector<HTMLImageElement>('[role="log"] img')!.dispatchEvent(new Event('error'));
    fixture.detectChanges();

    expect(el().querySelectorAll('[role="log"] img')).toHaveSize(0);
  });

  it('asks, shows the answer as Flipyap as it streams in, and talks while it does', () => {
    type('Who won?');
    button('Ask')!.click();
    fixture.detectChanges();

    expect(stream).toHaveBeenCalledOnceWith('Ask', { question: 'Who won?', history: [], model: null, autoApprove: null, page: '/', pageTitle: null });
    expect(textarea().value).toBe('');
    expect(talking).toHaveBeenCalledWith(true);

    answer().subscriber.next(said('The Grifs.'));
    fixture.detectChanges();
    expect(turns()).toEqual([['You', 'Who won?'], ['Flipyap', 'The Grifs.']]);

    answer().subscriber.complete();
    fixture.detectChanges();
    expect(talking.calls.mostRecent().args).toEqual([false]);
    expect(button('Stop')).toBeUndefined();
  });

  it('shows what the chat is doing in the bubble the answer will fill, and announces it', () => {
    const bubble = () => [...el().querySelectorAll('.flipyap-chat__turn--bot')].at(-1)!;
    const shown = () => [...el().querySelectorAll('.flipyap-chat__status')].map(s => s.textContent);
    const announced = () => el().querySelector('[role="status"].visually-hidden')!.textContent;
    expect(announced()).toBe('');
    type('Who won?');
    press('Enter');

    // Before the hub says anything: no blank bubble
    expect(bubble().querySelector('.flipyap-chat__status')!.textContent).toBe('Hmm, thinking…');
    expect(announced()).toBe('Hmm, thinking…');

    answer().subscriber.next(doing('Looking up seasons…'));
    fixture.detectChanges();
    expect(bubble().querySelector('.flipyap-chat__status')!.textContent).toBe('Looking up seasons…');
    expect(shown()).toEqual(['Looking up seasons…']);
    expect(announced()).toBe('Looking up seasons…');

    answer().subscriber.next(said('The Grifs.'));
    fixture.detectChanges();
    expect(shown()).toEqual([]);
    expect(announced()).toBe('');
    expect(bubble().querySelector('.flipyap-chat__text')!.textContent).toBe('The Grifs.');

    // A tool called after some of the answer: under the text, in the same bubble
    answer().subscriber.next(doing('Checking the standings…'));
    fixture.detectChanges();
    const parts = [...bubble().querySelectorAll('.flipyap-chat__text, .flipyap-chat__status')].map(p => p.textContent);
    expect(parts).toEqual(['The Grifs.', 'Checking the standings…']);
    expect(shown()).toHaveSize(1);
  });

  it('shows the words the answer marks bold as bold, a link among them too', () => {
    type('Who won?');
    press('Enter');
    answer().subscriber.next(said('**The Grifs** won: **see /season/12**, 2 ** 3 and **open'));
    fixture.detectChanges();

    const text = [...el().querySelectorAll('.flipyap-chat__turn--bot .flipyap-chat__text')].at(-1)!;
    expect(text.textContent).toBe('The Grifs won: see /season/12, 2 ** 3 and **open');
    expect([...text.querySelectorAll('strong')].map(s => s.textContent)).toEqual(['The Grifs', 'see ']);
    expect(text.querySelector('a.flipyap-chat__bold')!.getAttribute('href')).toBe('/season/12');
  });

  it('asks on Enter, and starts a new line on Shift+Enter', () => {
    type('Who won?');
    expect(press('Enter', true).defaultPrevented).toBeFalse();
    expect(stream).not.toHaveBeenCalled();

    expect(press('Enter').defaultPrevented).toBeTrue();
    expect(stream).toHaveBeenCalledTimes(1);
  });

  it('keeps the question when it could not be asked', () => {
    type('Who won?');
    press('Enter');
    type('And before?');
    press('Enter');

    expect(stream).toHaveBeenCalledTimes(1);
    expect(textarea().value).toBe('And before?');
  });

  it('stops an answer, and starts a new conversation', () => {
    type('Who won?');
    press('Enter');
    button('Stop')!.click();
    fixture.detectChanges();
    expect(answer().disposed).toBeTrue();

    button('New')!.click();
    fixture.detectChanges();
    expect(turns()).toEqual([]);
  });

  it('shows why an answer failed, as an alert', () => {
    type('Who won?');
    press('Enter');

    answer().subscriber.error(new Error('HubException: That took too long to answer: ask again, or ask something simpler.'));
    fixture.detectChanges();

    expect(el().querySelector('[role="alert"]')!.textContent!.trim()).toBe('That took too long to answer: ask again, or ask something simpler.');
  });

  it('shows a change waiting for the user, and runs it only once they confirm it', async () => {
    hubWaiting = { id: 'a1', description: 'forfeit_season_match(seasonMatchID: 12, side: home)' };
    type('Forfeit match 12');
    press('Enter');
    answer().subscriber.complete();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();

    expect(el().querySelector('.flipyap-chat__confirm')!.textContent).toContain('forfeit_season_match(seasonMatchID: 12, side: home)');
    stream.calls.reset();

    button('Confirm')!.click();
    fixture.detectChanges();

    const [method, sent] = stream.calls.mostRecent().args as [string, ChatConfirmDto];
    expect(method).toBe('Confirm');
    expect(sent).toEqual(jasmine.objectContaining({ actionId: 'a1', approved: true, page: '/', pageTitle: null }));
    expect(turns().at(-2)).toEqual(['You', CONFIRMED]);
  });

  it('cancels a waiting change', async () => {
    hubWaiting = { id: 'a1', description: 'forfeit_season_match(seasonMatchID: 12, side: home)' };
    type('Forfeit match 12');
    press('Enter');
    answer().subscriber.complete();
    await new Promise(resolve => setTimeout(resolve));
    fixture.detectChanges();
    stream.calls.reset();

    button('Cancel')!.click();
    fixture.detectChanges();

    expect(stream.calls.mostRecent().args[1]).toEqual(jasmine.objectContaining({ actionId: 'a1', approved: false }));
  });

  it('says it is closed with the close button and with the link to the full chat', () => {
    el().querySelector<HTMLButtonElement>('button[aria-label="Close chat"]')!.click();
    expect(closed).toHaveBeenCalledTimes(1);

    el().querySelector<HTMLAnchorElement>('a[href="/chat"]')!.click();
    expect(closed).toHaveBeenCalledTimes(2);
  });

  it('keeps the stream going when he is left for /chat: the component goes, the shared store does not', () => {
    type('Who won?');
    button('Ask')!.click();
    fixture.detectChanges();
    answer().subscriber.next(said('The '));
    fixture.detectChanges();

    fixture.destroy();

    expect(answer().disposed).withContext('leaving for /chat must not cancel the stream').toBeFalse();

    const onChatPage = TestBed.createComponent(ChatComponent);
    onChatPage.detectChanges();
    const chatPageText = (onChatPage.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
    expect(chatPageText).toContain('Who won?');
    expect(chatPageText).toContain('The ');

    answer().subscriber.next(said('Grifs.'));
    answer().subscriber.complete();
    onChatPage.detectChanges();
    expect((onChatPage.nativeElement as HTMLElement).textContent).toContain('The Grifs.');
  });

  it('keeps the newest message in view', async () => {
    const log = el().querySelector<HTMLElement>('[role="log"]')!;
    log.style.height = '60px';
    log.style.overflowY = 'auto';
    type('Who won?');
    press('Enter');
    answer().subscriber.next(said('A long answer. '.repeat(40)));
    fixture.detectChanges();
    await fixture.whenStable();

    expect(log.scrollTop).toBeGreaterThan(0);
    expect(log.scrollTop + log.clientHeight).toBeGreaterThanOrEqual(log.scrollHeight - 1);
  });
});
